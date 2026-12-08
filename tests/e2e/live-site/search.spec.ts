import { expect, test } from "@playwright/test";
import { searchRebuildHook } from "../shared/config";
import { openCoffeeSearchWhenReady } from "../shared/search";

const rebuildUrl = "/api/lucene/indexes/DancingGoatGlobal/rebuild";
const rebuildHookHeader = "X-Lucene-Rebuild-Hook";
const coffeeSearchUrl = "/search?query=coffee&pageSize=1";

test.describe("DancingGoat Lucene search", () => {
  test("rejects a rebuild request with the wrong hook", async ({ request }) => {
    const response = await request.post(rebuildUrl, {
      headers: { [rebuildHookHeader]: "not-the-rebuild-hook" },
    });

    expect(response.status()).toBe(401);
  });

  test("rebuild hook empties the index, then search results return", async ({
    page,
  }) => {
    expect(
      searchRebuildHook,
      "Set DancingGoatSearch:RebuildHook in appsettings.Development.json or LUCENE_REBUILD_HOOK.",
    ).not.toBe("");
    await openCoffeeSearchWhenReady(page);

    const response = await page.request.post(rebuildUrl, {
      headers: { [rebuildHookHeader]: searchRebuildHook },
    });
    expect(response.status()).toBe(202);

    // The rebuild removes the published index before it returns, and the indexing queue
    // publishes the new generation later, so search goes results -> unavailable -> results.
    await page.goto(coffeeSearchUrl);
    await expect(page.locator(".search-unavailable")).toBeVisible();
    await expect(page.locator(".search-result")).toHaveCount(0);

    await expect
      .poll(
        async () => {
          await page.goto(coffeeSearchUrl);
          return page.locator(".search-result").count();
        },
        {
          timeout: 20_000,
          intervals: [1_000],
          message:
            "The rebuilt index did not return coffee results within 20 seconds.",
        },
      )
      .toBeGreaterThan(0);
    await expect(page.locator(".search-unavailable")).toHaveCount(0);
  });

  test("waits for coffee search results and pages through them", async ({
    page,
  }) => {
    await openCoffeeSearchWhenReady(page);

    await expect(page.locator(".search-count")).toContainText(/\d+ results/);
    await expect(page.locator(".search-result")).toHaveCount(1);
    await expect(
      page.getByRole("navigation", { name: "Search result pages" }),
    ).toBeVisible();

    await page.getByRole("link", { name: "Next" }).click();
    await expect(page).toHaveURL(/[?&]page=2(?:&|$)/);
    await expect(page.locator(".search-result")).toHaveCount(1);
  });

  test("filters coffee results by content type and taxonomy facet", async ({
    page,
  }) => {
    await openCoffeeSearchWhenReady(page);
    await page.getByRole("link", { name: "Products" }).click();
    await expect(page.getByRole("link", { name: "Products" })).toHaveAttribute(
      "aria-current",
      "true",
    );

    const facetOptions = page.locator(
      "details.search-facet ul.search-facet-options a",
    );
    await expect(facetOptions.nth(1)).toBeVisible();
    await facetOptions.nth(1).click();

    await expect(page.locator(".search-active-filters")).toBeVisible();
    await expect(page.locator(".search-filter-chip").first()).toBeVisible();
    await expect(page.locator(".search-result").first()).toBeVisible();
  });

  test("serves the localized Spanish search page", async ({ page }) => {
    const response = await page.goto("/es/buscar?query=caf%C3%A9");

    expect(response?.status()).toBe(200);
    await expect(page.getByRole("heading", { level: 1 })).not.toHaveText(
      "Search",
    );
    await expect(page.getByRole("searchbox")).toHaveValue("café");
  });
});
