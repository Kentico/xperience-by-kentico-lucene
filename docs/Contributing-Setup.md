# Contributing Setup

This documents the steps maintainers and developers follow to work on the library and sample.

## Required Software

The requirements to set up, develop, and build this project are listed below.

### .NET SDK

Use the exact SDK version in `global.json`. The projects target .NET 10.

- See `global.json` for the pinned SDK version.
- The library's Xperience minimum is 31.6.0; DancingGoat uses 32.0.1.

### PowerShell

- [PowerShell](https://learn.microsoft.com/en-us/powershell/scripting/install/installing-powershell) 7 or newer (`pwsh`), for the scripts in `scripts/`.

### Node.js Runtime

- [Node.js](https://nodejs.org/en/download) 26 LTS.
- [NVM for Windows](https://github.com/coreybutler/nvm-windows) to manage multiple installed versions.
- See `engines` in the admin client and e2e `package.json` files for exact requirements.

### Aspire CLI

- [Aspire CLI](https://aspire.dev/get-started/install-cli/): runs the sample site with its dev servers ([Run with Aspire](#run-with-aspire)) and the `aspire` MCP server AI agents use. Without it, run `dotnet run --project examples/DancingGoat`.

### GitHub CLI

- [GitHub CLI](https://cli.github.com/), authenticated with access to the repository; used by repository checks and the `create-pull-request` and `update-template` skills.

#### Minimum package age

The admin client and e2e npm folders set `min-release-age=3`. Dependabot uses a three-day default cooldown and seven days for major updates. Apply the configured age policy to dependency updates, including warning and vulnerability fixes; do not bypass it with exclusions. `npm ci` uses the committed lockfile. An `npm install` or `npm update` that resolves a newer release may need to wait until that release is eligible. npm audit advisories are informational, not a validation gate.

### Database

The [Azure SQL Database container](https://microsoft.github.io/azure-sql-dev-hub/container/get-started.html) (recommended), or another SQL Server version Xperience supports; see [System requirements](https://docs.kentico.com/documentation/developers-and-admins/installation/system-requirements).

The Azure SQL Database container runs the engine Xperience SaaS uses, with SQL Server 2025's T-SQL (compatibility level 170). CI uses it too. It needs Docker (Windows through WSL2, macOS, or Linux; x64 or ARM64) with 4 GB of memory for the Docker VM.

One server serves every Xperience project on the machine: each project's database has its own name. If you already run one (a container or a local install), use it. Otherwise start one on a free port; 1433 is the default, but pick another if a SQL Server already listens there:

```powershell
$port = 1433
docker run -d --name xperience-sql --restart unless-stopped -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=Pass@12345 -p "127.0.0.1:${port}:1433" -p "[::1]:${port}:1433" -v xperience-sql-data:/var/opt/mssql mcr.microsoft.com/mssql/azure-sql-db-server:latest
```

With a port other than 1433, pass `-ServerName "localhost,$port"` to `scripts/Initialize-Database.ps1` (see [Database Setup](#database-setup)). `docker port xperience-sql` shows the port of an existing container.

- It is in public preview, for development only, and publishes only a `:latest` tag.
- The port is published on the loopback addresses only, so other machines on your network cannot sign in with the public `sa` password. If `docker port xperience-sql` shows `0.0.0.0`, remove the container and run the command again; the volume keeps the data.
- Its data is in the `xperience-sql-data` named volume: `docker rm` keeps it, `docker volume rm xperience-sql-data` deletes it.

### Email

The local sample uses Mailpit to capture email. The existing service listens on `localhost:1025` (SMTP) and its inbox is at <http://localhost:8025>.

## Sample Project

### Database Setup

Use the root [setup-local skill](../.claude/skills/setup-local/SKILL.md) for local setup. It uses the existing SQL Server and Mailpit services, preserves the committed macro salt and CI objects, and does not recreate a database during routine setup. Use a separately named database for fresh verification; see the skill before creating or updating one.

`scripts/Initialize-Database.ps1` takes its server, database (`xperience-by-kentico-lucene`) and SQL login from the connection string an earlier run saved to DancingGoat user secrets, otherwise from `examples/DancingGoat/appsettings.json` (`localhost,1433`, `sa`). For a server on another port pass `-ServerName "localhost,<port>"`; for a locally installed SQL Server pass `-ServerName` (e.g. `localhost\SQLEXPRESS`) and `-Username ""` for Windows authentication, or `-Username` and `-Password` for a SQL login. Passing `-ServerName` ignores the saved connection string. `-Recreate` drops and recreates an existing database; `-Drop` only drops it (for example `-DatabaseName <name>-update -Drop`, the temporary database of an Xperience update).

### Continuous Integration repository

`examples/DancingGoat/App_Data/CIRepository` stores the sample's Xperience objects, including the Lucene index, search page, taxonomy, and related content types. Make intended content or configuration changes through Xperience while CI is enabled, then store and review them with:

```powershell
dotnet run --project examples/DancingGoat -- --kxp-ci-store
```

Restore committed objects after pulling changes or when deliberately discarding local administration changes:

```powershell
dotnet run --project examples/DancingGoat -- --kxp-ci-restore
```

After pulling an Xperience update, recreate the database instead: `./scripts/Initialize-Database.ps1 -Recreate`.

Do not hand-edit or re-sign CI objects. Keep the existing index, localized routes, facets, and content behavior intact.

### Run with Aspire

[Aspire](https://aspire.dev) starts DancingGoat and the admin client together. Install the [Aspire CLI](https://aspire.dev/get-started/install-cli/), then run from the repository root:

```powershell
aspire run
```

The site is at <http://localhost:14536>. Development uses Proxy mode for `kentico-xperience-integrations-lucene-admin` on port 3074; CI uses embedded admin assets. Aspire uses the existing local SQL Server and Mailpit services by default. Container-managed services are an explicit alternative: set `Sql:UseExistingServer` to `false` in `examples/AppHost` user secrets to use an Azure SQL Database container started by Aspire (Docker required; the database is created on first run).

Without Aspire, start the admin client with `npm start` from `src/Kentico.Xperience.Lucene.Admin/Client`, then run DancingGoat with `dotnet run --project examples/DancingGoat`.

### HTTPS

DancingGoat runs over HTTP by default. When a sample or library change needs HTTPS (for example, OAuth sign-in):

1. Trust the ASP.NET Core development certificate once: `dotnet dev-certs https --trust`.
2. `examples/DancingGoat/Properties/launchSettings.json`: put an `https://localhost:<port>` URL first in `applicationUrl` (the e2e tests use the first URL).
3. Update other URLs that name the HTTP site, such as `MANAGEMENT_API_URL` in `.mcp.json`.

The admin client dev server must use HTTPS whenever DancingGoat does. Add `"UseSSL": true` to the `kentico-xperience-integrations-lucene-admin` Proxy entry in `CMSAdminClientModuleSettings` in `examples/DancingGoat/appsettings.Development.json`. `aspire run` reads it and starts the dev server over HTTPS (`ADMIN_CLIENT_HTTPS=true`). Without Aspire, set the variable yourself:

```powershell
$env:ADMIN_CLIENT_HTTPS = 'true'; npm start
```

With `ADMIN_CLIENT_HTTPS=true`, `webpack.config.js` exports the development certificate as PEM files to `%APPDATA%\ASP.NET\https` (`~/.aspnet/https`) on first start. Over HTTP it creates no certificate.

### End-to-end tests

Playwright tests live in `tests/e2e` and require a licensed database. See the [e2e README](../tests/e2e/README.md) for browser setup and commands. The README also covers running them with indexes in Azure Blob storage (Azurite) or Amazon S3 (Adobe S3Mock). Run `npm ci` in the affected client/e2e folder to install dependencies. The sample's `.npmrc` skips install scripts; before its first accessibility scan, run `npm rebuild chromedriver --ignore-scripts=false` in `examples/DancingGoat`.

## Custom object types

The library stores its index configuration in custom [object types](https://docs.kentico.com/documentation/developers-and-admins/customization/object-types) and ships their generated `*Info` classes in `src/Kentico.Xperience.Lucene.Core/InfoModels`. Sites that install it must not generate the same classes again: the copies would register the same object types a second time.

The code generator (`--kxp-codegen --type Classes`) skips every class whose **module** code name starts with `CMS` (any case), unless `CMSDevelopmentMode` is `true`. So:

- The classes belong to the module `CMS.Integration.Lucene` (display name `Kentico Integration - Lucene`), which `LuceneModuleInstaller` creates at startup.
- Class code names (`KenticoLucene.<Entity>`, for example `KenticoLucene.LuceneIndexItem`) do not affect this filter. Never start them with `CMS`. The class code name sets the object type (the code name in lowercase) and the table (`KenticoLucene_<Entity>`).
- A `CMS` module is a system module: read-only in the administration, and its classes are hidden outside development mode. Manage the data through the library's own UI or API.
- Keep the released module and class code names: the installer and existing databases depend on them.

### Generate the library's classes

Stop DancingGoat first (`dotnet run` builds it), then from the repository root:

```powershell
./scripts/Update-ObjectTypeClasses.ps1 -Include "KenticoLucene.<Entity>"
```

The script runs DancingGoat's code generator with `CMSDevelopmentMode=true` for that process only (never in `appsettings*.json`), `--namespace "Kentico.Xperience.Lucene.Core"` (the released namespace), `--with-provider-class False` (the library uses `IInfoProvider<TInfo>`), and output in `src/Kentico.Xperience.Lucene.Core/InfoModels/<Entity>`. In development mode the generator omits `partial`; the script restores it. `-OutputPath` writes elsewhere, for example to compare before overwriting.

The output follows each class's code generation settings in the database. `LuceneModuleInstaller` sets them (`SetCodeGenerationSettings`, saved only when changed): namespace, object type, GUID, code name and display name columns. Change generated output there, not in `*.generated.cs`. Classes without a separate display name field use their name field as display name, and only `LuceneIndexItemInfo` has a code name (`LuceneIndexItemIndexName`).

The generator can't emit everything, so each class has a partial `<Entity>Info.cs` next to its generated file. It enables `ContinuousIntegrationSettings`; without it the sample's CI repository stops serializing Lucene objects. Keep such additions there. `LuceneIndexItemInfo.cs` also declares `[InfoCache(..., Priority = InfoCachePriority.NotRemovable)]`, which the generator can't produce. `[InfoCache]` allows one use per class, so "Use hashtable" stays off in the settings.

After changing the installer settings, run DancingGoat once and store CI (`--kxp-ci-store`) so `cms.class/kenticolucene.*.xml` keeps them. Review the diff before committing.

Then run `dotnet format`. DancingGoat's own content types and forms are generated without development mode, into DancingGoat (see `examples/DancingGoat/AGENTS.md`).

## Configuration

The library reads its settings from one root section in the site's `appsettings.json`, bound to an options class. Kentico integrations name it `CMS<ExtensionName>`; this library's released root key is `CMSLuceneSearch` (not `CMSLucene`) and stays as is, since sites that installed it depend on it. Put every library setting under it, and add no other root keys. Document each setting in the docs page for its feature (for example `docs/Indexing-Secured-Items.md`).

## Development Workflow

Central transitive pinning is disabled for packable library projects under `src` and enabled for the running sample and test projects under `examples` and `tests`. When changing a transitive security pin, regenerate the affected lockfiles and inspect packed library nuspecs to keep their dependency contracts intentional.

1. Create a branch with a suitable prefix:
   - `feat/` for new functionality
   - `refactor/` for restructuring
   - `fix/` for bug fixes
2. Run `dotnet format --no-restore --verify-no-changes` from the repository root (or use the `dotnet: format` VS Code task).
3. If you change TypeScript, run `npm run format`, `npm run lint`, and `npm run typecheck` in the affected admin client or e2e folder. CI fails on formatting or type/lint errors.
4. Run the build and test commands in the root `AGENTS.md`.
5. Commit changes with a clear message, preferably following [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/#summary).
6. Create a pull request with the `create-pull-request` skill and `.github/PULL_REQUEST_TEMPLATE.md`. Include screenshots or video for UI changes and note any maintainer actions.

This repository uses LF line endings for text files. EditorConfig and Git enforce them; no Git line-ending override is needed.

## Merging pull requests

Use **Merge when ready** to add a pull request to the merge queue. The required CI jobs are `build_and_test` and `e2e_result` (named `E2E Tests`; it passes when both `e2e` legs, local and Azure Blob index storage, pass); the queue tests each change on top of `main` and earlier queued changes.

## Repository settings

An admin applies these settings. Check them with `./scripts/Test-RepositorySettings.ps1` while signed in with GitHub CLI; the script reports missing settings and does not apply changes.

- `.github/CODEOWNERS` names an owner that GitHub resolves; the owner team has the Admin role, and outside collaborators are added through teams.
- **Settings** > **General** > **Automatically delete head branches**: on.
- Import the `main` branch rulesets from `.github/rulesets`:
  - `protect-main.json` blocks deleting `main` and force-pushing, requires the supported-integration review policies (Code Owner approval, approval of the latest push, resolved review threads), squash merges, and Copilot code review. Every change to `main` goes through a pull request; nobody can push to `main` directly.
  - `merge-queue.json` requires the `Build and Test` and `E2E Tests` checks and squash merge queue; repository admins may bypass either ruleset only through a pull request.
- **Settings** > **Advanced Security**:
  - Enable the dependency graph and confirm manifests are detected.
  - Enable Dependabot alerts, with an auto-triage rule for low-impact development dependency alerts.
  - Enable Dependabot security updates and grouped security updates.

## Releasing

The package version comes from `VersionPrefix` and `VersionSuffix` in `Directory.Build.props`.

1. Set `VersionPrefix` to the new version. For a pre-release, set `VersionSuffix` to `prerelease-1` and raise the number for each further pre-release of the same version.
2. Merge the version change to `main` through a pull request.
3. Run the manual Azure DevOps pipeline at `.azuredevops/pipelines/build-and-release.yml`. It builds, signs, tests, and packs the packages, then publishes them to NuGet.org after approval.
4. Test a pre-release in a real project. When it is ready, remove `VersionSuffix`, merge the change, and run the pipeline for the full release.
5. After a successful full release, create the GitHub release and tag `v<version>` on the released commit, with generated release notes. If a version is already on NuGet.org, raise it instead of rerunning the publish.
