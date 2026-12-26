using Mapster;
using Microsoft.AspNetCore.Mvc.Formatters;
using MongoDB.Bson;
using Elyspio.Utils.Telemetry;
using Elyspio.Utils.Telemetry.MongoDB.Extensions;
using SousMarinJaune.Api.Abstractions.Extensions;
using SousMarinJaune.Api.Abstractions.Helpers;
using SousMarinJaune.Api.Abstractions.Interfaces.Injections;
using SousMarinJaune.Api.ExternalApi.Injections;
using SousMarinJaune.Api.Core.Injections;
using SousMarinJaune.Api.Db.Injections;
using SousMarinJaune.Api.Web.Utils;
using System.Text.Json.Serialization;
using StackExchange.Redis;
using SousMarinJaune.Api.ServiceDefaults;
using SousMarinJaune.Api.Web.Technical.Extensions;

namespace SousMarinJaune.Api.Web.Server;

public class ServerBuilder
{
	private readonly string _frontPath = Env.Get("FRONT_PATH", "/front");

	public ServerBuilder(string[] args)
	{
		var builder = WebApplication.CreateBuilder(args);

		builder.Configuration.AddCommon();
		

		// Serilog console, plus traces, metrics and logs over OTLP when OTEL_EXPORTER_OTLP_ENDPOINT is set (Aspire, K8s chart).
		builder.AddElyspioTelemetry(options => options.Tracing = tracing => tracing.AddAppMongoInstrumentation());

		
		
		builder.Services.AddResponseCompression();
		builder.Services.AddResponseCaching();
		

		builder.Services.AddModule<ExternalApiModule>(builder.Configuration);
		builder.Services.AddModule<CoreModule>(builder.Configuration);
		builder.Services.AddModule<DatabaseModule>(builder.Configuration);

		// Convert Enum to String 
		builder.Services.AddControllers(o =>
				{
					o.Conventions.Add(new ControllerDocumentationConvention());
					o.OutputFormatters.RemoveType<StringOutputFormatter>();
				}
			)
			.AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

		builder.Services.AddVersioning().AddSwaggerVersioning(builder.Configuration);

		builder.AddOidcSupport();
		
		// Setup SPA Serving
		if (builder.Environment.IsProduction()) Console.WriteLine($"Server in production, serving SPA from {_frontPath} folder");

		var signalR = builder.Services.AddSignalR(options => { options.EnableDetailedErrors = true; })
			.AddJsonProtocol(options =>
				{
					options.PayloadSerializerOptions.IncludeFields = true;
					options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
				}
			);

		// Several instances: a client connected to one must hear about the changes made through another.
		// Without a connection string, single instance. A lost Redis only stops the realtime updates.
		var redis = builder.Configuration.GetConnectionString("Redis");
		if (!string.IsNullOrWhiteSpace(redis))
		{
			signalR.AddStackExchangeRedis(redis, options =>
			{
				options.Configuration.ChannelPrefix = RedisChannel.Literal("coexya-sous-marin-jaune");
				// Fail and connect again on the next use: a connection opened while Redis is down would publish
				// once it is back, but never receive anything.
				options.Configuration.AbortOnConnectFail = true;
				// A master lost in a power cut closes nothing: notice its silence, to follow the Sentinel failover within a minute.
				options.Configuration.KeepAlive = 5;
				options.Configuration.AsyncTimeout = 2000;
			});
		}

		builder.AddDefaultHealthChecks();
		
		Application = builder.Build();
	}

	public WebApplication Application { get; }
}