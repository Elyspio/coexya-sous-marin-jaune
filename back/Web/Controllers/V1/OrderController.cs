using Elyspio.Utils.Results.AspNetCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SousMarinJaune.Api.Abstractions.Interfaces.Services;
using SousMarinJaune.Api.Abstractions.Transports.Order;
using SousMarinJaune.Api.Abstractions.Transports.Order.Payment;
using SousMarinJaune.Api.Web.Controllers.Base;

namespace SousMarinJaune.Api.Web.Controllers.V1;

[Route("api/orders")]
[ApiController]
public class OrderController : BaseController
{
	private readonly IOrderService _orderService;

	public OrderController(ILogger<BurgerController> logger, IOrderService burgerService) : base(logger)
	{
		_orderService = burgerService;
	}

	[HttpGet]
	[ProducesResponseType<List<Order>>(StatusCodes.Status200OK)]
	[AllowAnonymous]
	public async Task<IActionResult> GetAll()
	{
		return Ok(await _orderService.GetAll());
	}


	[HttpGet("users/{user}")]
	[ProducesResponseType<List<Order>>(StatusCodes.Status200OK)]
	[AllowAnonymous]
	public async Task<IActionResult> GetForUser(string user)
	{
		return Ok(await _orderService.GetForUser(user));
	}


	[HttpPost("users/{user}")]
	[ProducesResponseType<Order>(StatusCodes.Status201Created)]
	[ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
	[AllowAnonymous]
	public async Task<IActionResult> Create(string user, [FromQuery] bool acceptDefer = false)
	{
		var created = await _orderService.Create(user, acceptDefer);
		return created.TryGet(out var order, out var error) ? Created($"orders/{order.Id}", order) : error.ToActionResult();
	}

	[HttpGet("creation-info")]
	[ProducesResponseType<OrderCreationInfo>(StatusCodes.Status200OK)]
	[AllowAnonymous]
	public IActionResult GetCreationInfo()
	{
		return Ok(_orderService.GetCreationInfo());
	}

	[HttpDelete("{order:guid}")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[AllowAnonymous]
	public async Task<IActionResult> Delete(Guid order)
	{
		await _orderService.Delete(order);
		return NoContent();
	}

	/// <summary>Replaces an order.</summary>
	/// <param name="orderId"></param>
	/// <param name="order"></param>
	/// <param name="expectedVersion">Version the change is based on: refused with a 409 if the order changed since. Not checked without it.</param>
	[HttpPut("{orderId:guid}")]
	[ProducesResponseType<Order>(StatusCodes.Status200OK)]
	[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
	[ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
	[AllowAnonymous]
	public async Task<IActionResult> UpdateOrder(Guid orderId, Order order, [FromQuery] string? expectedVersion = null)
	{
		order.Id = orderId;
		var updated = await _orderService.Update(order, expectedVersion);
		return updated.TryGet(out var saved, out var error) ? Ok(saved) : error.ToActionResult();
	}

	[HttpPut("{idOrder:guid}/payment/{type}/received")]
	[ProducesResponseType(StatusCodes.Status204NoContent)]
	[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
	[Authorize(Roles = "admin")]
	public async Task<IActionResult> UpdateOrderPaymentReceived(Guid idOrder, OrderPaymentType type, [FromBody] double value)
	{
		var updated = await _orderService.UpdateOrderPaymentReceived(idOrder, type, value);
		return updated.TryGet(out _, out var error) ? NoContent() : error.ToActionResult();
	}
}
