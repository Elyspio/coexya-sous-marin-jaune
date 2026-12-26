import * as signalR from "@microsoft/signalr";
import { HubConnection, LogLevel } from "@microsoft/signalr";
import { Config, Order } from "@apis/rest/api/generated";
import { injectable } from "inversify";

export interface UpdateHub extends HubConnection {
	on(event: "OrderUpdated", callback: (order: Order) => void): void;

	on(event: "OrderDeleted", callback: (orderId: Order["id"]) => void): void;

	on(event: "ConfigUpdated", callback: (config: Config) => void): void;
}

const RETRY_DELAY = 5000;

@injectable()
export class UpdateSocketService {
	createSocket() {
		return new signalR.HubConnectionBuilder()
			.withUrl(`${window.config.endpoints.core}/ws/update`, {
				// The API runs on several instances: a negotiation could reach another one than the connection itself.
				skipNegotiation: true,
				transport: signalR.HttpTransportType.WebSockets,
			})
			.configureLogging(LogLevel.Information)
			.withAutomaticReconnect({ nextRetryDelayInMilliseconds: () => RETRY_DELAY })
			.build() as UpdateHub;
	}

	/**
	 * Keeps the socket connected until the returned function is called.
	 * `onConnected` runs after each connection: the messages sent in the meantime are lost, so the data must be reloaded.
	 */
	keepConnected(socket: UpdateHub, onConnected: () => void) {
		let stopped = false;
		let retry: ReturnType<typeof setTimeout> | undefined;

		// The automatic reconnection covers neither a first connection that fails nor a close decided by the server.
		const start = async () => {
			try {
				await socket.start();
				if (!stopped) onConnected();
			} catch (err) {
				if (stopped) return;
				console.error("Failed to start update socket", err);
				retry = setTimeout(() => void start(), RETRY_DELAY);
			}
		};

		socket.onreconnected(onConnected);
		socket.onclose(() => {
			if (!stopped) retry = setTimeout(() => void start(), RETRY_DELAY);
		});
		void start();

		return () => {
			stopped = true;
			clearTimeout(retry);
			void socket.stop();
		};
	}
}
