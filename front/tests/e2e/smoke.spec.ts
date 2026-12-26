import { expect, test } from "@playwright/test";

test("la page de clôture remplace les commandes", async ({ page }) => {
	await page.emulateMedia({ reducedMotion: "reduce" });
	await page.goto("/");
	await expect(page.getByRole("heading", { name: /Le Sous-Marin Jaune\s*tire sa révérence/ })).toBeVisible();
	await expect(page.getByText(/site de Limonest/)).toBeVisible();
	await expect(page.getByText(/Merci pour ces deux années/)).toBeVisible();
	await expect(page.getByRole("button")).toHaveCount(0);
	await expect(page.locator(".sub")).toHaveCSS("animation-name", "none");
});
