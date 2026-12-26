using Elyspio.Utils.Telemetry;
using Mapster;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using SousMarinJaune.Api.Abstractions.Helpers;
using SousMarinJaune.Api.Abstractions.Interfaces.Hubs;
using SousMarinJaune.Api.Abstractions.Interfaces.Repositories;
using SousMarinJaune.Api.Abstractions.Interfaces.Services;
using SousMarinJaune.Api.Abstractions.Transports.Config;
using SousMarinJaune.Api.Core.Realtime;
using SousMarinJaune.Api.Sockets.Hubs;

namespace SousMarinJaune.Api.Core.Services;

public class ConfigService : IConfigService
{
	private readonly IConfigRepository _configRepository;
	private readonly IHubContext<UpdateHub, IUpdateHub> _hubContext;
	private readonly ILogger<ConfigService> _logger;

	public ConfigService(ILogger<ConfigService> logger, IConfigRepository configRepository, IHubContext<UpdateHub, IUpdateHub> hubContext)
	{
		_logger = logger;
		_configRepository = configRepository;
		_hubContext = hubContext;
	}

	private static ConfigBase DefaultConfig => new()
	{
		Carrier = "Jonathan",
		KitchenOpened = true,
		PaymentEnabled = true
	};

	public async Task<Config> Update(ConfigBase config)
	{
		using var trace = _logger.Trace($"{Log.F(config)}");

		var entity = await _configRepository.Update(config);

		var data = entity.Adapt<Config>();
		await _hubContext.NotifyAsync(clients => clients.ConfigUpdated(data), _logger);

		return data;
	}

	public async Task<Config> Get()
	{
		using var trace = _logger.Trace();

		var entity = await _configRepository.Get() ?? await _configRepository.Create(DefaultConfig);

		return entity.Adapt<Config>();
	}
}