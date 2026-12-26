using Elyspio.Utils.Results;
using SousMarinJaune.Api.Abstractions.Models;
using SousMarinJaune.Api.Abstractions.Transports.Order.Payment;

namespace SousMarinJaune.Api.Abstractions.Interfaces.Repositories;

public interface IOrderRepository
{
	Task<OrderEntity> Create(string userName, bool paymentEnabled, DateTime date);
	Task<List<OrderEntity>> GetAll();
	Task<List<OrderEntity>> GetForUser(string user);
	Task Delete(Guid order);

	/// <summary>
	///     Replaces an order only if nobody changed it since <paramref name="expectedVersion" />, or since the start of
	///     this call without one: a write delayed by a MongoDB failover must not undo a newer one.
	/// </summary>
	Task<Result<OrderEntity>> Update(OrderEntity order, string? expectedVersion);

	Task<List<OrderEntity>> MergeUsers(string newName, List<string> users);

	/// <summary>Adds a payment to the order as it was read, or returns null if it changed since.</summary>
	Task<OrderEntity?> AddPayment(OrderEntity order, OrderPayment payment);

	Task<OrderEntity?> UpdateOrderPaymentReceived(Guid idOrder, OrderPaymentType type, double value);
}