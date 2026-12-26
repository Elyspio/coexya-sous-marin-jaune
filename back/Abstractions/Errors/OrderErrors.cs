using Elyspio.Utils.Results;

namespace SousMarinJaune.Api.Abstractions.Errors;

/// <summary>The order deadline has passed: the user must confirm that the order moves to next Thursday.</summary>
public sealed record OrderDeferralRequired()
	: Conflict("order.deferral-required", "L'heure limite est passée. Confirmation requise pour reporter la commande au prochain jeudi.");

public sealed record OrderNotFound()
	: NotFound("order.not-found", "Cette commande n'existe plus.");

public sealed record OrderPaymentNotFound()
	: NotFound("order.payment-not-found", "Ce paiement n'existe plus sur la commande.");

/// <summary>Someone else changed the order since it was read: writing it would undo their change.</summary>
public sealed record OrderChanged()
	: Conflict("order.changed", "La commande a changé entre-temps. Vérifiez-la puis recommencez.");
