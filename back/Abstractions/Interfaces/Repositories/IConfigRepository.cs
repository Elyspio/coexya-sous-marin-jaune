using SousMarinJaune.Api.Abstractions.Models;
using SousMarinJaune.Api.Abstractions.Transports.Config;

namespace SousMarinJaune.Api.Abstractions.Interfaces.Repositories;

public interface IConfigRepository
{
	Task<ConfigEntity> Update(ConfigBase config);

	/// <summary>Creates the config of an empty database, or returns the one another instance has just created.</summary>
	Task<ConfigEntity> Create(ConfigBase config);

	Task<ConfigEntity?> Get();
}