using Elyspio.Utils.Results;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using SousMarinJaune.Api.Abstractions.Errors;
using SousMarinJaune.Api.Abstractions.Extensions;
using SousMarinJaune.Api.Abstractions.Interfaces.Repositories;
using SousMarinJaune.Api.Abstractions.Models;
using SousMarinJaune.Api.Abstractions.Transports.Order;
using SousMarinJaune.Api.Abstractions.Transports.Order.Payment;
using SousMarinJaune.Api.Db.Repositories.Internal;

namespace SousMarinJaune.Api.Db.Repositories;

internal class OrderRepository : BaseRepository<OrderEntity>, IOrderRepository
{
	private const int MaxAttempts = 5;

	private static readonly FindOneAndUpdateOptions<OrderEntity> ReturnUpdated = new() { ReturnDocument = ReturnDocument.After };

	public OrderRepository(IConfiguration configuration, ILogger<BaseRepository<OrderEntity>> baseLogger) : base(configuration, baseLogger)
	{
	}


	public async Task<OrderEntity> Create(string userName, bool paymentEnabled, DateTime date)
	{
		var order = new OrderEntity
		{
			Burgers = new(),
			Date = date,
			User = userName,
			Student = false,
			Payments = new(),
			PaymentEnabled = paymentEnabled,
			Version = NewVersion()
		};
		await EntityCollection.InsertOneAsync(order);
		return order;
	}

	public async Task<List<OrderEntity>> GetAll()
	{
		return await EntityCollection.AsQueryable().ToListAsync();
	}

	public async Task<List<OrderEntity>> GetForUser(string user)
	{
		return await EntityCollection.AsQueryable().Where(order => order.User == user).ToListAsync();
	}

	public async Task Delete(Guid order)
	{
		await EntityCollection.DeleteOneAsync(o => o.Id == order.AsObjectId());
	}

	public async Task<Result<OrderEntity>> Update(OrderEntity order, string expectedVersion)
	{
		for (var attempt = 0; attempt < MaxAttempts; attempt++)
		{
			var current = await EntityCollection.AsQueryable().FirstOrDefaultAsync(o => o.Id == order.Id);
			if (current is null) return new OrderNotFound();
			if (expectedVersion is not null && expectedVersion != (current.Version ?? Order.InitialVersion)) return new OrderChanged();

			order.Version = NewVersion();
			var result = await EntityCollection.ReplaceOneAsync(Unchanged(current), order);
			if (result.MatchedCount == 1) return order;
		}

		return new OrderChanged();
	}

	public async Task<OrderEntity> AddPayment(OrderEntity order, OrderPayment payment)
	{
		var update = Builders<OrderEntity>.Update.Push(o => o.Payments, payment).Set(o => o.Version, NewVersion());

		return await EntityCollection.FindOneAndUpdateAsync(Unchanged(order), update, ReturnUpdated);
	}

	public async Task<List<OrderEntity>> MergeUsers(string newName, List<string> users)
	{
		var ids = await EntityCollection.AsQueryable().Where(order => users.Contains(order.User)).Select(order => order.Id).ToListAsync();

		var orders = await Task.WhenAll(ids.Select(id =>
		{
			var update = Builders<OrderEntity>.Update.Set(o => o.User, newName).Set(o => o.Version, NewVersion());
			return EntityCollection.FindOneAndUpdateAsync<OrderEntity>(o => o.Id == id, update, ReturnUpdated);
		}));

		// Without the orders deleted meanwhile.
		return orders.OfType<OrderEntity>().ToList();
	}

	public async Task<OrderEntity> UpdateOrderPaymentReceived(Guid idOrder, OrderPaymentType type, double value)
	{
		var id = idOrder.AsObjectId();
		var update = Builders<OrderEntity>.Update
			.Set(order => order.Payments.FirstMatchingElement().Received, value)
			.Set(order => order.Version, NewVersion());

		return await EntityCollection.FindOneAndUpdateAsync<OrderEntity>(order => order.Id == id && order.Payments.Any(p => p.Type == type), update, ReturnUpdated);
	}

	/// <summary>A random value, not a counter: a release without versions removes it, and a counter would then start again.</summary>
	private static string NewVersion() => Guid.NewGuid().ToString("N");

	/// <summary>The order as it was read. A null version also matches a missing one.</summary>
	private static FilterDefinition<OrderEntity> Unchanged(OrderEntity read)
	{
		return Builders<OrderEntity>.Filter.Where(o => o.Id == read.Id && o.Version == read.Version);
	}
}
