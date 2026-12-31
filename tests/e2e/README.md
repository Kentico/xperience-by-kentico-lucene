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

`npm run screenshots` captures the dashboard, Lucene admin pages (listing, Overview, Configuration and channel editor, Search with and without a filter, create wizard Identity/Content/Review) and DancingGoat search results as JPEGs directly into `images/`, overwriting the committed files. Wizard captures stop before Create index, so no index is created. Captures use a fixed viewport, light theme, and reduced motion. Review any generated images before committing or changing README links; this tool does not generate screenshots during CI.

## CI

The `build_and_test` CI job runs static checks and the Release build/tests for every pull request. The `e2e` job needs the `XPERIENCE_LICENSE_KEY` secret (an Actions secret, and a Dependabot secret for Dependabot PRs; the Kentico organization manages both for its repositories). It starts the Azure SQL Database and Mailpit containers in the background while it builds in Release (`.github/scripts/Start-Containers.ps1`: each image pull times out and is retried, since a job service pull cannot be), then uses `scripts/Initialize-Database.ps1 -NoContinuousIntegration` to create the database and restore the sample's CI repository, with Continuous Integration left off, before running browser coverage. When the secret is unavailable, the job reports an explicit skip; this is not a runtime test pass.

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

Admin specs cover display-name navigation, immutable code names, grouped Configuration
editors, typed Search filters (wildcards, Boolean values and AND matching), advanced
queries, paged results and stored-record details. Overview coverage includes rebuild
confirmation, health tooltips, independently paged diagnostics and expired-run/retry
states. Wizard coverage checks preview draft preservation and complete Review values.
Content type selection is checked with 50+ available types. Wizard specs stop before
creating an index.

## Shared index storage

Deployments store indexes in shared storage: Azure Blob storage (all SaaS deployments) or Amazon S3. Kentico's
providers for both behave differently from the local file system. CI runs the e2e job three times: `local`,
`azure` (Azurite) and `s3` (Adobe S3Mock). To run a shared storage mode locally, start its emulator and
DancingGoat with `DancingGoatSearch:Storage` set to `Azure` or `S3`, then run the tests with the matching
`E2E_LUCENE_STORAGE`:

```powershell
docker run -d --rm --name lucene-azurite -p 10000:10000 mcr.microsoft.com/azure-storage/azurite:3.37.0 azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck --loose
$env:DancingGoatSearch__Storage = 'Azure'
$env:E2E_LUCENE_STORAGE = 'azure'
npm test
```

```powershell
docker run -d --rm --name lucene-s3mock -p 9090:9090 -e COM_ADOBE_TESTING_S3MOCK_STORE_INITIAL_BUCKETS=lucene adobe/s3mock:5.2.3
$env:DancingGoatSearch__Storage = 'S3'
$env:E2E_LUCENE_STORAGE = 's3'
npm test
```

The emulator settings are in DancingGoat's `appsettings.Development.json` and `appsettings.CI.json`, with
`Storage` set to `Local` by default:

- `CMSAzureAccountName`, `CMSAzureSharedKey`, `CMSAzureBlobEndPoint`: Azurite's public development account.
- `CMSAmazonAccessKeyID`, `CMSAmazonAccessKey`, `CMSAmazonBucketName`, `CMSAmazonRestApiEndPoint`: S3Mock,
  which accepts any key. DancingGoat also copies the endpoint to `AWS_ENDPOINT_URL_S3`: Kentico's provider
  sends only its first request to `CMSAmazonRestApiEndPoint`.

With Aspire, set `Storage:Index` to `Azure` or `S3` in the AppHost settings instead of starting the emulator
and DancingGoat yourself.