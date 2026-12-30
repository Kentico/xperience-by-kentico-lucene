---
name: update-xperience
description: Update Xperience by Kentico to a newer version - regenerate the DancingGoat example from the new project template, keeping this repository's changes, bump its Kentico packages, and optionally raise the libraries' minimum Xperience version (Kentico NuGet and npm packages). Use when upgrading or refreshing Xperience, Kentico packages, or DancingGoat.
---

`scripts/Update-Xperience.ps1` does the mechanical work: it generates pristine DancingGoat projects for the current and target versions and three-way merges them with `examples/DancingGoat`, so template changes come in and this repository's changes stay. It also updates the Kentico versions DancingGoat uses (`examples/Directory.Packages.props`) and `.config/dotnet-tools.json`.

Two versions, kept apart on purpose:

- **DancingGoat version** – `examples/Directory.Packages.props`. Follows the latest Xperience, so the sample checks the libraries against it.
- **Library minimum** – root `Directory.Packages.props` and admin `Client/package.json` `@kentico/*`. The oldest Xperience the libraries in `src/` support. NUnit tests use their own package overrides; keep all existing tests. Raised only with `-Libraries`, a deliberate choice (it drops support for older versions).

The DancingGoat version is never below the library minimum. Each step ends on its completion criterion.

## 1. Check the starting state

Run from the repository root. Done when `git status --short` is empty. If there are local changes, stop and ask the user how to proceed.

The update never upgrades the local DancingGoat database in place: it upgrades a temporary copy made from the committed CI repository (step 3), and step 7 recreates the local database on the target version. With a clean working tree and Continuous Integration on, the repository holds the local objects and content, but not data Continuous Integration does not track, such as settings keys (excluded in `examples/DancingGoat/App_Data/CIRepository/repository.config`). Tell the user that step 7 drops the local database and loses that data, so they can note or export what they need. Done when the user confirms.

The local connection string is DancingGoat's `ConnectionStrings:CMSConnectionString` user secret (`dotnet user-secrets list --project examples/DancingGoat`), else the one in `examples/DancingGoat/appsettings.json`. `<local database>` below is its `Initial Catalog`. Without `-ServerName`, `scripts/Initialize-Database.ps1` uses its server and login.

Check `Sql:UseExistingServer` (`dotnet user-secrets list --project examples/AppHost`, else `examples/AppHost/appsettings.json`). When it is `false`, DancingGoat runs on Aspire's database container, and the connection string above points at another server, or none. Ask the user which existing server and login to use for the temporary database (`setup-local` step 1), pass `-ServerName` and the login to every `scripts/Initialize-Database.ps1` call below, and build step 7's `$env:ConnectionStrings__CMSConnectionString` from them too. Skip step 7's local recreate: the next `aspire run` updates the container database in place (`database-init` runs with `-IfNotReady`); that in-place update can write to `CIRepository`, so tell the user to discard those changes: step 7 already commits the update's repository changes.

## 2. Pick the version

