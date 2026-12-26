import type { QueryClient } from "@tanstack/react-query";
import type { Order } from "@apis/rest/api/generated";
import { ordersCache } from "./orders.cache";

type Send = (order: Order, expectedVersion: string | undefined) => Promise<Order | undefined>;

/** Versions replaced by a save of this tab: an order edited while the previous save was running is based on the former version. */
const replacedBy = new Map<string, string>();
const keyOf = (id: Order["id"], version: string) => `${id}/${version}`;

function latestVersion(id: Order["id"], version: Order["version"]): string | undefined {
	let latest = version ?? undefined;
	for (let next = latest; next; next = replacedBy.get(keyOf(id, next))) latest = next;
	return latest;
}

/** Saves an order unless someone else has changed it since it was read: the API then answers 409. */
export async function saveOrder(send: Send, order: Order): Promise<Order> {
	const expected = latestVersion(order.id, order.version);
	const saved = await send(order, expected);
	// A release without versions answers nothing.
	if (!saved?.version) return order;
	if (expected) replacedBy.set(keyOf(order.id, expected), saved.version);
	return saved;
}

/** Updates the cache after a save, without losing what the user has typed since. */
export function applySaved(qc: QueryClient, sent: Order, saved: Order) {
	const cached = ordersCache.get(qc, sent.id);
	if (!cached) return;
	if (cached.version === sent.version) ordersCache.upsert(qc, { ...cached, version: saved.version });
	else if (latestVersion(cached.id, cached.version) === saved.version) ordersCache.upsert(qc, saved);
	// Otherwise someone else has changed the order after this save: the cache already holds their version.
}
