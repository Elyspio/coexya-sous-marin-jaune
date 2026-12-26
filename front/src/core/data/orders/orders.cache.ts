import type { QueryClient } from "@tanstack/react-query";
import type { Order } from "@apis/rest/api/generated";
import { ordersKeys } from "./orders.keys";

/** Reads of the list in a row at most, when it keeps changing. */
const MAX_READS = 5;

/** Number of changes made to the list by a message or a save. */
let changes = 0;

type Updater = (order: Order) => Order;

export const ordersCache = {
	setList(qc: QueryClient, list: Order[]) {
		qc.setQueryData<Order[]>(ordersKeys.list(), list);
	},
	get(qc: QueryClient, id: Order["id"]) {
		return qc.getQueryData<Order[]>(ordersKeys.list())?.find((o) => o.id === id);
	},
	/**
	 * Reads the orders again when one changes in the cache during the read: the answer may be older than that change.
	 * Bounded, so that a steady flow of messages cannot hold the list back.
	 */
	async load(qc: QueryClient, fetchAll: () => Promise<Order[]>, getEditedId: () => Order["id"] | undefined) {
		for (let attempt = 1; ; attempt++) {
			const before = changes;
			const list = await fetchAll();
			if (before === changes || attempt === MAX_READS) return ordersCache.keepLocal(qc, list, getEditedId());
		}
	},
	/**
	 * The order being edited, or whose save is running, is ahead of the API: a reload must not undo what the user typed.
	 * If someone else has changed it since, their version wins, as when their realtime message arrives.
	 */
	keepLocal(qc: QueryClient, list: Order[], editedId: Order["id"] | undefined) {
		const saving = qc.getMutationCache().findAll({ mutationKey: ordersKeys.save(), status: "pending" });
		const local = new Set([editedId, ...saving.map((mutation) => (mutation.state.variables as Order).id)]);
		return list.map((order) => {
			const cached = local.has(order.id) ? ordersCache.get(qc, order.id) : undefined;
			return cached?.version === order.version ? (cached ?? order) : order;
		});
	},
	upsert(qc: QueryClient, order: Order) {
		changes++;
		qc.setQueryData<Order[]>(ordersKeys.list(), (old) => {
			if (!old) return [order];
			const idx = old.findIndex((o) => o.id === order.id);
			if (idx < 0) return [...old, order];
			return [...old.slice(0, idx), order, ...old.slice(idx + 1)];
		});
	},
	remove(qc: QueryClient, id: Order["id"]) {
		changes++;
		qc.setQueryData<Order[]>(ordersKeys.list(), (old) => {
			if (!old) return old;
			return old.filter((o) => o.id !== id);
		});
	},
	patch(qc: QueryClient, id: Order["id"], updater: Updater) {
		qc.setQueryData<Order[]>(ordersKeys.list(), (old) => {
			if (!old) return old;
			const idx = old.findIndex((o) => o.id === id);
			if (idx < 0) return old;
			const next = updater(old[idx]);
			if (next === old[idx]) return old;
			return [...old.slice(0, idx), next, ...old.slice(idx + 1)];
		});
	},
};
