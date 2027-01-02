# Development environment

## Locations
Cloud checkout: `/workspace/Window-Door`.
Active Windows development checkout: `C:\Users\Parsapanahpoor\Desktop\Drives\App\Projects\Panjerehyab\Source Code\Window14011014\Window`.
Owner-designated working source: `C:\Users\Parsapanahpoor\Desktop\Drives\App\Projects\Panjerehyab\Source Code\Window14011014\Window`.
The cloud agent cannot directly access that Windows filesystem. Synchronize source through Git; never copy credentials into documentation.

## Cloud
The published snapshot contains SDK 8.0.427 under /workspace/.setup/dotnet. In each shell:
```bash
export DOTNET_ROOT=/workspace/.setup/dotnet
export PATH="$DOTNET_ROOT:$PATH"
cd /workspace/Window-Door
dotnet restore Window.sln --disable-parallel
dotnet build Window.sln --no-restore -m:2
```
Use `bash scripts/check-development.sh` for version, restore and build checks; it preserves failures. The environment install script installs the SDK if absent and restores dependencies. Do not assume running services survive publication.

## SDK selection
`global.json` sets SDK 8.0.427 as the minimum and permits stable newer major SDKs (`latestMajor`). The existing cloud SDK remains supported; the Windows machine currently selects SDK 10.0.401. CI installs the baseline SDK from global.json. The application target remains `net8.0`; running it requires the .NET 8 and ASP.NET Core 8 runtimes. This is compatibility across existing environments, not a guarantee of identical compiler versions.

## Windows
Use PowerShell 7 (`pwsh`) and a compatible SDK, then:
```powershell
Set-Location 'C:\Users\Parsapanahpoor\Desktop\Drives\App\Projects\Panjerehyab\Source Code\Window14011014\Window'
pwsh -NoProfile -File scripts/dev.ps1 Doctor
pwsh -NoProfile -File scripts/dev.ps1 Setup
pwsh -NoProfile -File scripts/dev.ps1 Verify
```
Use an isolated development SQL Server database. The current configuration uses Windows integrated authentication; cloud/Linux requires a suitable development connection override. ASP.NET Core reads `ConnectionStrings__WindowConnection` from the process environment. Enter its value through a secure local configuration mechanism, not source control or chat. The setting is a database credential, not an HTTP proxy secret.

`Setup` restores NuGet packages and the repository-local EF Core 8.0.0 tool. `Verify` confirms that the three recovered Log view models are tracked, checks diff whitespace, and restores/builds Release. It propagates failure and does not claim test coverage. Existing warnings remain visible. `Build -Configuration Debug` is available for interactive development.

The Windows SQL Server instance `localhost\MSSQLSERVER2022` is running. After the initial empty-catalog check, the owner's June 2023 backup was restored and a separate working copy upgraded on 2026-11-04; see [database setup](database.md). `Panjerehyab_Dev` is the configured working database; `Panjerehyab_Dev_20230610` preserves the original restored schema.

### Development secrets and startup
The Web project has a UserSecretsId. On this machine the connection below is already stored locally. Other machines must restore/configure their own isolated development database first:

```powershell
dotnet user-secrets set 'ConnectionStrings:WindowConnection' 'Server=localhost\MSSQLSERVER2022;Database=Panjerehyab_Dev;Trusted_Connection=True;TrustServerCertificate=True' --project Window.Web
dotnet user-secrets set 'kavenegar:apikey' 'YOUR_TEST_API_KEY' --project Window.Web
pwsh -NoProfile -File scripts/dev.ps1 Run
```

User Secrets are stored outside the repository as plaintext; use them only for development, not production secret management. The Run wrapper requires a connection override (User Secrets or environment), sets Development for its process, and listens on `http://127.0.0.1:5075`. It does not apply migrations. Do not use live integration credentials for validation.

VS Code recommendations and tasks live under `.vscode/`. Open Window.sln with C# Dev Kit; use `Panjerehyab: build`, `Panjerehyab: verify`, and `Panjerehyab: run` from Tasks. Debugging can use C# Dev Kit's solution explorer after configuration. `.editorconfig` governs new edits; do not reformat the legacy codebase wholesale.

For migration review, generate SQL without applying it:

```powershell
New-Item -ItemType Directory -Force artifacts | Out-Null
dotnet ef migrations script --idempotent --project Window.Infra.Data --startup-project Window.Web --output artifacts/migrations.sql
```

