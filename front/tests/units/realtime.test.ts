import "reflect-metadata";
import { QueryClient } from "@tanstack/react-query";
import { afterEach, beforeEach, describe, expect, it, vi } from "vite-plus/test";
import type { Order } from "../../src/core/apis/rest/api/generated";
import { ordersCache } from "../../src/core/data/orders/orders.cache";
import { ordersKeys } from "../../src/core/data/orders/orders.keys";
import { ordersRealtime } from "../../src/core/data/orders/orders.realtime";
import { type UpdateHub, UpdateSocketService } from "../../src/core/services/socket/update.socket.service";

function fakeSocket(start: () => Promise<void>) {
	const handlers: { reconnected?: () => void; closed?: () => void } = {};
	const socket = {
		start: vi.fn(start),
		stop: vi.fn(async () => handlers.closed?.()),
		onreconnected: (callback: () => void) => (handlers.reconnected = callback),
		onclose: (callback: () => void) => (handlers.closed = callback),
	};
	return { socket, hub: socket as unknown as UpdateHub, handlers };
}

describe("UpdateSocketService.keepConnected", () => {
	beforeEach(() => {
		vi.useFakeTimers();
		vi.spyOn(console, "error").mockImplementation(() => undefined);
	});
	afterEach(() => {
		vi.useRealTimers();
		vi.restoreAllMocks();
	});

	it("retries a first connection that fails, then reports it", async () => {
		let attempts = 0;
		const { socket, hub } = fakeSocket(() => (++attempts < 3 ? Promise.reject(new Error("no instance")) : Promise.resolve()));
		const onConnected = vi.fn();

		new UpdateSocketService().keepConnected(hub, onConnected);
		await vi.advanceTimersByTimeAsync(4000);
		expect(onConnected).not.toHaveBeenCalled();
		await vi.advanceTimersByTimeAsync(6000);

		expect(socket.start).toHaveBeenCalledTimes(3);
		expect(onConnected).toHaveBeenCalledTimes(1);
	});

	it("reports every reconnection and starts again after a close by the server", async () => {
		const { socket, hub, handlers } = fakeSocket(() => Promise.resolve());
		const onConnected = vi.fn();

		new UpdateSocketService().keepConnected(hub, onConnected);
		await vi.advanceTimersByTimeAsync(0);
		handlers.reconnected?.();
		expect(onConnected).toHaveBeenCalledTimes(2);

		handlers.closed?.();
		await vi.advanceTimersByTimeAsync(5000);
		expect(socket.start).toHaveBeenCalledTimes(2);
		expect(onConnected).toHaveBeenCalledTimes(3);
	});

	it("does not reconnect once stopped", async () => {
		const { socket, hub } = fakeSocket(() => Promise.resolve());

		const stop = new UpdateSocketService().keepConnected(hub, vi.fn());
		await vi.advanceTimersByTimeAsync(0);
		stop();
		await vi.advanceTimersByTimeAsync(20_000);

		expect(socket.start).toHaveBeenCalledTimes(1);
	});
});

describe("reload after a connection", () => {
	const order = (id: string, user: string) => ({ id, user }) as Order;

	it("marks the orders, the balances and the config as stale", () => {
		const qc = new QueryClient();
		const keys = [
			["orders", "list"],
			["users", "list"],
			["config", "current"],
		];
		for (const key of keys) qc.setQueryData(key, []);

		ordersRealtime.onConnected(qc);

		for (const key of keys) expect(qc.getQueryState(key)?.isInvalidated).toBe(true);
	});

	it("keeps the unsaved changes of the order being edited", () => {
		const qc = new QueryClient();
		qc.setQueryData(ordersKeys.list(), [order("a", "draft"), order("b", "old")]);

		const list = [order("a", "saved"), order("b", "new"), order("c", "added")];

		expect(ordersCache.keepDraft(qc, list, "a").map((o) => o.user)).toEqual(["draft", "new", "added"]);
		expect(ordersCache.keepDraft(qc, list, undefined)).toEqual(list);
		// Deleted by someone else meanwhile: the draft does not bring it back.
		expect(ordersCache.keepDraft(qc, [order("b", "new")], "a").map((o) => o.id)).toEqual(["b"]);
	});
});
