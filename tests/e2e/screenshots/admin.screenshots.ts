import { expect, test, type Page } from "@playwright/test";
import { CreateWizard } from "../admin/createWizard";
import { LuceneIndexesPage } from "../admin/luceneIndexesPage";
import { adminBaseUrl } from "../shared/config";
import { capture } from "../shared/screenshot";

test("Administration dashboard", async ({ page }) => {
  await page.goto(adminBaseUrl);
  const tile = page.getByRole("link", { name: "Lucene Search" });
  await expect(tile).toBeVisible();
  // Outline the application tile so the screenshot points at it.
  await tile.evaluate((element) => {
    element.style.outline = "3px solid #e5291b";
    element.style.outlineOffset = "2px";
  });
  await capture(page, "xperience-administration-dashboard", {
    cropHeight: 530,
  });
});

test("Lucene index listing", async ({ page }) => {
  const indexes = new LuceneIndexesPage(page);

  await indexes.goto();
  await indexes.expectIndexListed();
  await capture(page, "xperience-administration-search-index-list", {
    cropHeight: 500,
  });
});

test("Lucene index overview", async ({ page }) => {
  const indexes = new LuceneIndexesPage(page);

  await indexes.goto();
  await indexes.openInspector("Overview");
  await expect(page.getByTestId("status-health")).toBeVisible();
  await expect(page.getByTestId("inspector-loading")).toHaveCount(0);
  await capture(page, "xperience-administration-search-index-overview", {
    fullHeight: 1600,
  });
});

test("Lucene index configuration", async ({ page }) => {
  const indexes = new LuceneIndexesPage(page);

  await indexes.goto();
  await indexes.openIndex();
  await expect(indexes.configuredChannel()).toBeVisible();
  await capture(page, "xperience-administration-search-index-configuration", {
    fullHeight: 1600,
  });
});

test("Lucene index channel editor", async ({ page }) => {
  const indexes = new LuceneIndexesPage(page);

  await indexes.goto();
  await indexes.openIndex();
  await indexes.openChannelEditor();
  await expect(indexes.panelPaths().first()).toBeVisible();
  await capture(
    page,
    "xperience-administration-search-index-configuration-channel-edit",
  );
});

test("Lucene index path content types", async ({ page }) => {
  const indexes = new LuceneIndexesPage(page);

  await indexes.goto();
  await indexes.openIndex();
  await indexes.openChannelEditor();
  const path = indexes.panelPaths().first();
  await path
    .getByTestId("path-content-types")
    .getByRole("textbox", { name: /^Search / })
    .click();
  await expect(indexes.contentTypeOptions().first()).toBeVisible();
  await capture(
    page,
    "xperience-administration-search-index-configuration-content-types",
  );
});

test("Lucene index search", async ({ page }) => {
  const indexes = new LuceneIndexesPage(page);

  await indexes.goto();
  await indexes.openInspector("Search");
  const rows = page.getByTestId("search-results").getByTestId("table-row");
  await expect(rows.first()).toBeVisible();
  await expect(page.getByTestId("inspector-loading")).toHaveCount(0);
  await capture(page, "xperience-administration-search-index-search");

  await rows.first().click();
  await expect(page.getByTestId("search-panel")).toBeVisible();
  await expect(page.getByTestId("search-panel-fields")).toBeVisible();
  await capture(
    page,
    "xperience-administration-search-index-search-document-details",
  );
});

test("Lucene index search with a filter", async ({ page }) => {
  const indexes = new LuceneIndexesPage(page);

  await indexes.goto();
  await indexes.openInspector("Search");
  const rows = page.getByTestId("search-results").getByTestId("table-row");
  await expect(rows.first()).toBeVisible();

  await page.getByRole("button", { name: "Add filter", exact: true }).click();
  const filter = page.getByTestId("search-filter").last();
  await filter.locator("input").first().click();
  await page
    .getByTestId("menu-item")
    .filter({ has: page.getByText("Title", { exact: true }) })
    .click();
  await expect(page.getByTestId("menu-item")).toHaveCount(0);
  await filter.locator("input").nth(1).fill("coff*");
  await page.getByRole("button", { name: "Search", exact: true }).click();
  await expect(page.getByTestId("inspector-loading")).toHaveCount(0);
  await expect(page.getByTestId("search-total")).toContainText("matching");
  await expect(rows.first()).toContainText(/coff/i);
  await capture(page, "xperience-administration-search-index-search-filtered");
});

// The wizard captures stop before Create, so no index is created.
async function fillIdentity(page: Page, wizard: CreateWizard): Promise<void> {
  await wizard.indexes.openWizard();
  await page.getByLabel("Display name").fill("Articles");
  await page.getByLabel("Code name").fill("Articles");
}

test("Lucene index create wizard identity", async ({ page }) => {
  const wizard = new CreateWizard(page);

  await fillIdentity(page, wizard);
  await expect(page.getByLabel("Code name")).toHaveValue("Articles");
  await capture(page, "xperience-administration-search-index-create-identity");
});

test("Lucene index create wizard content", async ({ page }) => {
  const wizard = new CreateWizard(page);

  await wizard.start("Articles");
  await wizard.openNewChannel();
  await wizard.pathInput().fill("/Articles/%");
  await wizard.indexes.selectContentType(
    wizard.typesSelector(),
    "Article page",
  );
  await expect(wizard.pathInput()).toHaveValue("/Articles/%");
  await capture(page, "xperience-administration-search-index-create-content");
});

test("Lucene index create wizard languages", async ({ page }) => {
  const wizard = new CreateWizard(page);

  await fillIdentity(page, wizard);
  await wizard.next();
  await expect(wizard.content()).toBeVisible();
  await wizard.addChannel("/Articles/%", ["Article page"]);
  await wizard.next();
  await wizard.indexes.selectWizardCheckbox("Languages");
  await expect(
    page.getByRole("checkbox", { name: "Use language fallbacks" }),
  ).toBeChecked();
  await capture(page, "xperience-administration-search-index-create-languages");
});

test("Lucene index create wizard review", async ({ page }) => {
  const wizard = new CreateWizard(page);

  await fillIdentity(page, wizard);
  await wizard.next();
  await expect(wizard.content()).toBeVisible();
  await wizard.addChannel("/Articles/%", ["Article page"]);
  await wizard.selectReusable(["Cafe"]);
  await wizard.toReview();
  await expect(wizard.review()).toContainText("/Articles/%");
  await capture(page, "xperience-administration-search-index-create-review", {
    fullHeight: 1600,
  });
});
