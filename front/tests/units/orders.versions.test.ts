import { QueryClient } from "@tanstack/react-query";
import { beforeEach, describe, expect, it, vi } from "vite-plus/test";
import type { Order } from "../../src/core/apis/rest/api/generated";
import { ordersCache } from "../../src/core/data/orders/orders.cache";
import { ordersKeys } from "../../src/core/data/orders/orders.keys";
import { ordersRealtime } from "../../src/core/data/orders/orders.realtime";
import { applySaved, saveOrder } from "../../src/core/data/orders/orders.saves";

// `user` stands for the content of the order.
const order = (id: string, user: string, version?: string) => ({ id, user, version }) as Order;
const users = (list: Order[] | undefined) => list?.map((o) => o.user);
const nobody = () => undefined;

let qc: QueryClient;
let id: string;
let ids = 0;
beforeEach(() => {
	qc = new QueryClient();
	// The versions replaced by this tab are kept by order: one order per test.
	id = `order-${ids++}`;
});

describe("loading the orders", () => {
	it("reads again when a message arrives during the read", async () => {
		ordersCache.setList(qc, [order(id, "unpaid", "1")]);
		const fetchAll = vi
			.fn<() => Promise<Order[]>>()
			.mockImplementationOnce(async () => {
				ordersRealtime.onOrderUpdated(qc, order(id, "paid", "2"));
				return [order(id, "unpaid", "1")];
			})
			.mockResolvedValue([order(id, "paid", "2")]);

		expect(users(await ordersCache.load(qc, fetchAll, nobody))).toEqual(["paid"]);
		expect(fetchAll).toHaveBeenCalledTimes(2);
	});

	it("does not bring back an order deleted during the read", async () => {
		ordersCache.setList(qc, [order(id, "deleted", "1")]);
		const fetchAll = vi
			.fn<() => Promise<Order[]>>()
			.mockImplementationOnce(async () => {
				ordersRealtime.onOrderDeleted(qc, id);
				return [order(id, "deleted", "1")];
			})
			.mockResolvedValue([]);

		expect(await ordersCache.load(qc, fetchAll, nobody)).toEqual([]);
	});

	it("reads once without a message, and stops under a steady flow", async () => {
		const quiet = vi.fn(async () => [order(id, "a", "1")]);
		await ordersCache.load(qc, quiet, nobody);
		expect(quiet).toHaveBeenCalledTimes(1);

		let version = 1;
		const busy = vi.fn(async () => {
			ordersRealtime.onOrderUpdated(qc, order(id, "a", `${++version}`));
			return [order(id, "a", `${version}`)];
		});
		await ordersCache.load(qc, busy, nobody);
		expect(busy).toHaveBeenCalledTimes(5);
	});

	it("keeps the draft unless someone else has changed the order", () => {
		ordersCache.setList(qc, [order(id, "draft", "1"), order("other", "old", "1")]);

		expect(users(ordersCache.keepLocal(qc, [order(id, "saved", "1"), order("other", "new", "1")], id))).toEqual(["draft", "new"]);
		expect(users(ordersCache.keepLocal(qc, [order(id, "paid", "2")], id))).toEqual(["paid"]);
		expect(ordersCache.keepLocal(qc, [], id)).toEqual([]);
	});

	it("keeps an order whose save is running", async () => {
		ordersCache.setList(qc, [order(id, "sent", "1")]);
		let finish = (_: Order) => {};
		const saving = qc
			.getMutationCache()
			.build(qc, { mutationKey: ordersKeys.save(), mutationFn: () => new Promise<Order>((resolve) => (finish = resolve)) })
			.execute(order(id, "sent", "1"));
		await vi.waitFor(() => expect(qc.isMutating({ mutationKey: ordersKeys.save() })).toBe(1));

		expect(users(ordersCache.keepLocal(qc, [order(id, "before", "1")], undefined))).toEqual(["sent"]);
		await vi.waitFor(() => {
			finish(order(id, "sent", "2"));
		});
		await saving;
		expect(users(ordersCache.keepLocal(qc, [order(id, "before", "1")], undefined))).toEqual(["before"]);
	});
});

describe("realtime messages", () => {
	it("does not replace a copied order with the empty one it was created from", () => {
		ordersCache.setList(qc, [order(id, "copy", "1")]);

		ordersRealtime.onOrderUpdated(qc, order(id, "empty", "1"));
		expect(ordersCache.get(qc, id)?.user).toBe("copy");

		ordersRealtime.onOrderUpdated(qc, order(id, "changed", "2"));
		expect(ordersCache.get(qc, id)?.user).toBe("changed");
	});

	it("applies every message of a release without versions", () => {
		ordersCache.setList(qc, [order(id, "old")]);
		ordersRealtime.onOrderUpdated(qc, order(id, "new"));
		expect(ordersCache.get(qc, id)?.user).toBe("new");
	});
});

describe("saving an order", () => {
	/** An API that refuses a save based on another version than its own. */
	function api(version: string) {
		const state = { version, content: "" };
		const send = vi.fn(async (sent: Order, expected: string | undefined) => {
			if (expected !== undefined && expected !== state.version) throw new Error("409");
			state.version = `${Number(state.version) + 1}`;
			state.content = sent.user;
			return { ...sent, version: state.version };
		});
		return { state, send };
	}

	it("accepts quick changes made before the previous save is over", async () => {
		const { state, send } = api("1");
		const first = order(id, "drink", "1");
		const second = order(id, "drink+fries", "1");
		ordersCache.setList(qc, [second]);

		applySaved(qc, first, await saveOrder(send, first));
		expect(ordersCache.get(qc, id)).toEqual(order(id, "drink+fries", "2"));
		applySaved(qc, second, await saveOrder(send, second));

		expect(state.content).toBe("drink+fries");
		expect(ordersCache.get(qc, id)).toEqual(order(id, "drink+fries", "3"));
	});

	it("ends on the last save when the message of the first one replaced the cache", async () => {
		const { send } = api("1");
		const first = order(id, "drink", "1");
		const second = order(id, "drink+fries", "1");
		ordersCache.setList(qc, [second]);

		const saved = await saveOrder(send, first);
		ordersRealtime.onOrderUpdated(qc, saved);
		applySaved(qc, first, saved);
		applySaved(qc, second, await saveOrder(send, second));

		expect(ordersCache.get(qc, id)).toEqual(order(id, "drink+fries", "3"));
	});

	it("does not erase the change of someone else", async () => {
		const { state, send } = api("1");
		const stale = order(id, "unpaid", "1");
		state.version = "9";
		await expect(saveOrder(send, stale)).rejects.toThrow("409");

		// Their message arrives between the save and its answer.
		ordersCache.setList(qc, [order(id, "paid", "9")]);
		applySaved(qc, stale, order(id, "unpaid", "8"));
		expect(ordersCache.get(qc, id)?.user).toBe("paid");
	});

	it("works with a release that knows no version", async () => {
		const sent = order(id, "sent");
		ordersCache.setList(qc, [sent]);
		const saved = await saveOrder(async () => undefined, sent);
		applySaved(qc, sent, saved);
		expect(ordersCache.get(qc, id)).toEqual(sent);
	});
});
