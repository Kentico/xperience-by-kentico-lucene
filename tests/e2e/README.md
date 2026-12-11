# End-to-end tests

Playwright tests cover the DancingGoat Lucene search experience and the Lucene administration pages.

## Requirements

- A licensed DancingGoat database initialized from the committed CI repository. See [Contributing Setup](../../docs/Contributing-Setup.md).
- Node.js 26 and Chromium (`npm run install:browsers`).
- For local admin tests, start the admin client in Proxy mode with `npm start` in `src/Kentico.Xperience.Lucene.Admin/Client`. CI uses the embedded Release client.

Tests have a three-minute timeout so administration readiness and sign-in waits can finish before the remaining steps.

## Run

```powershell
cd tests/e2e
npm ci
npm run install:browsers
npm test
```

`npm run test:live-site` and `npm run test:admin` run one test project. The config starts DancingGoat unless it is already running. Tests wait for the startup index rebuild before checking search results.

Before a commit, run `npm run typecheck`, `npm run lint`, and `npm run format:check`. These checks do not need an Xperience license.

## Screenshots

`npm run screenshots` captures the Lucene index listing and DancingGoat search results into `images/screenshots/`. Captures use a fixed viewport, light theme, and reduced motion. Review any generated images before committing or changing README links; this tool does not generate screenshots during CI.

## CI

The `build_and_test` CI job runs static checks and the Release build/tests for every pull request. The `e2e` job needs the `XPERIENCE_LICENSE_KEY` secret (an Actions secret, and a Dependabot secret for Dependabot PRs; the Kentico organization manages both for its repositories) and uses `scripts/Initialize-Database.ps1 -NoContinuousIntegration` to create the database and restore the sample's CI repository, with Continuous Integration left off, before running browser coverage. When the secret is unavailable, the job reports an explicit skip; this is not a runtime test pass.

## Configuration

| Variable                    | Default                                                                     |
| --------------------------- | --------------------------------------------------------------------------- |
| `DANCING_GOAT_BASE_URL`     | `applicationUrl` from `examples/DancingGoat/Properties/launchSettings.json` |
| `ADMIN_BASE_URL`            | `<base URL>/admin`                                                          |
| `E2E_WEB_SERVER_COMMAND`    | `dotnet run --project examples/DancingGoat`                                 |
| `E2E_WEB_SERVER_TIMEOUT_MS` | `180000`                                                                    |
| `LUCENE_REBUILD_HOOK`       | `DancingGoatSearch:RebuildHook` from DancingGoat `appsettings.Development.json` |
| `E2E_LUCENE_STORAGE`        | `local`; `azure` when DancingGoat stores indexes in Azure Blob storage       |

The rebuild hook must match the Rebuild Hook of the `DancingGoatGlobal` index stored in the CI repository.

## Azure Blob storage

SaaS deployments store indexes in Azure Blob storage, and Kentico's Azure provider behaves differently from
the local file system. CI runs the e2e job twice: `local` and `azure` (Azurite). To run the Azure mode locally,
start Azurite and DancingGoat with `DancingGoatSearch:UseAzureStorage` set to `true`, then run the tests with
`E2E_LUCENE_STORAGE=azure`:

```powershell
docker run -d --rm --name lucene-azurite -p 10000:10000 mcr.microsoft.com/azure-storage/azurite:3.37.0 azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck --loose
$env:DancingGoatSearch__UseAzureStorage = 'true'
$env:E2E_LUCENE_STORAGE = 'azure'
npm test
```

The Azurite account settings (`CMSAzureAccountName`, `CMSAzureSharedKey`, `CMSAzureBlobEndPoint`) are in
DancingGoat's `appsettings.Development.json` and `appsettings.CI.json`, with `UseAzureStorage` off by default.
The key is Azurite's public development key. With Aspire, set `Storage:UseAzurite` to `true` in the AppHost
settings instead of starting Azurite and DancingGoat yourself.
