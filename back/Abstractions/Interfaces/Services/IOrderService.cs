using Elyspio.Utils.Results;
using SousMarinJaune.Api.Abstractions.Transports.Order;
using SousMarinJaune.Api.Abstractions.Transports.Order.Payment;

namespace SousMarinJaune.Api.Abstractions.Interfaces.Services;

public interface IOrderService
{
	Task<List<Order>> GetAll();
	Task<List<Order>> GetForUser(string user);

	Task<Result<Order>> Create(string user, bool acceptDefer = false);
	OrderCreationInfo GetCreationInfo();
	Task Delete(Guid orderId);
	Task<Result<Order>> Update(Order order, string? expectedVersion = null);
	Task<Result<Order>> UpdateOrderPaymentReceived(Guid idOrder, OrderPaymentType type, double value);
}
