using Elyspio.Utils.Telemetry;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using SousMarinJaune.Api.Abstractions.Helpers;
using SousMarinJaune.Api.Abstractions.Interfaces.Hubs;
using SousMarinJaune.Api.Abstractions.Interfaces.Repositories;
using SousMarinJaune.Api.Abstractions.Interfaces.Services;
using SousMarinJaune.Api.Abstractions.Transports.Order.Payment;
using SousMarinJaune.Api.Abstractions.Transports.User;
using SousMarinJaune.Api.Core.Assemblers;
using SousMarinJaune.Api.Core.Realtime;
using SousMarinJaune.Api.Sockets.Hubs;
using System.Collections.Concurrent;

namespace SousMarinJaune.Api.Core.Services;

internal class UserService : IUserService
{
	private const int MaxAttempts = 5;

	private readonly IHubContext<UpdateHub, IUpdateHub> _hubContext;
	private readonly ILogger<UserService> _logger;
	private readonly OrderAssembler _orderAssembler;
	private readonly IOrderRepository _orderRepository;

	public UserService(IOrderRepository orderRepository, IHubContext<UpdateHub, IUpdateHub> hubContext, OrderAssembler orderAssembler, ILogger<UserService> logger)
	{
		_orderRepository = orderRepository;
		_hubContext = hubContext;
		_orderAssembler = orderAssembler;
		_logger = logger;
	}

	public async Task MergeUsers(string newName, List<string> users)
	{
		using var trace = _logger.Trace($"{Log.F(newName)} {Log.F(users)}");

		var entities = await _orderRepository.MergeUsers(newName, users);

		var orders = _orderAssembler.Convert(entities);

		await _hubContext.NotifyAsync(clients => Task.WhenAll(orders.Select(clients.OrderUpdated)), _logger);

	}

	public async Task<List<UserSold>> GetUsers()
	{
		using var trace = _logger.Trace();

		var orders = await _orderRepository.GetAll();
		var grouped = orders.GroupBy(order => order.User).ToDictionary(pair => pair.Key, pair => pair.ToList());
		var users = new ConcurrentBag<UserSold>();

		Parallel.ForEach(grouped, (pair, _) =>
		{
			var total = pair.Value.Where(order => order.PaymentEnabled).Sum(order => order.Price);
			var payments = pair.Value.Where(order => order.PaymentEnabled).Sum(order => order.Payments.Sum(p => p.Received ?? 0));
			users.Add(new()
			{
				Name = pair.Key,
				Sold = Math.Round(payments - total, 3)
			});
		});


		return users.ToList();
	}

	public async Task SoldUser(string user)
	{
		using var trace = _logger.Trace($"{Log.F(user)}");

		// Read again when the order changed meanwhile: a payment added by someone else must not be counted twice.
		for (var attempt = 0; attempt < MaxAttempts; attempt++)
		{
			var orders = (await _orderRepository.GetForUser(user)).Where(order => order.PaymentEnabled).ToList();
			var missing = Math.Round(orders.Sum(order => order.Price) - orders.Sum(order => order.Payments.Sum(p => p.Amount)), 3);

			// Only if some money is missing
			if (missing <= 0) return;

			var updated = await _orderRepository.AddPayment(orders.Last(), new()
			{
				Amount = missing,
				Received = missing,
				Type = OrderPaymentType.Admin
			});
			if (updated is null) continue;

			await _hubContext.NotifyAsync(clients => clients.OrderUpdated(_orderAssembler.Convert(updated)), _logger);
			return;
		}

		throw new InvalidOperationException($"The orders of {user} keep changing, no payment added");
	}

	public async Task SoldAllUsers()
	{
		using var trace = _logger.Trace();

		var users = (await _orderRepository.GetAll()).Select(order => order.User).Distinct();
		await Task.WhenAll(users.Select(SoldUser));

	}
}