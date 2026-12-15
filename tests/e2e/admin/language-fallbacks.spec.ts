import { expect, test, type Page } from "@playwright/test";
import { adminBaseUrl, searchRebuildHook } from "../shared/config";

const indexName = "SpanishPages";
const searchPath = "/es/buscar-indice-espanol";
const englishOnlyTitle = "The Resilient Robusta: A Coffee with Character";
const englishOnlyQuery = "resilient";
const spanishTitle = "Orígenes del Bourbon Arábica";

async function openIndex(page: Page): Promise<void> {
  await page.goto(`${adminBaseUrl}/lucene/indexes`);
  const indexRow = page.getByRole("row").filter({
    has: page.getByRole("cell", { name: indexName, exact: true }),
  });
  await indexRow.getByRole("link").first().click();
  await page
    .getByTestId("side-navigation-vertical-menu")
    .getByRole("link", { name: "Configuration", exact: true })
    .click();
  await expect(
    page
      .getByTestId("config-settings")
      .getByText(indexName, { exact: true })
      .last(),
  ).toBeVisible();
}

async function usesLanguageFallbacks(page: Page): Promise<boolean> {
  const languages = page.getByTestId("config-languages");
  await expect(languages).toContainText(/Language fallbacks\s*(Used|Not used)/);
  return !(await languages.innerText()).includes("Not used");
}

async function setLanguageFallbacks(
  page: Page,
  useLanguageFallbacks: boolean,
): Promise<void> {
  await openIndex(page);
  if ((await usesLanguageFallbacks(page)) !== useLanguageFallbacks) {
    await page
      .getByRole("button", { name: "Edit languages", exact: true })
      .click();
    const panel = page.getByTestId("config-panel");
    const checkbox = panel.getByRole("checkbox", {
      name: "Use language fallbacks",
    });
    await checkbox.press("Space");
    await expect(checkbox).toBeChecked({ checked: useLanguageFallbacks });
    await page.getByRole("button", { name: "Save", exact: true }).click();
    await expect(
      page.getByText(/^Index edited\. Saving does not rebuild the index\./),
    ).toBeVisible();
    await expect(panel).toHaveCount(0);
  }
  await page.reload();
  expect(await usesLanguageFallbacks(page)).toBe(useLanguageFallbacks);
}

async function rebuildIndex(page: Page): Promise<void> {
  const response = await page.request.post(
    `/api/lucene/indexes/${indexName}/rebuild`,
    { headers: { "X-Lucene-Rebuild-Hook": searchRebuildHook } },
  );
  expect(response.status()).toBe(202);

  // Wait for translated content so an empty or rebuilding index cannot pass the exclusion check.
  await expect
    .poll(
      async () => {
        await page.goto(`${searchPath}?query=Bourbon`);
        return page
          .locator(".search-result")
          .getByRole("link", { name: spanishTitle, exact: true })
          .count();
      },
      {
        timeout: 60_000,
        intervals: [1_000, 2_000, 5_000],
        message:
          "The Spanish index rebuild did not produce translated content.",
      },
    )
    .toBe(1);
  await expect(page.getByRole("search")).toHaveAttribute(
    "data-search-index",
    indexName,
  );
  await expect(page.locator(".search-unavailable")).toHaveCount(0);
}

async function searchForEnglishOnlyPage(page: Page): Promise<void> {
  const response = await page.goto(searchPath);
  expect(response?.status()).toBe(200);
  const searchForm = page.getByRole("search");
  await expect(searchForm).toHaveAttribute("data-search-index", indexName);
  await searchForm.getByRole("searchbox").fill(englishOnlyQuery);
  await searchForm.getByRole("button").click();
  await expect(page).toHaveURL(
    (url) => url.searchParams.get("query") === englishOnlyQuery,
  );
  await expect(page.locator(".search-unavailable")).toHaveCount(0);
}

test("Spanish-only search excludes English content when language fallbacks are disabled", async ({
  page,
}) => {
  test.setTimeout(240_000);
  expect(
    searchRebuildHook,
    "The SpanishPages rebuild hook must be configured.",
  ).not.toBe("");
  await openIndex(page);
  const originalUseLanguageFallbacks = await usesLanguageFallbacks(page);

  try {
    await test.step("English-only content is searchable with fallbacks enabled", async () => {
      await setLanguageFallbacks(page, true);
      await rebuildIndex(page);
      await searchForEnglishOnlyPage(page);
      await expect(
        page
          .locator(".search-result")
          .getByRole("link", { name: englishOnlyTitle, exact: true }),
      ).toBeVisible();
    });

    await test.step("Disabling fallbacks excludes English-only content after rebuilding", async () => {
      await setLanguageFallbacks(page, false);
      await rebuildIndex(page);
      await searchForEnglishOnlyPage(page);
      await expect(page.locator(".search-count")).toHaveText("0 resultados");
      await expect(page.locator(".search-result")).toHaveCount(0);
      await expect(page.locator(".search-empty")).toBeVisible();
    });
  } finally {
    await setLanguageFallbacks(page, originalUseLanguageFallbacks);
    await rebuildIndex(page);
  }
});
