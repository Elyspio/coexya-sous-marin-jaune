import { useEffect } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { getService } from "../api/services";
import { UpdateSocketService } from "@services/socket/update.socket.service";
import { ordersRealtime } from "../orders/orders.realtime";

export function useInitApp() {
	const qc = useQueryClient();

	useEffect(() => {
		const updateSocketService = getService(UpdateSocketService);
		const socket = updateSocketService.createSocket();

		socket.on("OrderUpdated", (order) => ordersRealtime.onOrderUpdated(qc, order));
		socket.on("OrderDeleted", (orderId) => ordersRealtime.onOrderDeleted(qc, orderId));
		socket.on("ConfigUpdated", (config) => ordersRealtime.onConfigUpdated(qc, config));

		return updateSocketService.keepConnected(socket, () => ordersRealtime.onConnected(qc));
	}, [qc]);
}
