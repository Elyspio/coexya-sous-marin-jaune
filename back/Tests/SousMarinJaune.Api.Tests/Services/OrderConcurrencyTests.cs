using Elyspio.Utils.Results;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;
using Shouldly;
using SousMarinJaune.Api.Abstractions.Errors;
using SousMarinJaune.Api.Abstractions.Interfaces.Services;
using SousMarinJaune.Api.Abstractions.Transports.Order;
using SousMarinJaune.Api.Abstractions.Transports.Order.Base;
using SousMarinJaune.Api.Abstractions.Transports.Order.Payment;
using SousMarinJaune.Api.Db.Repositories.Internal;
using SousMarinJaune.Api.Tests.Fixtures;
using Microsoft.Extensions.Configuration;

namespace SousMarinJaune.Api.Tests.Services;

/// <summary>Concurrent writes of the same order: none may undo another one.</summary>
[Collection("MongoDB")]
public class OrderConcurrencyTests(MongoDbFixture mongoDbFixture) : IntegrationTestBase(mongoDbFixture)
{
	private IOrderService Orders => GetService<IOrderService>();

	private IMongoCollection<BsonDocument> Documents => new MongoContext(GetService<IConfiguration>()).MongoDatabase.GetCollection<BsonDocument>("Order");

	[Fact]
	public async Task Update_based_on_an_old_version_does_not_erase_a_payment()
	{
		var order = await CreateAsync(OrderPaymentType.Cash);
		var stale = (await Orders.GetAll()).Single();
		(await Orders.UpdateOrderPaymentReceived(order.Id, OrderPaymentType.Cash, 8.5)).ShouldSucceed();
		HubClients.ClearReceivedCalls();

		var refused = await Orders.Update(stale, stale.Version);

		Error(refused).ShouldBeOfType<OrderChanged>();
		(await Orders.GetAll()).Single().Payments.Single().Received.ShouldBe(8.5);
		await HubClients.DidNotReceive().OrderUpdated(Arg.Any<Order>());
	}

	[Fact]
	public async Task Successive_updates_follow_the_returned_version()
	{
		var order = await CreateAsync();

		var second = (await Orders.Update(order, order.Version)).ShouldSucceed();
		second.Version.ShouldNotBe(order.Version);
		(await Orders.Update(second, second.Version)).ShouldSucceed();
	}

	[Fact]
	public async Task Order_written_by_a_release_without_versions_is_checked_too()
	{
		await CreateAsync();
		await Documents.UpdateManyAsync(FilterDefinition<BsonDocument>.Empty, Builders<BsonDocument>.Update.Unset("Version"), cancellationToken: TestContext.Current.CancellationToken);
		var read = (await Orders.GetAll()).Single();
		read.Version.ShouldBe(Order.InitialVersion);

		(await Orders.Update(read, read.Version)).ShouldSucceed();
		Error(await Orders.Update(read, read.Version)).ShouldBeOfType<OrderChanged>();
	}

	[Fact]
	public async Task Update_of_a_deleted_order_does_not_bring_it_back()
	{
		var order = await CreateAsync();
		await Orders.Delete(order.Id);
		HubClients.ClearReceivedCalls();

		Error(await Orders.Update(order)).ShouldBeOfType<OrderNotFound>();
		await HubClients.DidNotReceive().OrderUpdated(Arg.Any<Order>());
	}

	[Fact]
	public async Task Payments_confirmed_at_the_same_time_are_all_kept()
	{
		OrderPaymentType[] types = [OrderPaymentType.Cash, OrderPaymentType.Paypal, OrderPaymentType.Wero, OrderPaymentType.BankTransfer];
		for (var round = 0; round < 20; round++)
		{
			var order = await CreateAsync(types);

			await Task.WhenAll(types.Select(type => Orders.UpdateOrderPaymentReceived(order.Id, type, 2)));

			var saved = (await Orders.GetAll()).Single(o => o.Id == order.Id);
			saved.Payments.Select(p => p.Received).ShouldBe([2, 2, 2, 2]);
		}
	}

	[Fact]
	public async Task Unknown_payment_is_reported()
	{
		var order = await CreateAsync(OrderPaymentType.Cash);

		Error(await Orders.UpdateOrderPaymentReceived(order.Id, OrderPaymentType.Wero, 2)).ShouldBeOfType<OrderPaymentNotFound>();
	}

	[Fact]
	public async Task Balance_settled_several_times_at_once_is_counted_once()
	{
		for (var round = 0; round < 20; round++)
		{
			var user = $"User{round}";
			await CreateAsync(user);

			await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => GetService<IUserService>().SoldUser(user)));
			await GetService<IUserService>().SoldUser(user);

			var payment = (await Orders.GetForUser(user)).Single().Payments.ShouldHaveSingleItem();
			payment.Type.ShouldBe(OrderPaymentType.Admin);
			payment.Received.ShouldBe(8.5);
		}
	}

	private static Error Error(Result<Order> result)
	{
		result.TryGet(out _, out var error).ShouldBeFalse();
		return error!;
	}

	private Task<Order> CreateAsync(params OrderPaymentType[] payments) => CreateAsync("Alice", payments);

	private async Task<Order> CreateAsync(string user, params OrderPaymentType[] payments)
	{
		var order = (await Orders.Create(user, acceptDefer: true)).ShouldSucceed();
		order.Burgers.Add(new BurgerRecord { Name = "Classique", Excluded = [], Vegetarian = false, Xl = false });
		order.Payments.AddRange(payments.Select(type => new OrderPayment { Type = type, Amount = 2 }));
		return (await Orders.Update(order)).ShouldSucceed();
	}
}
