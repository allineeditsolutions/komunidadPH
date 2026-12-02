# Build and verification

The [CI workflow](../.github/workflows/ci.yml) is ready for a GitHub repository. It runs on pushes, pull requests, and manual dispatch. Its **Build and verify** job uses a read-only repository token and synthetic test data. The workflow builds and tests the packages locally on the runner.

| Check | What it verifies |
| --- | --- |
| Dependency restore and audits | .NET and npm restore from their lockfiles. NuGet audit covers direct and transitive packages. npm audit blocks high and critical findings. |
| PostgreSQL integration | Testcontainers starts a disposable PostgreSQL instance. Tests apply the real migrations and exercise the API and database. |
| Migration scripts and release packages | EF generates idempotent scripts for both contexts. The Release publish checks confirm that the API includes the onboarding files and the worker package includes its entry point. |
| Browser smoke test | Chromium loads the published API’s onboarding page and exercises the UI with simulated API responses. |

The workflow uses the SDK from `global.json` and Node.js 24. Check the first GitHub Actions run to verify the hosted runner and PostgreSQL container setup.

## Run locally

From the repository root, with the SDK and Node installed:

```powershell
dotnet restore KomunidadPH.sln --locked-mode -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low
npm --prefix src/web/onboarding ci
npm --prefix src/web/onboarding audit --audit-level=high
npm --prefix src/web/onboarding run build
dotnet build KomunidadPH.sln --configuration Release --no-restore
dotnet test tests/Komunidad.IntegrationTests --configuration Release --no-build --no-restore
```

The test command uses Docker by default. On Windows with local PostgreSQL installed, run `./scripts/Test-LocalPostgres.ps1 -Configuration Release` to check the same suite with a disposable local cluster.

To smoke-test the published onboarding build on Windows, publish the API to a temporary directory and set `KOMUNIDAD_TEST_PUBLISH_DIR` to its absolute path. Then run `npm --prefix src/web/onboarding run test:browser` with Edge installed. On Linux, install Playwright's Chromium first. You can also set `KOMUNIDAD_BROWSER_PATH` to the path to a specific Chromium browser.