Run `./.claude/skills/update-xperience/scripts/Update-Xperience.ps1 [-Version <x.y.z>] [-Libraries] -Preview`. Without `-Version` the target is the latest stable `Kentico.Xperience.Templates`. Ask the user whether to also raise the library minimum (`-Libraries`); default is no. Done when the user accepts both current → target versions. Read the Xperience changelog for breaking changes between them (<https://docs.kentico.com/changelog>) and tell the user which apply. For a new major version, also tell the user what it says about library compatibility before they choose: 32.0.0, for example, says libraries compiled against an older version can fail at run time even when their source compiles. Keeping the minimum then relies on `tests/e2e` covering the library's code paths. The changelog's system requirements (.NET, Node.js, SQL Server) can also outgrow `global.json` and the `engines` and `node-version` settings: raise them in this change. The database image is the Azure SQL Database container (`:latest`, no version to raise); if the requirements stop listing Azure SQL Database, change it in `.github/workflows`, the `setup-local` skill, `examples/AppHost/AppHost.cs`, and "Database" in `docs/Contributing-Setup.md` together.

## 3. Run the update

First, while DancingGoat is still on the current version, create the temporary database from the committed CI repository. It must exist before the packages change, because the Xperience CLI refuses to start once the package and database versions differ. Its migrations in step 7 produce the repository changes, free of local content edits:

1. `dotnet build examples/DancingGoat`
2. `./scripts/Initialize-Database.ps1 -DatabaseName <local database>-update -Recreate -SaveTo None -NoContinuousIntegration`. A license is not needed.

Done when the script ends with "Database ready".

Run the same command without `-Preview`. Done when it exits 0, or exits 2 and you have resolved every conflicted file it lists: no `<<<<<<<`, `=======`, or `>>>>>>>` lines remain in `examples/DancingGoat`. Resolve conflicts with [references/dancinggoat-overlay.md](references/dancinggoat-overlay.md). The pristine projects and merge repository stay in the work folder the script prints; `git -C <work>/merge diff base theirs` shows exactly what the template changed.

The target template already includes its DancingGoat version migrations. Do not separately port changelog migrations into `examples/DancingGoat`; only intervene for unresolved merge conflicts or repository-specific overlay code that remains incompatible with the target template.

## 4. Compare root files the template also ships

Skip when DancingGoat was not updated.

The script prints two paths from the target template:

- `.mcp.json`: add any MCP server it has that the root `.mcp.json` lacks, keeping the root's port and secret.
- DancingGoat skills: for each skill folder, bring its content into the root `.claude/skills/<name>/`, keeping the root's `description` and the line saying paths are relative to `examples/DancingGoat/`. A skill with no root copy is added the same way.

The script pins `@kentico/management-api-mcp` in the root `.mcp.json` to the target Xperience version; check it did, and never use `latest`. Keep the root's port and secret.

Done when every MCP server in the target file exists in the root file, the Management API MCP package version matches the target Xperience version, and every target skill body matches its root copy apart from those two lines.

## 5. Update lock files

- With `-Libraries`, in each `src/*/Client` folder: `npm install --no-audit --no-fund`
- `dotnet tool restore`
- `dotnet restore --force-evaluate`, then `dotnet restore --locked-mode`

Done when the locked restore exits 0.

Then review the `Transitive security pins` group in `Directory.Packages.props`: for each pin, remove it, run `dotnet restore --force-evaluate` and `dotnet nuget why <root .slnx> <package>`, and keep the removal when the resolved version is at least the pinned one and restore reports no NU190x vulnerability warning; otherwise restore the pin. Done when every remaining pin is still needed.

## 6. Fix breaking changes

Build with `dotnet build --configuration Release --no-restore`. Fix every error in `src/` and `tests/` caused by the new version, guided by the changelog from step 2. Without `-Libraries`, `src/` still builds against the library minimum; an error or test failure in DancingGoat or `tests/e2e` that comes from the library means it does not work on the new Xperience version: stop and ask the user whether to fix the library (keeping the minimum) or raise the minimum. Done when the build has no errors.

## 7. Update the database and the CI repository

`examples/DancingGoat/App_Data/CIRepository` is DancingGoat's committed object data; a new `Data/Template.zip` only seeds new databases. Update the temporary database from step 3 and store the result, so the repository moves to the target version. Point DancingGoat at it with `$env:ConnectionStrings__CMSConnectionString` (the local connection string from step 1 with `Initial Catalog=<local database>-update`; it overrides user secrets), then:

1. `dotnet run --project examples/DancingGoat --configuration Release --no-build --no-launch-profile -- --kxp-update --skip-confirmation`
2. `dotnet run --project examples/DancingGoat --configuration Release --no-build --no-launch-profile -- --kxp-ci-enable --format json`
3. `dotnet run --project examples/DancingGoat --configuration Release --no-build --no-launch-profile -- --kxp-ci-store`

Remove the environment variable, and drop the temporary database: `./scripts/Initialize-Database.ps1 -DatabaseName <local database>-update -Drop`. Review `git status --short examples/DancingGoat/App_Data/CIRepository`: every change comes from the update's data migrations. Files that differ only in line endings are not changes: `git diff --ignore-cr-at-eol` hides them.

Then recreate the local database on the target version, from the new `Data/Template.zip` and the updated repository: `./scripts/Initialize-Database.ps1 -Configuration Release -Recreate -LicenseFile <path>`, without `-ServerName` so it targets the local connection string (the `setup-local` skill; ask the user for the license file unless `XPERIENCE_LICENSE_FILE` is set). Done when the store and both scripts exit 0, and `dotnet run --project examples/DancingGoat --configuration Release --no-build -- --kxp-db-status --format json` on the local database returns `state` `Ready`.

## 8. Validate

1. `dotnet test --configuration Release --no-build`
2. `dotnet format --no-restore --verify-no-changes`
3. In each `src/*/Client`: `npm run typecheck`, `npm run lint`, and `npm run format:check`

Done when all three pass.

## 9. Update docs

With `-Libraries`, set the minimum Xperience version in the `README.md` version matrix to the target version so it matches the root `Directory.Packages.props`. When the current library version is already on nuget.org, keep its row and add one for the next version instead: dropping support for an Xperience version is a breaking change, so raise the major version in `VersionPrefix` (`Directory.Build.props`). Without `-Libraries`, leave the matrix. Done when every Xperience version mentioned in `README.md` and `docs/` is intentional.

## 10. Report

List: current → target DancingGoat version and library minimum, packages and tools changed, conflicts and how each was resolved, breaking changes fixed, validation results, CI repository changes, and the next step for other developers: after pulling, recreate the local database with `./scripts/Initialize-Database.ps1 -Recreate` (the `setup-local` skill).