The frontend assets already exist under wwwroot. Nested vendor package.json files do not imply a required root npm install.

### Continuous integration
`.github/workflows/build.yml` runs Verify on Windows for pushes to master and develop and for pull requests, with read-only repository permission. It builds from a clean checkout, so locally ignored source cannot silently satisfy compilation. It also runs the offline password-recovery checks and does not deploy or migrate a database. Read the workflow run status separately from local verification.

References: [SDK selection](https://learn.microsoft.com/en-us/dotnet/core/tools/global-json), [development User Secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-8.0).

## Startup gate
The original cloud baseline (96a4bca) lacked three view-model types; 2e842cb restored them. Local Release build and GitHub Actions now pass. The migrated Windows database serves the expected storefront HTML; an unauthenticated cart request redirects to login. Authenticated business behavior remains unvalidated. After a successful build and development database configuration:
```bash
cd Window.Web
ASPNETCORE_ENVIRONMENT=Development dotnet run --no-build --no-launch-profile --urls http://127.0.0.1:5075
```
PowerShell: set `$env:ASPNETCORE_ENVIRONMENT='Development'` before the same dotnet command (without the Bash prefix).
Validate a representative database-backed page and expected HTML, not merely an open port. Check both authorized and unauthorized behavior. Use local HTTP requests; do not publish loopback preview links. Do not invoke live SMS/payment operations.

Review migrations before applying them to an isolated database. The 56 migrations after the supplied backup were applied only to the separate working database and checked with DBCC CHECKDB. No additional sample data was invented. Password recovery has a standalone offline regression check.

With the local application running, use `pwsh -NoProfile -File scripts/smoke-local.ps1` to check storefront HTML and the anonymous cart redirect. This is a limited HTTP smoke test, not authenticated or business-flow coverage.

## Publication
Saving an environment draft does not publish it. Review/save and Publish are user-interface operations. Git publication and environment publication are separate actions; report each independently. Keep docs and scripts in Git so they can be shared with the Windows checkout.

### Offline password recovery checks

Run **dotnet run --project tests/PasswordRecoveryChecks -c Release**. The check uses fake persistence and Kavenegar responses, and sends loopback HTTP requests to a temporary host to validate the retry form and anti-forgery protection.

### SMS sign-in integration checks

Run **dotnet run --project tests/SmsLoginChecks -c Release** from the repository root. It creates and removes a uniquely named disposable database on the local SQL Server 2022 instance. The runner also supports **(localdb)\MSSQLLocalDB** as its sole argument. It verifies the migration and uses loopback HTTP with an offline SMS sender. The hosted database, SMS key and payment integrations are not needed.

### Seller dashboard browser checks

From the repository root, build the runner and install the test browser once:

```powershell
dotnet build tests/SellerDashboardChecks -c Release
pwsh -File tests/SellerDashboardChecks/bin/Release/net8.0/playwright.ps1 install chromium --only-shell
dotnet run --no-build --project tests/SellerDashboardChecks -c Release
```

Set `SELLER_CHECK_BROWSER_CHANNEL=msedge` for an existing Edge installation. The runner serves the real seller controller and Razor views on loopback with in-memory service fixtures. It checks Persian and language overrides, anonymous access, seller roles and touch layout. It runs in GitHub Actions and does not use a database or send SMS.

### Brand grouping and admin role regression checks

Run `dotnet run --project tests/BrandRoleChecks -c Release` on Windows with local SQL Server `localhost\MSSQLSERVER2022`. The runner creates a uniquely named disposable database through EF migrations and deletes only that database in finally. It exercises real UserService/BrandService persistence with no SMS or hosted connection.

### Percentage pricing checks
Run `dotnet run --project tests/PercentagePricingChecks -c Release` for offline pricing rules, override state transitions, and migration SQL review. For Razor browser checks set `PERCENTAGE_CHECK_BROWSER=playwright` after installing Chromium with this project's generated playwright.ps1, or set it to an absolute Chrome executable path.
Run `dotnet run --project tests/PercentagePricingChecks -c Release -- '(localdb)\MSSQLLocalDB'` and `dotnet run --project tests/InquiryOwnershipChecks -c Release -- '(localdb)\MSSQLLocalDB'` on Windows for actual pricing persistence, concurrent rate updates and full inquiry/tariff regression. Both runners use unique disposable local catalogs. Do not pass production connection details.
