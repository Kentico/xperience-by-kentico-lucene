import { expect, test } from "@playwright/test";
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
  await capture(page, "xperience-administration-search-index-edit-form", {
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
    "xperience-administration-search-index-edit-form-channel-configuration-edit",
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
    "xperience-administration-search-index-edit-form-paths-edit",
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

test("Lucene index create wizard", async ({ page }) => {
  const wizard = new CreateWizard(page);

  // The wizard is left before its final step, so no index is created.
  await wizard.start("Articles");
  await wizard.openNewChannel();
  await wizard.pathInput().fill("/Articles/%");
  await wizard.indexes.selectContentType(
    wizard.typesSelector(),
    "Article page",
  );
  await expect(wizard.pathInput()).toHaveValue("/Articles/%");
  await capture(page, "xperience-administration-search-index-create");
});
