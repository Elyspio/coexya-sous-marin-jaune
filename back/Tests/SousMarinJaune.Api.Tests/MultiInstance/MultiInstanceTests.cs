using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MongoDB.Driver;
using Shouldly;
using SousMarinJaune.Api.Tests.Fixtures;
using Testcontainers.Redis;

namespace SousMarinJaune.Api.Tests.MultiInstance;

/// <summary>Two instances of the API, in two processes, on the same MongoDB and Redis.</summary>
[Collection("MongoDB")]
public sealed class MultiInstanceTests(MongoDbFixture mongo) : IAsyncLifetime
{
	private static readonly TimeSpan Delivery = TimeSpan.FromSeconds(10);
	private readonly RedisContainer _redis = new RedisBuilder("redis:8").Build();
	private static CancellationToken Ct => TestContext.Current.CancellationToken;

	public async ValueTask InitializeAsync()
	{
		await mongo.ClearDatabaseAsync();
		await _redis.StartAsync();
	}

	public ValueTask DisposeAsync() => _redis.DisposeAsync();

	[Fact]
	public async Task Order_created_on_one_instance_reaches_the_clients_of_both_once()
	{
		await using var first = await StartAsync();
		await using var second = await StartAsync();
		await using var onFirst = await first.ConnectAsync(Ct);
		await using var onSecond = await second.ConnectAsync(Ct);

		var order = await second.CreateOrderAsync("Alice", Ct);

		await Eventually.TrueAsync(() => Task.FromResult(onFirst.CountUpdates(order) > 0 && onSecond.CountUpdates(order) > 0), Delivery, Ct);
		await Task.Delay(500, Ct);
		onFirst.CountUpdates(order).ShouldBe(1);
		onSecond.CountUpdates(order).ShouldBe(1);
	}

	[Fact]
	public async Task Survivor_keeps_serving_and_notifying_after_the_crash_of_the_other_instance()
	{
		await using var crashed = await StartAsync();
		await using var survivor = await StartAsync();
		var before = await crashed.CreateOrderAsync("Before", Ct);
		await using var client = await survivor.ConnectAsync(Ct);

		await crashed.CrashAsync();
		var after = await survivor.CreateOrderAsync("After", Ct);

		await Eventually.TrueAsync(() => Task.FromResult(client.CountUpdates(after) == 1), Delivery, Ct);
		var orders = await survivor.Http.GetStringAsync("/api/orders", Ct);
		orders.ShouldContain(before.ToString());
		orders.ShouldContain(after.ToString());
	}

