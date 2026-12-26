using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using SousMarinJaune.Api.Abstractions.Interfaces.Hubs;
using SousMarinJaune.Api.Sockets.Hubs;

namespace SousMarinJaune.Api.Core.Realtime;

internal static class HubContextExtensions
{
	/// <summary>A Redis that no longer answers would hold the request for its own timeout, 5 seconds by default.</summary>
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

	/// <summary>
	///     Tells every client about a change that is already saved. A failure is only logged: without Redis the
	///     realtime updates are lost, not the change, and the clients reload when they reconnect or get the focus.
	/// </summary>
	public static async Task NotifyAsync(this IHubContext<UpdateHub, IUpdateHub> hub, Func<IUpdateHub, Task> send, ILogger logger)
	{
		try
		{
			await send(hub.Clients.All).WaitAsync(Timeout);
		}
		catch (Exception e)
		{
			logger.LogWarning(e, "Realtime notification not sent");
		}
	}
}
