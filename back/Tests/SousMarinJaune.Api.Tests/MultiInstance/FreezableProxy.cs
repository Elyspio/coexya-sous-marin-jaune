using System.Net;
using System.Net.Sockets;

namespace SousMarinJaune.Api.Tests.MultiInstance;

/// <summary>TCP proxy that can lose its connections like a power cut: nothing goes through them any more and nothing closes them.</summary>
public sealed class FreezableProxy : IAsyncDisposable
{
	private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
	private readonly CancellationTokenSource _stop = new();
	private readonly string _host;
	private readonly int _port;
	private volatile Generation _current = new();

	public FreezableProxy(string host, int port)
	{
		_host = host;
		_port = port;
		_listener.Start();
		_ = AcceptAsync();
	}

	public int Port => ((IPEndPoint) _listener.LocalEndpoint).Port;

	/// <summary>Loses the open connections. The next ones work, as with a new primary.</summary>
	public void FreezeOpenConnections()
	{
		_current.Frozen = true;
		_current = new Generation();
	}

	public async ValueTask DisposeAsync()
	{
		await _stop.CancelAsync();
		_listener.Stop();
	}

	private async Task AcceptAsync()
	{
		try
		{
			while (true)
			{
				var client = await _listener.AcceptTcpClientAsync(_stop.Token);
				_ = ForwardAsync(client, _current);
			}
		}
		catch (OperationCanceledException)
		{
			// End of the test.
		}
	}

	private async Task ForwardAsync(TcpClient client, Generation state)
	{
		using var server = new TcpClient();
		using (client)
		{
			await server.ConnectAsync(_host, _port, _stop.Token);
			await Task.WhenAny(CopyAsync(client, server, state), CopyAsync(server, client, state));
		}
	}

	private async Task CopyAsync(TcpClient from, TcpClient to, Generation state)
	{
		var buffer = new byte[64 * 1024];
		while (true)
		{
			var read = await from.GetStream().ReadAsync(buffer, _stop.Token);
			if (state.Frozen) await Task.Delay(Timeout.Infinite, _stop.Token);
			if (read == 0) return;
			await to.GetStream().WriteAsync(buffer.AsMemory(0, read), _stop.Token);
		}
	}

	private sealed class Generation
	{
		public volatile bool Frozen;
	}
}
