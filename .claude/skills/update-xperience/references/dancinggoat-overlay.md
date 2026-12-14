# DancingGoat Lucene overlay

The sample exercises Lucene search on Xperience 31.10.0. Its library minimum is
31.6.0; SDK 11 and .NET 10 are the tooling/target baselines.
Keep public APIs, package graph, sample identities, and existing tests stable.

| Path (relative to `examples/DancingGoat`) | Retained overlay |
| --- | --- |
| `DancingGoat.csproj` | Intentional aggregate `ProjectReference` to `../../src/Kentico.Xperience.Lucene/Kentico.Xperience.Lucene.csproj`; not separate Core/Admin references. UserSecretsId `ecf97e0b-2de4-4b70-a247-e9e3ab70b113`, net10.0, separated-admin conditions, management API, MJML, Amazon storage, AngleSharp and Lucene.Net.Highlighter references. Standard Release packaging embeds the admin client assets. |
| `Program.cs` | `using DancingGoat.Search`, `SearchPage.CONTENT_TYPE_NAME` in Page Builder types, `AddDancingGoatLuceneServices(builder.Configuration)`, `MapDancingGoatSearchRebuildHook()` after `MapRoutes()`, local environment and Management API registrations/middleware; existing localization, membership and routes. |
| `Search/` | Preserve **every** file: indexing strategy, facets and facet definition, service, controller, page/result models, search page template properties, startup extensions, index rebuild module, rebuild hook endpoint and storage initialization module. |
| `Search/DancingGoatSearchIndexingStrategy.cs` | Article/product document mapping, linked-product reindexing, secured-item field, content-type facet and taxonomy facets. Keep `INDEX_NAME` and `STRATEGY_NAME`. |
| `Search/DancingGoatSearchService.cs` | Analyzer-based boosted phrase/term query, language and member filtering, drill-sideways facet counts, localized labels, sort, paging and highlighting; reports search unavailable while the index is missing, no generation is published or a search throws. Searches the index named by the page, resolves that index's strategy from DI for its facets configuration, skips the language filter when "Include all languages" is on; registered scoped. |
| `Search/DancingGoatSearchFacets.cs` and `DancingGoatSearchFacetDefinition.cs` | Shared taxonomy selectors/dimensions/query parameters, product categories/tags/manufacturers/processing/tastes and article topics. |
| `Search/DancingGoatSearchController.cs` and page/result models | SearchPage route handler that reads `DancingGoatSearchPageTemplateProperties` with `IPageBuilderTemplatePropertiesRetriever`, TemplateResult, language-aware GetUrl links, facet selection, searched index name and result presentation. |
| `Search/DancingGoatSearchPageTemplateProperties.cs` | Search page template properties: Lucene index selector (`ObjectCodeNameSelectorComponent`, defaults to `[]` so saved values persist; empty falls back to `INDEX_NAME`) and "Include all languages". |
| `Components/PageBuilderComponentRegister.cs` | Upstream file: the `DancingGoat.SearchPage` template registration adds `propertiesType: typeof(DancingGoat.Search.DancingGoatSearchPageTemplateProperties)`. Reapply after replacing the file, or saved index selections are ignored. |
| `Search/DancingGoatSearchStartupExtensions.cs` and rebuild module | Full Lucene registration/strategy setup; startup rebuild only when the index is empty. |
| `Search/DancingGoatSearchStorageInitializationModule.cs` | Maps `~/App_Data/LuceneSearch` to Azure Blob storage or Amazon S3 when `DancingGoatSearch:Storage` is `Azure` or `S3` (accounts from the `CMSAzure*` and `CMSAmazon*` settings; copies `CMSAmazonRestApiEndPoint` to `AWS_ENDPOINT_URL_S3` for emulators); local storage stays the default. Used by the Azure and S3 e2e legs and `Storage:Index` in the AppHost. |
| `PageTemplates/SearchPage/_DancingGoat_SearchPage.cshtml` | Localized faceted search template, editable area, filters/tabs/paging, current-page links, highlights and member-only labels. Model is `TemplateViewModel<DancingGoatSearchPageTemplateProperties>`; the search form has `data-search-index` for browser tests. |
| `Models/`, `Resources/`, `Styles/`, `Scripts/`, `wwwroot/`, `Components/`, `PageTemplates/` | Retain generated search/article taxonomy models, taxonomy constants, English/Spanish strings, search styling/assets, layouts and all site customizations. Update generated models through Xperience and regenerate them; include compiled assets with stylesheet changes. |
| `appsettings.json` | Existing database and connection defaults, committed CMSHashStringSalt and `CMSLuceneSearch:IncludeSecuredItems`; lowers `System.Net.Http.HttpClient.TokenHttpClient` logs to Warning; never rotate salt or re-sign CI data during tooling updates. |
| `appsettings.Development.json` | Existing Management API identity/secret/port; `DancingGoatSearch:RebuildHook` for the browser tests (matches the CI index); `DancingGoatSearch:Storage` `Local` with Azurite (`CMSAzure*`) and S3Mock (`CMSAmazon*`) emulator settings; SMTP localhost:1025; system email localhost:14536; queue/contact intervals; 48-hour local admin session; Proxy module `kentico-xperience-integrations-lucene-admin` on 3074. |
| `appsettings.CI.json` | The same `DancingGoatSearch:RebuildHook`, `Storage` and emulator settings; Mailpit/system email at the same site port; no Proxy setting, so CI exercises embedded admin assets. |
| `LocalEnvironmentConfiguration.cs` | Repository-owned SMTP/options binding and configurable admin session, limited to Development and CI; production retains existing behavior. |
| `Properties/launchSettings.json` | Existing site port 14536 and sample profile. |
| `App_Data/CIRepository/` | Preserve **all existing objects** including Lucene index/path/channel/content-type settings, DancingGoatGlobal and es-only SpanishPages indexes, DancingGoatPages, article/product types, reusable product types, languages en/es, Standard analyzer, SearchPage and localized `/search` / `/es/buscar` pages and their template properties, es-only `/es/buscar-indice-espanol` page (SpanishPages, all languages) for language fallback tests, ArticleTopics and ArticlePageTopics, users and channel domains. Never hand-merge, regenerate or re-sign CI objects; use Xperience CLI/admin changes and review the stored result. |
| `.npmrc` | Repository-only: `ignore-scripts=true` (chromedriver opt-in noted inside) and `min-release-age=3`. |
| `AGENTS.md` | Lucene search, setup and MCP guidance; "Content changes" note that DancingGoat's own classes are generated without `CMSDevelopmentMode` and the library's object types live in `src/Kentico.Xperience.Lucene.Core/InfoModels`. |
| `README.md`, `package.json`, tools and assets | Keep existing sample guidance/frontend behavior. Canonical shared design skill lives at root `.claude/skills/design-conventions`; no nested skill copies. |
| `packages.lock.json` | Regenerate after dependency changes with the package manager. |

Root-owned files, stripped from pristine samples by the update script:

- `Directory.Packages.props`: sample versions live in `examples/Directory.Packages.props`, importing root library minimums.
- `.config/dotnet-tools.json`: root manifest owns dbmanager (sample version) and retains AzureSignTool.
- `.mcp.json`: root retains Docs, Management (pinned to sample version), and Aspire; preserve management port/secret.
- Root `.claude/skills/design-conventions` supplies the DancingGoat guidance for both Copilot and Claude; its paths are relative to `examples/DancingGoat/`.

`examples/Directory.Build.props` imports the root file, then undoes root settings the template code is not written for (nullable, documentation files, analyzers). A build error in unchanged template code usually means a root setting leaks in; undo it there.

Outside the sample, preserve all three package projects, admin client identity
`kentico-xperience-integrations-lucene-admin` / port 3074, and every existing NUnit
test/fixture/reference. Future library Xperience raises require explicit approval.
