using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using SousMarinJaune.Api.Abstractions.Interfaces.Repositories;
using SousMarinJaune.Api.Abstractions.Models;
using SousMarinJaune.Api.Abstractions.Transports.Config;
using SousMarinJaune.Api.Db.Repositories.Internal;

namespace SousMarinJaune.Api.Db.Repositories;

public class ConfigRepository : BaseRepository<ConfigEntity>, IConfigRepository
{
	/// <summary>Id of the config created on an empty database: fixed, so that instances starting together create only one.</summary>
	private static readonly ObjectId InitialId = new("000000000000000000000001");

	public ConfigRepository(IConfiguration configuration, ILogger<BaseRepository<ConfigEntity>> baseLogger) : base(configuration, baseLogger)
	{
	}

	public async Task<ConfigEntity> Update(ConfigBase config)
	{
		var update = Builders<ConfigEntity>.Update
			.Set(c => c.Carrier, config.Carrier)
			.Set(c => c.KitchenOpened, config.KitchenOpened)
			.Set(c => c.PaymentEnabled, config.PaymentEnabled);

		return await EntityCollection.FindOneAndUpdateAsync(Builders<ConfigEntity>.Filter.Empty, update, new()
		{
			IsUpsert = true,
			ReturnDocument = ReturnDocument.After
		});
	}

	public async Task<ConfigEntity> Create(ConfigBase config)
	{
		// Changes nothing when another instance has just created it, even if an admin has updated it since.
		var create = Builders<ConfigEntity>.Update
			.SetOnInsert(c => c.Carrier, config.Carrier)
			.SetOnInsert(c => c.KitchenOpened, config.KitchenOpened)
			.SetOnInsert(c => c.PaymentEnabled, config.PaymentEnabled);

		return await EntityCollection.FindOneAndUpdateAsync(Builders<ConfigEntity>.Filter.Eq(c => c.Id, InitialId), create, new()
		{
			IsUpsert = true,
			ReturnDocument = ReturnDocument.After
		});
	}

	public async Task<ConfigEntity> Get()
	{
		return await EntityCollection.AsQueryable().FirstOrDefaultAsync();
	}
}