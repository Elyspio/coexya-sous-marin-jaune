import { expect, test } from "@playwright/test";

test("les anciennes routes de commande sont fermées", async ({ request }) => {
	for (const [method, path] of [
		["GET", "/api/orders"],
		["POST", "/api/orders/users/test"],
		["PUT", "/api/orders/00000000-0000-0000-0000-000000000000"],
		["DELETE", "/api/orders/00000000-0000-0000-0000-000000000000"],
	]) {
		const response = await request.fetch(path, { method });
		expect(response.status()).toBe(410);
	}
});
