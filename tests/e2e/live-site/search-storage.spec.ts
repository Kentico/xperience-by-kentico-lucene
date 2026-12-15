import fs from "node:fs";
import path from "node:path";
import { expect, test, type Page } from "@playwright/test";
import {
  localIndexFolder,
  luceneStorage,
  searchRebuildHook,
} from "../shared/config";
import { openCoffeeSearchWhenReady } from "../shared/search";

const indexName = "DancingGoatGlobal";
const rebuildUrl = `/api/lucene/indexes/${indexName}/rebuild`;
const rebuildHookHeader = "X-Lucene-Rebuild-Hook";
const coffeeSearchUrl = "/search?query=coffee&pageSize=1";

// Generation folders written to local storage since a point in time.
function localGenerationsWrittenSince(since: number): string[] {
  const folder = localIndexFolder(indexName);
  if (!fs.existsSync(folder)) {
    return [];
  }

  return fs
    .readdirSync(folder, { withFileTypes: true })
    .filter((entry) => entry.isDirectory() && entry.name.startsWith("i-g"))
    .filter(
      (entry) => fs.statSync(path.join(folder, entry.name)).mtimeMs >= since,
    )
    .map((entry) => entry.name);
}

async function rebuildAndWaitForResults(page: Page): Promise<void> {
  const response = await page.request.post(rebuildUrl, {
    headers: { [rebuildHookHeader]: searchRebuildHook },
  });
  expect(response.status()).toBe(202);

  // Publishing moves the new generation's taxonomy and index folders into place. On Azure Blob storage
  // it used to fail for every faceted index, leaving search unavailable; on Amazon S3 a republish could
  // skip copying files.
  await expect
    .poll(
      async () => {
        await page.goto(coffeeSearchUrl);
        return page.locator(".search-result").count();
      },
      {
        timeout: 30_000,
        intervals: [1_000],
        message: `The rebuilt index (${luceneStorage} storage) did not return coffee results within 30 seconds.`,
      },
    )
    .toBeGreaterThan(0);
  await expect(page.locator(".search-unavailable")).toHaveCount(0);
}

test.describe(`DancingGoat Lucene index storage (${luceneStorage})`, () => {
  test("rebuilds the faceted index twice and still serves results with facets", async ({
    page,
  }) => {
    expect(
      searchRebuildHook,
      "Set DancingGoatSearch:RebuildHook in appsettings.Development.json or LUCENE_REBUILD_HOOK.",
    ).not.toBe("");
    const startedAt = Date.now();
    await openCoffeeSearchWhenReady(page);

    // Two rebuilds: the second publishes the same generation again over the first one's trash.
    await rebuildAndWaitForResults(page);
    await rebuildAndWaitForResults(page);

    await page.getByRole("link", { name: "Products" }).click();
    const facetOptions = page.locator(
      "details.search-facet ul.search-facet-options a",
    );
    await expect(facetOptions.nth(1)).toBeVisible();
    await facetOptions.nth(1).click();

    await expect(page.locator(".search-filter-chip").first()).toBeVisible();
    await expect(page.locator(".search-result").first()).toBeVisible();

    // The rebuilds wrote their generations to the configured storage only.
    expect(
      localGenerationsWrittenSince(startedAt).length > 0,
      `Index generations written to the local App_Data folder with ${luceneStorage} storage.`,
    ).toBe(luceneStorage === "local");
  });
});
