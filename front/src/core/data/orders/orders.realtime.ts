import type { QueryClient } from "@tanstack/react-query";
import type { Config, Order } from "@apis/rest/api/generated";
import { ordersCache } from "./orders.cache";
import { ordersKeys } from "./orders.keys";
import { usersKeys } from "../users/users.keys";
import { configKeys } from "../config/config.keys";

export const ordersRealtime = {
	/** Reloads what the realtime messages keep up to date: those sent before the connection are lost. */
	onConnected(qc: QueryClient) {
		void qc.invalidateQueries({ queryKey: ordersKeys.list() });
		void qc.invalidateQueries({ queryKey: usersKeys.list() });
		void qc.invalidateQueries({ queryKey: configKeys.current() });
	},
	onOrderUpdated(qc: QueryClient, order: Order) {
		ordersCache.upsert(qc, order);
		void qc.invalidateQueries({ queryKey: usersKeys.list() });
	},
	onOrderDeleted(qc: QueryClient, id: Order["id"]) {
		ordersCache.remove(qc, id);
		void qc.invalidateQueries({ queryKey: usersKeys.list() });
	},
	onConfigUpdated(qc: QueryClient, config: Config) {
		qc.setQueryData(configKeys.current(), config);
	},
};
