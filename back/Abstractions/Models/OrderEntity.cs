using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using SousMarinJaune.Api.Abstractions.Transports.Order.Base;

namespace SousMarinJaune.Api.Abstractions.Models;

[BsonIgnoreExtraElements]
public class OrderEntity : OrderBase
{
	[BsonId]
	[BsonRepresentation(BsonType.ObjectId)]
	public ObjectId Id { get; init; }

	/// <summary>Changes on each write. Missing on the orders last written by a release without versions.</summary>
	public string? Version { get; set; }
}