	[Fact]
	public async Task Without_redis_orders_and_probes_still_work_and_realtime_comes_back_with_it()
	{
		await using var first = await StartAsync();
		await using var second = await StartAsync();
		await using var client = await first.ConnectAsync(Ct);
		await second.CreateOrderAsync("Warm-up", Ct);

		// Paused, not stopped: like a dead node, Redis no longer answers but nothing closes the connections.
		await _redis.PauseAsync(Ct);
		var watch = Stopwatch.StartNew();
		await second.CreateOrderAsync("Without-redis", Ct);
		watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(4));
		(await second.Http.GetAsync("/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
		(await second.Http.GetAsync("/alive", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
		await _redis.UnpauseAsync(Ct);

		await Eventually.TrueAsync(async () =>
		{
			var order = await second.CreateOrderAsync("With-redis", Ct);
			await Task.Delay(500, Ct);
			return client.CountUpdates(order) == 1;
		}, TimeSpan.FromSeconds(60), Ct);
	}

	[Fact]
	public async Task Instances_started_while_redis_is_down_serve_orders_then_receive_once_it_is_back()
	{
		// A port of its own: Docker gives another random port to a restarted container.
		var port = ApiInstance.GetFreePort();
		await using var first = await ApiInstance.StartAsync(MongoUrl(), $"127.0.0.1:{port}", Ct);
		await using var second = await ApiInstance.StartAsync(MongoUrl(), $"127.0.0.1:{port}", Ct);
		await using var client = second.KeepConnected();

		// Longer than a connection attempt (5 s): the instances must not recover thanks to the first one.
		var watch = Stopwatch.StartNew();
		while (watch.Elapsed < TimeSpan.FromSeconds(12))
		{
			await first.CreateOrderAsync("Alice", Ct);
			await second.CreateOrderAsync("Bob", Ct);
			await Task.Delay(500, Ct);
		}

		(await first.Http.GetAsync("/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

		await using var redis = new RedisBuilder("redis:8").WithPortBinding(port, 6379).Build();
		await redis.StartAsync(Ct);

		await Eventually.TrueAsync(async () =>
		{
			var order = await first.CreateOrderAsync("Carol", Ct);
			await Task.Delay(500, Ct);
			return client.CountUpdates(order) == 1;
		}, TimeSpan.FromSeconds(30), Ct);
	}

	[Fact]
	public async Task Requests_do_not_wait_for_a_lost_mongodb_connection()
	{
		var direct = new MongoUrlBuilder(MongoUrl());
		await using var proxy = new FreezableProxy(direct.Server.Host, direct.Server.Port);
		direct.Server = new MongoServerAddress("127.0.0.1", proxy.Port);
		await using var api = await ApiInstance.StartAsync(direct.ToString(), null, Ct);
		await api.CreateOrderAsync("Alice", Ct);

		proxy.FreezeOpenConnections();
		var watch = Stopwatch.StartNew();
		using var response = await api.Http.GetAsync("/api/orders", Ct);

		response.StatusCode.ShouldBe(HttpStatusCode.OK);
		watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
	}

	[Fact]
	public async Task Stale_order_is_refused_by_the_other_instance_unless_the_front_gives_no_version()
	{
		await using var first = await ApiInstance.StartAsync(MongoUrl(), null, Ct);
		await using var second = await ApiInstance.StartAsync(MongoUrl(), null, Ct);
		var id = await first.CreateOrderAsync("Alice", Ct);
		var order = (await first.Http.GetFromJsonAsync<JsonArray>("/api/orders", Ct))!.Single()!.AsObject();
		var version = order["version"]!.GetValue<string>();

		(await first.Http.PutAsJsonAsync($"/api/orders/{id}?expectedVersion={version}", order, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
		(await second.Http.PutAsJsonAsync($"/api/orders/{id}?expectedVersion={version}", order, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

		// A tab opened before the versions sends back the whole order, old version included, but no expected version.
		(await second.Http.PutAsJsonAsync($"/api/orders/{id}", order, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
	}

	[Fact]
	public async Task Without_a_redis_connection_string_one_instance_notifies_its_own_clients()
	{
		await using var api = await ApiInstance.StartAsync(MongoUrl(), null, Ct);
		await using var client = await api.ConnectAsync(Ct);

		var order = await api.CreateOrderAsync("Alice", Ct);

		await Eventually.TrueAsync(() => Task.FromResult(client.CountUpdates(order) == 1), Delivery, Ct);
	}

	[Fact]
	public async Task Probes_ignore_the_restaurant_website_being_down()
	{
		await using var api = await StartAsync();

		(await api.Http.GetAsync("/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
		(await api.Http.GetStringAsync("/ready", Ct)).ShouldContain("mongodb");
		(await api.Http.GetAsync("/alive", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
	}

	[Fact]
	public async Task Instance_without_mongodb_is_alive_but_not_ready()
	{
		await using var api = await ApiInstance.StartAsync("mongodb://127.0.0.1:9/test_db?serverSelectionTimeoutMS=500", null, Ct);

		(await api.Http.GetAsync("/alive", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
		(await api.Http.GetAsync("/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
	}

	[Fact]
	public async Task Two_instances_on_an_empty_database_create_a_single_config()
	{
		await using var first = await StartAsync();
		await using var second = await StartAsync();
		var configs = new MongoClient(MongoUrl()).GetDatabase("test_db").GetCollection<MongoDB.Bson.BsonDocument>("Config");

		for (var round = 0; round < 20; round++)
		{
			await configs.DeleteManyAsync(FilterDefinition<MongoDB.Bson.BsonDocument>.Empty, Ct);

			var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => (i % 2 == 0 ? first : second).Http.GetStringAsync("/api/config", Ct)));

			answers.Distinct().Count().ShouldBe(1);
			(await configs.CountDocumentsAsync(FilterDefinition<MongoDB.Bson.BsonDocument>.Empty, cancellationToken: Ct)).ShouldBe(1);
		}
	}

	private Task<ApiInstance> StartAsync() => ApiInstance.StartAsync(MongoUrl(), _redis.GetConnectionString(), Ct);

	private string MongoUrl()
	{
		var url = new MongoUrlBuilder(mongo.ConnectionString) { DatabaseName = "test_db", AuthenticationSource = "admin" };
		return url.ToString();
	}
}
