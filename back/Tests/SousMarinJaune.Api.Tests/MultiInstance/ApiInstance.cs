using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace SousMarinJaune.Api.Tests.MultiInstance;

/// <summary>One API pod: the real Web application in its own process, so a test can kill it like a power cut.</summary>
public sealed class ApiInstance : IAsyncDisposable
{
	private readonly ConcurrentQueue<string> _output = new();
	private readonly Process _process;

	private ApiInstance(Process process, Uri address)
	{
		_process = process;
		Http = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(60) };
	}

	public HttpClient Http { get; }

	public static async Task<ApiInstance> StartAsync(string mongo, string? redis, CancellationToken ct)
	{
		var address = new Uri($"http://127.0.0.1:{GetFreePort()}");
		var start = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "SousMarinJaune.Api.Web.dll")])
		{
			WorkingDirectory = AppContext.BaseDirectory,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			Environment =
			{
				["ASPNETCORE_ENVIRONMENT"] = "Production",
				["ASPNETCORE_URLS"] = address.ToString(),
				["ConnectionStrings__MongoDb"] = mongo,
				["ConnectionStrings__Redis"] = redis ?? "",
				["Oidc__Authority"] = "https://oidc.invalid/realms/apps",
				["Oidc__ValidIssuer"] = "https://oidc.invalid/realms/apps",
				["Oidc__ClientId"] = "sous-marin-jaune",
				// Nothing listens there: the restaurant website is down for every instance.
				["HTTPS_PROXY"] = "http://127.0.0.1:9"
			}
		};

		var instance = new ApiInstance(new Process { StartInfo = start }, address);
		instance.Start();
		try
		{
			await Eventually.TrueAsync(async () => (await instance.Http.GetAsync("/api/orders/creation-info", ct)).IsSuccessStatusCode, TimeSpan.FromSeconds(30), ct);
		}
		catch (Exception e)
		{
			await instance.DisposeAsync();
			throw new InvalidOperationException($"The instance did not start:\n{instance.Output}", e);
		}

		return instance;
	}

	public string Output => string.Join('\n', _output.TakeLast(60));

	private void Start()
	{
		_process.OutputDataReceived += (_, line) => _output.Enqueue(line.Data ?? "");
		_process.ErrorDataReceived += (_, line) => _output.Enqueue(line.Data ?? "");
		_process.Start();
		_process.BeginOutputReadLine();
		_process.BeginErrorReadLine();
	}

	/// <summary>Creates an order and returns its id.</summary>
	public async Task<Guid> CreateOrderAsync(string user, CancellationToken ct)
	{
		using var response = await Http.PostAsync($"/api/orders/users/{user}?acceptDefer=true", null, ct);
		response.EnsureSuccessStatusCode();
		return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
	}

	/// <summary>Same connection as the front: WebSockets only, without negotiation.</summary>
	public async Task<HubClient> ConnectAsync(CancellationToken ct)
	{
		var connection = CreateConnection();
		var client = new HubClient(connection);
		await connection.StartAsync(ct);
		return client;
	}

	/// <summary>Same as the front: connects, and connects again when the connection closes, until it is disposed.</summary>
	public HubClient KeepConnected()
	{
		var client = new HubClient(CreateConnection());
		client.KeepConnected();
		return client;
	}

	private HubConnection CreateConnection()
	{
		return new HubConnectionBuilder()
			.WithUrl(new Uri(Http.BaseAddress!, "/ws/update"), options =>
			{
				options.SkipNegotiation = true;
				options.Transports = HttpTransportType.WebSockets;
			})
			.Build();
	}

	/// <summary>Power cut: the process gets no signal and closes nothing.</summary>
	public async Task CrashAsync()
	{
		_process.Kill(true);
		await _process.WaitForExitAsync();
	}

	public async ValueTask DisposeAsync()
	{
		if (!_process.HasExited) await CrashAsync();
		_process.Dispose();
		Http.Dispose();
	}

	public static int GetFreePort()
	{
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		return ((IPEndPoint) listener.LocalEndpoint).Port;
	}
}

/// <summary>A browser connected to one instance, which records the orders it is told about.</summary>
public sealed class HubClient : IAsyncDisposable
{
	private readonly HubConnection _connection;
	private readonly CancellationTokenSource _stop = new();
	private readonly ConcurrentQueue<Guid> _updated = new();

	public HubClient(HubConnection connection)
	{
		_connection = connection;
		connection.On<JsonElement>("OrderUpdated", order => _updated.Enqueue(order.GetProperty("id").GetGuid()));
	}

	public int CountUpdates(Guid order) => _updated.Count(id => id == order);

	public void KeepConnected() => _ = KeepConnectedAsync();

	private async Task KeepConnectedAsync()
	{
		while (!_stop.IsCancellationRequested)
		{
			try
			{
				if (_connection.State == HubConnectionState.Disconnected) await _connection.StartAsync(_stop.Token);
			}
			catch (Exception e) when (e is not OperationCanceledException)
			{
				// The instance refuses the connection for now: next attempt below.
			}

			await Task.Delay(500, CancellationToken.None);
		}
	}

	public async ValueTask DisposeAsync()
	{
		await _stop.CancelAsync();
		await _connection.DisposeAsync();
	}
}

public static class Eventually
{
	public static async Task TrueAsync(Func<Task<bool>> condition, TimeSpan timeout, CancellationToken ct)
	{
		var watch = Stopwatch.StartNew();
		Exception? last = null;
		while (watch.Elapsed < timeout)
		{
			try
			{
				if (await condition()) return;
				last = null;
			}
			catch (Exception e) when (e is HttpRequestException or IOException)
			{
				last = e;
			}

			await Task.Delay(100, ct);
		}

		throw new TimeoutException($"Condition still false after {timeout}.", last);
	}
}
