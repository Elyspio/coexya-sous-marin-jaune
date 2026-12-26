using Mapster;
using SousMarinJaune.Api.Abstractions.Assemblers;
using SousMarinJaune.Api.Abstractions.Models;
using SousMarinJaune.Api.Abstractions.Transports.Order;

namespace SousMarinJaune.Api.Core.Assemblers;

public class OrderAssembler : BaseAssembler<Order, OrderEntity>
{
	public override Order Convert(OrderEntity obj)
	{
		var order = obj.Adapt<Order>();
		order.Version ??= Order.InitialVersion;
		return order;
	}

	public override OrderEntity Convert(Order obj)
	{
		return obj.Adapt<OrderEntity>();
	}
}