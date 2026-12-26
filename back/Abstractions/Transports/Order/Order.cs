using SousMarinJaune.Api.Abstractions.Transports.Order.Base;
using System.ComponentModel.DataAnnotations;

namespace SousMarinJaune.Api.Abstractions.Transports.Order;

public class Order : OrderBase
{
	[Required] public required Guid Id { get; set; }

	/// <summary>Version of an order last written by a release without versions.</summary>
	public const string InitialVersion = "0";

	/// <summary>Changes on each write. Read only: an update gives the version it is based on apart.</summary>
	public string? Version { get; set; }
}