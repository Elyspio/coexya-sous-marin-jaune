import { useCallback } from "react";
import { type QueryClient, useMutation, useQueryClient } from "@tanstack/react-query";
import { cloneDeep } from "lodash";
import { toast } from "react-toastify";
import type { Order, OrderPaymentType, Sauce } from "@apis/rest/api/generated";
import { getService } from "../api/services";
import { OrderService } from "@services/order.service";
import { extractApiError } from "../api/extractError";
import { usersKeys } from "../users/users.keys";
import { ordersCache } from "./orders.cache";
import { ordersKeys } from "./orders.keys";
import { applySaved, saveOrder } from "./orders.saves";
import { useClientStore } from "@/core/store/clientStore";

type CreateOrderParams = { user: string; acceptDefer?: boolean };

export function useCreateOrder() {
	const qc = useQueryClient();
	return useMutation({
		mutationFn: ({ user, acceptDefer }: CreateOrderParams) => getService(OrderService).createOrder(user, acceptDefer),
		onError: (e) => {
			toast.error(extractApiError(e, "Création impossible."));
		},
		onSuccess: (created) => {
			ordersCache.upsert(qc, created);
			useClientStore.setState({
				altering: { order: created.id },
				mode: { order: "create", record: undefined },
			});
		},
	});
}

export function useDeleteOrder() {
	const qc = useQueryClient();
	return useMutation({
		mutationFn: (id: Order["id"]) => getService(OrderService).deleteOrder(id),
		onError: (e) => {
			toast.error(extractApiError(e, "Suppression impossible."));
		},
		onSuccess: (_data, id) => {
			ordersCache.remove(qc, id);
			void qc.invalidateQueries({ queryKey: usersKeys.list() });
		},
	});
}

/** One save at a time: each one is checked against the version left by the previous one. */
const saveScope = { id: "orders-save" };

const save = (order: Order) => saveOrder((sent, expectedVersion) => getService(OrderService).updateOrder(sent, expectedVersion), order);

/** Shows why a save failed, then what the API really holds. */
function onSaveError(qc: QueryClient, error: unknown, fallback: string) {
	toast.error(extractApiError(error, fallback));
	void qc.invalidateQueries({ queryKey: ordersKeys.list() });
}

export function useUpdateRemoteOrder() {
	const qc = useQueryClient();
	return useMutation({
		mutationKey: ordersKeys.save(),
		scope: saveScope,
		mutationFn: save,
		onError: (e) => onSaveError(qc, e, "Mise à jour impossible."),
		onSuccess: (saved, order) => {
			applySaved(qc, order, saved);
			useClientStore.setState({ mode: {} });
			void qc.invalidateQueries({ queryKey: usersKeys.list() });
		},
	});
}

export type UpdatePaymentReceivedParams = {
	idOrder: Order["id"];
	type: OrderPaymentType;
	value: number;
};

export function useUpdatePaymentReceived() {
	const qc = useQueryClient();
	return useMutation({
		mutationFn: ({ idOrder, type, value }: UpdatePaymentReceivedParams) => getService(OrderService).updatePaymentReceived(idOrder, type, value),
		onError: (e) => {
			toast.error(extractApiError(e, "Mise à jour du paiement impossible."));
		},
		onSuccess: (_data, { idOrder, type, value }) => {
			ordersCache.patch(qc, idOrder, (order) => ({
				...order,
				payments: order.payments.map((p) => (p.type === type ? { ...p, received: value } : p)),
			}));
			void qc.invalidateQueries({ queryKey: usersKeys.list() });
		},
	});
}

type DeleteOrderPaymentParams = {
	idOrder: Order["id"];
	payementType: OrderPaymentType;
};

export function useDeleteOrderPayment() {
	const qc = useQueryClient();
	return useMutation({
		scope: saveScope,
		mutationFn: async ({ idOrder, payementType }: DeleteOrderPaymentParams) => {
			const list = qc.getQueryData<Order[]>(["orders", "list"]);
			const current = list?.find((o) => o.id === idOrder);
			if (!current) throw new Error("Order introuvable dans le cache.");
			const next: Order = cloneDeep(current);
			next.payments = next.payments.filter((p) => p.type !== payementType);
			return save(next);
		},
		onError: (e) => onSaveError(qc, e, "Suppression du paiement impossible."),
		onSuccess: (next) => {
			ordersCache.upsert(qc, next);
			void qc.invalidateQueries({ queryKey: usersKeys.list() });
		},
	});
}

type UpdateSauceQuantityParams = {
	idOrder: Order["id"];
	sauce: Sauce;
	quantity: number;
};

export function useUpdateSauceQuantity() {
	const qc = useQueryClient();
	const { mutate: saveSauces } = useMutation({
		mutationKey: ordersKeys.save(),
		scope: saveScope,
		mutationFn: save,
		onError: (e) => onSaveError(qc, e, "Mise à jour des sauces impossible."),
		onSuccess: (saved, order) => applySaved(qc, order, saved),
	});
	const mutate = useCallback(
		({ idOrder, sauce, quantity }: UpdateSauceQuantityParams) => {
			const current = ordersCache.get(qc, idOrder);
			if (!current?.fries) return;
			const next: Order = cloneDeep(current);
			const sauces = next.fries!.sauces;
			const existing = sauces.find((sq) => sq.sauce === sauce);
			if (existing) existing.amount = quantity;
			else sauces.push({ sauce, amount: quantity });
			// In the cache first: the next change must include this one.
			ordersCache.upsert(qc, next);
			saveSauces(next);
		},
		[qc, saveSauces]
	);
	return { mutate };
}

export function useDuplicateOrder() {
	const qc = useQueryClient();
	const createOrder = useCreateOrder();
	return useCallback(
		async (id: Order["id"]) => {
			const list = qc.getQueryData<Order[]>(["orders", "list"]);
			const burgersList = qc.getQueryData<{ name: string }[]>(["burgers", "list"]) ?? [];
			const old = list?.find((o) => o.id === id);
			if (!old) return;

			const orderName = useClientStore.getState().orderName;
			const created = await createOrder.mutateAsync({ user: orderName ?? old.user, acceptDefer: true });

			const duplicate: Order = {
				...cloneDeep(old),
				date: new Date().toISOString(),
				id: created.id,
				user: orderName ?? old.user,
				payments: [],
				paymentEnabled: created.paymentEnabled,
				version: created.version,
			};
			const missing = duplicate.burgers.filter((b) => !burgersList.some((b2) => b2.name === b.name));
			missing.forEach((burger) => {
				toast.warning(`Le burger "${burger.name}" n'est plus disponible`);
				duplicate.burgers = duplicate.burgers.filter((b) => b.name !== burger.name);
			});

			ordersCache.upsert(qc, duplicate);
		},
		[createOrder, qc]
	);
}
