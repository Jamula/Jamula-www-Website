# Quality, coverage, test-performance, and route-measurement baseline

**Evidence date:** 2026-12-07 UTC
**Measured source baseline:** Reconciled to `main` commit `db39aa518cd99aa126f3b15a144abfdb2aba2dcf` (14-component Cobertura gate re-verified at `e753976bed605d3a59a1d971a57ff6f678e43a37` after PR #217, with docs/devDependency merges `#220`, `#216`, and `#211` altering zero measured first-party sources; 6-run suite timings and 50-sample container lab runs collected at `2ba69032d8350a3f7c5e5eceec0f3d04133d943e`)
**Status:** All 14 first-party executable components and the overall aggregate pass `>=95.00%` line and `>=90.00%` branch Cobertura gates (`99.30%` lines, `96.46%` branches; exit code `0`); containerized `--network=none` WCAG 2.2 AA and CLS checks pass across all 5 built routes; live production field Core Web Vitals and `M02.99` (`#191`) owner sign-off remain explicitly gated.
**Related work:** [#109](https://github.com/Jamula/Jamula-www-Website/issues/109) (`M02.03`), [#185](https://github.com/Jamula/Jamula-www-Website/issues/185) (`M02.03.01`), [#192](https://github.com/Jamula/Jamula-www-Website/issues/192) (`M02.03.02`), [#190](https://github.com/Jamula/Jamula-www-Website/issues/190) (`M02.04`), [#191](https://github.com/Jamula/Jamula-www-Website/issues/191) (`M02.99`), [#94](https://github.com/Jamula/Jamula-www-Website/issues/94), [#95](https://github.com/Jamula/Jamula-www-Website/issues/95), and [#183](https://github.com/Jamula/Jamula-www-Website/issues/183).

This baseline records current, reproducible coverage, behavior-matrix, test-execution, and isolated lab route-measurement evidence for the Jamula repository. Normative security controls, service-level objectives, and web-experience budgets remain governed by [`control-test-matrix.md`](control-test-matrix.md), [`quality-strategy.md`](quality-strategy.md), and [`accessibility-seo-performance.md`](../experience/accessibility-seo-performance.md). Missing or uncollected production data is recorded as **unavailable / provisional**, never zero and never a pass. Passing automated coverage or offline lab checks does not establish WCAG 2.2 AA conformance, live field Core Web Vitals, public MCP hosting readiness ([#108](https://github.com/Jamula/Jamula-www-Website/issues/108), [#120](https://github.com/Jamula/Jamula-www-Website/issues/120)), or owner release authorization ([#191](https://github.com/Jamula/Jamula-www-Website/issues/191)).

### Historical provenance and reconciliation to `main`

Earlier revisions of this document (`2026-11-08` through `2026-11-15`) recorded pre-`M02` intermediate snapshots when the repository still targeted `.NET 10`, CommonJS `.github/scripts/*.cjs` helpers, `90%/90%` thresholds, `.squad/templates/` scaffolding, and experimental multi-process local CMS spikes (`scripts/spikes/sidequest-artifacts/` and `scripts/spikes/sidequest-routing/`), and when `scripts/coverage/gate.mjs` intentionally exited `1` on unmeasured sources. Subsequent `M02`–`M05` deliveries reconciled those gaps on `main`:

- **Toolchain standardization:** All five legacy Python validation scripts were retired ([#110](https://github.com/Jamula/Jamula-www-Website/issues/110)); all 19 `.NET` projects target `.NET 11` (`net11.0`, SDK `11.0.100`) via [`global.json`](../../global.json), [`Directory.Build.props`](../../Directory.Build.props), and [`Jamula.slnx`](../../Jamula.slnx); and all Node.js automation and test suites use native ES modules (`.mjs` / `.ts`, plus browser-loaded `.js`, with zero `.cjs` scripts).
- **Scope retirement and replacement:** `@bradygaster/squad-cli` templates (`.squad/`), bespoke internal `/admin` and `/finance` CMS issues (`#111`–`#114`, `#117`–`#118`), and `PreviewSiteVerifier.cs` were retired in favor of build-time Astro Content Collections (`/tech/`), the local loopback caller-brings-LLM MCP server (`scripts/mcp/`), `.github/scripts/verify-preview.mjs`, and the client-deployable `.NET 11` Aspire single-tenant RAG accelerator (`accelerator/`).
- **Asymmetric threshold enforcement:** Per owner direction in `#109`, `#185`, and `#192`, [`scripts/coverage/inventory.json`](../../scripts/coverage/inventory.json) (`schemaVersion: 2`) enforces **`lineThresholdPercent: 95`** and **`branchThresholdPercent: 90`** independently on all **14** first-party executable components and on the overall weighted aggregate, with zero `unmeasured` entries permitted.
- **Desktop `/404.html` layout-shift fix preserved:** The `2026-11-15` root `scrollbar-gutter: stable` fix eliminating the `0.1937` classic-scrollbar shift during consent initialization remains active and continuously verified in CI by [`www/scripts/verify-wcag-cls.mjs`](../../www/scripts/verify-wcag-cls.mjs) inside a `--network=none` container.

---

## 1. First-party executable component inventory and coverage boundaries

[`scripts/coverage/inventory.json`](../../scripts/coverage/inventory.json) classifies every tracked executable, template, metadata, and workflow source in the repository across **14 first-party executable components** (`48` measured source files), **14 declarative guarded sources**, **1 assembly-metadata guarded source**, and **34 test/collector support exclusions**. `CoverageGate_InventoryClassifiesTrackedExecutableSources` in [`scripts/coverage/gate.test.mjs`](../../scripts/coverage/gate.test.mjs) enumerates `git ls-files --cached` across `*.{cjs,mjs,js,cs,ts,astro,ps1,sh}` and `.github/workflows/*.y(a)ml` and fails closed if any tracked file is unclassified, duplicated, stale, or marked `unmeasured`.

### 1.1 Measured executable components (`14` components, `48` source files)

| # | Component ID | Runtime / role | Bound Cobertura report(s) | Measured first-party sources | Guarded non-Cobertura sources |
|---:|---|---|---|---|---|
| 1 | `website-browser` | Public Astro static site runtime, config, manifest/LLMs endpoints, and local/CI verification harnesses (`Node 26` / ESM / TS) | `website/cobertura-coverage.xml`, `astro-config/cobertura-coverage.xml`, `website-scripts/cobertura-coverage.xml` | `www/public/analytics-consent.js`, `www/astro.config.ts`, `www/src/content.config.ts`, `www/src/lib/publication-manifest.ts`, `www/src/pages/llms.txt.ts`, `www/src/pages/llms-full.txt.ts`, `www/scripts/measure-local-performance.mjs`, `www/scripts/verify-wcag-cls.mjs` (`8` files) | `9` `astro-template` files in `validatedDeclarative` |
| 2 | `github-automation` | CI/CD release selection, dual-site production verification/recovery, SWA preview gate, CSP verification, and uptime alerting (`Node 26` ESM) | `automation/cobertura-coverage.xml` | `.github/scripts/production-deployment.mjs`, `.github/scripts/release.mjs`, `.github/scripts/swa-preview.mjs`, `.github/scripts/uptime-alert.mjs`, `.github/scripts/verify-preview.mjs`, `.github/scripts/verify-swa-csp.mjs` (`6` files) | `5` `github-actions-workflow` YAML files in `validatedDeclarative` |
| 3 | `monitor` | Read-only four-host DNS, HTTPS, canonical, same-host HTTP upgrade, and 404 synthetic monitor (`.NET 11`) | `monitor.cobertura.xml` | `scripts/monitor/Program.cs` (`1` file) | `1` `monitor-friend-assembly` file in `validatedMetadata` (`scripts/monitor/InternalsVisibleTo.cs`) |
| 4 | `monthly-business-review` | Local-only monthly business review collector, cost/evidence evaluator, and web UI (`.NET 11` + browser `.js`) | `mbr-dotnet.cobertura.xml`, `mbr-ui/cobertura-coverage.xml` | `scripts/mbr/Costs.cs`, `scripts/mbr/GitHub.cs`, `scripts/mbr/Metrics.cs`, `scripts/mbr/OperationsEvidence.cs`, `scripts/mbr/Program.cs`, `scripts/mbr/wwwroot/dashboard.js` (`6` files) | None |
| 5 | `validation-tool` | Offline repository governance and preview ZIP archive boundary validator (`.NET 11`) | `validation.cobertura.xml` | `scripts/validation/GovernanceValidator.cs`, `scripts/validation/PreviewArtifactValidator.cs`, `scripts/validation/Program.cs` (`3` files) | None |
| 6 | `coverage-gate` | Fail-closed Cobertura XML parser, source-root resolver, declarative/metadata guard, and threshold evaluator (`Node 26` ESM) | `coverage-gate/cobertura-coverage.xml` | `scripts/coverage/gate.mjs` (`1` file) | None |
| 7 | `accelerator-authorization` | Client-hosted single-tenant Entra context resolver, RBAC policies, and live resource ACL authorizer (`.NET 11`) | `accelerator-authorization.cobertura.xml` | `accelerator/Authorization/CustomerPolicies.cs`, `accelerator/Authorization/CustomerContext.cs`, `accelerator/Authorization/ResourceAcl.cs` (`3` files) | None |
| 8 | `accelerator-telemetry` | Detached, content-free operation span and metric recorder (`.NET 11`) | `accelerator-telemetry.cobertura.xml` | `accelerator/Telemetry/OperationTelemetry.cs` (`1` file) | None |
| 9 | `accelerator-service-defaults` | Content-suppressing OpenTelemetry activity/log processors, HTTPS/loopback OTLP guard, security headers, and health probes (`.NET 11`) | `accelerator-service-defaults.cobertura.xml` | `accelerator/ServiceDefaults/ServiceDefaultsExtensions.cs` (`1` file) | None |
| 10 | `accelerator-connectors` | RFC 9700 S256 PKCE session/callback guard and read-only Microsoft Graph (`Sites.Selected`), Google Drive, and Box connectors (`.NET 11`) | `accelerator-connectors.cobertura.xml` | `accelerator/Connectors/ConnectorPort.cs`, `accelerator/Connectors/OAuthPkceGuard.cs`, `accelerator/Connectors/ProviderConnectors.cs` (`3` files) | None |
| 11 | `accelerator-rag` | `Microsoft.Extensions.AI` cited RAG pipeline, claim-to-excerpt citation verifier, prompt-injection delimiter guard, and deployment quota/kill switch (`.NET 11`) | `accelerator-rag.cobertura.xml` | `accelerator/Rag/CitedRagService.cs`, `accelerator/Rag/GroundedCitationVerifier.cs`, `accelerator/Rag/PromptInjectionGuard.cs`, `accelerator/Rag/QuotaKillSwitch.cs` (`4` files) | None |
| 12 | `accelerator-api` | Single-tenant `Microsoft.Identity.Web` Entra JWT API host and `ModelContextProtocol.AspNetCore` `/mcp` tools (`.NET 11`) | `accelerator-api.cobertura.xml` | `accelerator/Api/AcceleratorApiHost.cs`, `accelerator/Api/AcceleratorMcpTools.cs`, `accelerator/Api/Program.cs`, `accelerator/Api/SingleTenantEntraOptions.cs` (`4` files) | None |
| 13 | `accelerator-apphost` | `.NET 11` Aspire distributed application `AppHost` orchestrator and topology validator (`.NET 11`) | `accelerator-apphost.cobertura.xml` | `accelerator/AppHost/Program.cs` (`1` file) | None |
| 14 | `mcp-server` | Loopback-only read-only public-corpus MCP server, manifest verifier, `GroundedAdvisor` seam, rate/token guardrails, and content-suppressed OTel (`.NET 11`) | `mcp.cobertura.xml` | `scripts/mcp/GroundedAdvisor.cs`, `scripts/mcp/JamulaMcpTools.cs`, `scripts/mcp/McpGuardrails.cs`, `scripts/mcp/McpTelemetry.cs`, `scripts/mcp/Program.cs`, `scripts/mcp/PublicCorpus.cs` (`6` files) | None |

### 1.2 Declarative, metadata, and test-support boundary guards

[`scripts/coverage/gate.mjs`](../../scripts/coverage/gate.mjs) enforces narrow, fail-closed structural guards so files that lack truthful source-line Cobertura attribution never invent fabricated coverage numerators/denominators, while explicitly separating contract validation from Cobertura line/branch measurement:

- **`validatedDeclarative` (`astro-template`, 9 files in `website-browser`):** `www/src/components/{AnalyticsConsent,SiteFooter,SiteHeader}.astro`, `www/src/layouts/BaseLayout.astro`, `www/src/pages/{404,index,privacy}.astro`, and `www/src/pages/tech/{[slug],index}.astro`. On every gate run, `isValidAstroTemplateContent` inspects the raw `.astro` source from the repository checkout and checks only that the file is non-empty and contains no `<script` or `</script` markup except the external module reference `<script is:inline type="module" src="/analytics-consent.js"></script>` (measured directly in `website/cobertura-coverage.xml`) and the non-executable structured-data tag `<script type="application/ld+json" set:html={structuredDataJson} />`. This guard blocks unmeasured inline browser `<script>` blocks, not build-time frontmatter or template expressions: Astro frontmatter and server-rendered expressions (such as `getStaticPaths()` and `render(note)` in `www/src/pages/tech/[slug].astro`, collection selection in `www/src/pages/tech/index.astro`, and conditional/JSON-LD expressions in `BaseLayout.astro` and `SiteFooter.astro`) remain permitted and are not Cobertura-instrumented because Astro source-map remapping falsely counts static HTML/CSS lines as covered (see [`scripts/coverage/README.md`](../../scripts/coverage/README.md)). Reusable manifest and filtering logic is extracted into Cobertura-measured `www/src/lib/publication-manifest.ts`, whereas the `.astro` templates themselves are verified through built-output contract validation against `www/dist` ([`www/scripts/test_built_site.mjs`](../../www/scripts/test_built_site.mjs), [`www/tests/tech-and-llms.test.mjs`](../../www/tests/tech-and-llms.test.mjs), and [`www/scripts/verify-wcag-cls.mjs`](../../www/scripts/verify-wcag-cls.mjs)) rather than Cobertura line/branch coverage.
- **`validatedDeclarative` (`github-actions-workflow`, 5 files in `github-automation`):** `.github/workflows/{azure-static-web-apps-preview,azure-static-web-apps,governance-validation,required-pr-validation,uptime-apex-monitor}.yml`. `isValidWorkflowDeclarativeContent` checks only that each workflow file is non-empty and contains top-level `name:`, `on:`, and `jobs:` markers; it does not inspect `run:` shell blocks or GitHub Actions expressions and therefore does not prove the absence of inline executable logic. Complex release, preview, HTTP/CSP, and alert logic is extracted into Cobertura-measured `.github/scripts/*.mjs` and `.NET 11` modules, while workflow `run:` steps, `if:` conditions, job isolation, secretless PR boundaries, SLSA `attest` gating, and step ordering are verified by static governance and contract tests (`GovernanceValidator.ValidateDeploymentBoundary` in `validation-tool`, `.github/scripts/release.test.mjs`, `.github/scripts/swa-preview.test.mjs`, `.github/scripts/uptime-alert.test.mjs`, and `scripts/coverage/gate.test.mjs`) rather than Cobertura measurement.
- **`validatedMetadata` (`monitor-friend-assembly`, 1 file in `monitor`):** `scripts/monitor/InternalsVisibleTo.cs` contains no executable IL for Cobertura to instrument. `gate.mjs` matches its exact contents against `using System.Runtime.CompilerServices;` plus `[assembly: InternalsVisibleTo("JamulaMonitor.Tests")]` and fails closed on any comment, directive, additional attribute, or executable statement; `AssemblyMetadata_GrantsInternalsOnlyToMonitorTests` verifies that the compiled assembly exposes internals solely to `JamulaMonitor.Tests` while keeping `Monitor` non-public.
- **`excludedSources` (34 test-only and collector-driver files; zero production exclusions):**
  - **`.NET 11` offline test runners (`13` files):** `accelerator/{Telemetry,Authorization,ServiceDefaults,Connectors,Rag,Api,AppHost}.Tests/Program.cs`, `scripts/mbr/tests/{Program,MbrIntegrationTests}.cs`, `scripts/monitor/tests/{Program,SelfTests}.cs`, `scripts/mcp/tests/Program.cs`, `scripts/validation.tests/Program.cs`, and `scripts/validation.cli.tests/Program.cs`.
  - **Node.js unit, contract, and browser-isolation test suites (`19` files):** `.github/scripts/{release,swa-preview,uptime-alert,verify-preview}.test.mjs`, `scripts/coverage/gate.test.mjs`, `scripts/mbr/tests/ui.test.mjs`, `www/scripts/test_built_site.mjs`, `www/tests/{analytics-consent,astro-config,astro-short-circuit-probe,homepage-contact,homepage-title,measure-local-performance,tech-and-llms,verify-wcag-cls}.test.mjs`, `www/tests/browser-egress-isolation.mjs`, and the two opt-in egress-gated real-browser harnesses (`www/tests/404-layout.browser.mjs`, `www/tests/measure-local-performance.browser.mjs`).
  - **Coverage collection orchestration scripts (`2` files):** [`scripts/coverage/collect.mjs`](../../scripts/coverage/collect.mjs) and `www/scripts/collect-astro-config-coverage.mjs` (invoked only to run `c8` and `dotnet-coverage`; all gate evaluation logic resides in measured `scripts/coverage/gate.mjs`).
  - **Audit confirmation:** Zero handwritten authentication, authorization, input-validation, OAuth/PKCE, citation-verification, prompt-injection, quota/kill-switch, exception-handling, telemetry-redaction, MCP tool, or deployment-helper source files are excluded. Build outputs (`bin/`, `obj/`, `www/dist/`, `www/.astro/`, `artifacts/`) and third-party packages (`www/node_modules/`) remain untracked via `.gitignore`, and `gate.mjs` rejects any Cobertura `<class>` path outside the checkout or not bound in `sourceReports`.

---

## 2. Repeatable CI commands and exact-HEAD Cobertura results

At the historical evidence snapshot, [`.github/workflows/required-pr-validation.yml`](../../.github/workflows/required-pr-validation.yml) pinned Node.js `26.13.0`, npm `12.2.1` (verified by SHA-512 registry integrity), `.NET SDK 11.0.100` via [`global.json`](../../global.json), and `dotnet-coverage` `18.12.0`, then ran governance validation, full 14-component Cobertura collection, and fail-closed gate evaluation. Current CI pins Node.js `26.15.1` and npm `12.2.3`; the historical versions above remain evidence provenance:

```sh
npm --prefix www ci
dotnet tool install --tool-path "$RUNNER_TEMP/dotnet-tools" dotnet-coverage --version 18.12.0
export DOTNET_COVERAGE_BIN="$RUNNER_TEMP/dotnet-tools/dotnet-coverage"
dotnet run --project scripts/validation/JamulaValidation.csproj --configuration Release -- validate-governance .
node scripts/coverage/collect.mjs artifacts/coverage && node scripts/coverage/gate.mjs artifacts/coverage artifacts/coverage/summary.json
```

On Windows developer workstations, [`scripts/coverage/collect.mjs`](../../scripts/coverage/collect.mjs) invokes `$env:DOTNET_COVERAGE_BIN` or `dotnet-coverage` on `PATH` directly and never installs it automatically. Before running collection locally, install pinned `dotnet-coverage` `18.12.0` (see [`scripts/coverage/README.md`](../../scripts/coverage/README.md#collecting-reports)) and ensure `$HOME\.dotnet\tools` is on `PATH`—or install to an isolated `--tool-path` and set `$env:DOTNET_COVERAGE_BIN` to that executable:

```powershell
dotnet tool install --global dotnet-coverage --version 18.12.0
```

When running collection on Windows (especially when parallel worktrees build `.NET 11` projects concurrently), also disable reusable `MSBuild` and shared `VBCSCompiler` server nodes so profiler pipes close deterministically after each `dotnet-coverage` session:

```powershell
$env:MSBUILDDISABLENODEREUSE = "1"
$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = "1"
$env:UseSharedCompilation = "false"
$env:ASTRO_TELEMETRY_DISABLED = "1"
npm --prefix www ci
dotnet build Jamula.slnx --configuration Release --nologo --disable-build-servers
dotnet run --project scripts/validation/JamulaValidation.csproj --configuration Release --no-build -- validate-governance .
node scripts/coverage/collect.mjs artifacts/coverage; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
node scripts/coverage/gate.mjs artifacts/coverage artifacts/coverage/summary.json
```

### 2.1 Exact Cobertura counts across all 14 components (`main` `e753976bed605d3a59a1d971a57ff6f678e43a37` / `db39aa518cd99aa126f3b15a144abfdb2aba2dcf`)

Collected with `c8` `11.0.0` (from `www/package-lock.json`) and `dotnet-coverage` `18.12.0` (`[win-arm64 - .NET 11.0.0]`, SDK `11.0.100`) and evaluated by [`scripts/coverage/gate.mjs`](../../scripts/coverage/gate.mjs) (`lineThresholdPercent: 95`, `branchThresholdPercent: 90`; integer cross-multiplication prevents sub-threshold rounding):

| Component | Covered / valid lines | Line % (`>=95.00%`) | Covered / valid branches | Branch % (`>=90.00%`) | Declarative / metadata guards | Gate result |
|---|---:|---:|---:|---:|---|---|
| `website-browser` | `1,957 / 1,964` | `99.64%` | `554 / 572` | `96.85%` | `9` `astro-template` (`validated: true`) | **PASS** |
| `github-automation` | `1,159 / 1,163` | `99.66%` | `416 / 430` | `96.74%` | `5` `github-actions-workflow` (`validated: true`) | **PASS** |
| `monitor` | `206 / 208` | `99.04%` | `92 / 96` | `95.83%` | `1` `monitor-friend-assembly` (`validated: true`) | **PASS** |
| `monthly-business-review` | `675 / 676` | `99.85%` | `545 / 554` | `98.38%` | — | **PASS** |
| `validation-tool` | `321 / 329` | `97.57%` | `246 / 264` | `93.18%` | — | **PASS** |
| `coverage-gate` | `889 / 916` | `97.05%` | `354 / 368` | `96.20%` | — | **PASS** |
| `accelerator-authorization` | `287 / 287` | `100.00%` | `194 / 194` | `100.00%` | — | **PASS** |
| `accelerator-telemetry` | `48 / 48` | `100.00%` | `12 / 12` | `100.00%` | — | **PASS** |
| `accelerator-service-defaults` | `212 / 212` | `100.00%` | `95 / 96` | `98.96%` | — | **PASS** |
| `accelerator-connectors` | `631 / 634` | `99.53%` | `443 / 464` | `95.47%` | — | **PASS** |
| `accelerator-rag` | `633 / 635` | `99.69%` | `271 / 278` | `97.48%` | — | **PASS** |
| `accelerator-api` | `436 / 439` | `99.32%` | `148 / 152` | `97.37%` | — | **PASS** |
| `accelerator-apphost` | `36 / 37` | `97.30%` | `12 / 12` | `100.00%` | — | **PASS** |
| `mcp-server` | `1,153 / 1,156` | `99.74%` | `544 / 578` | `94.12%` | — | **PASS** |
| **Aggregate (measured sources only)** | **`8,643 / 8,704`** | **`99.30%`** | **`3,926 / 4,070`** | **`96.46%`** | **`14` declarative + `1` metadata (`0` errors)** | **PASS** |

Key source-level coverage notes from `summary.json`:

- **Website runtime & verifiers (`website-browser`):** `www/public/analytics-consent.js` (`280/280` lines `100.00%`, `105/109` branches `96.33%`; also independently gated in CI via `node --experimental-test-coverage --test-coverage-lines=95 --test-coverage-branches=90`), `www/astro.config.ts` (`30/30` lines, `5/5` branches), `www/src/content.config.ts` (`16/16` lines, `1/1` branch), `www/src/lib/publication-manifest.ts` (`688/692` lines `99.42%`, `171/175` branches `97.71%`), `www/src/pages/llms.txt.ts` (`18/18` lines, `2/2` branches), `www/src/pages/llms-full.txt.ts` (`18/18` lines, `2/2` branches), `www/scripts/measure-local-performance.mjs` (`498/501` lines `99.40%`, `150/156` branches `96.15%`), and `www/scripts/verify-wcag-cls.mjs` (`409/409` lines `100.00%`, `118/122` branches `96.72%`).
- **Security-critical `100.00% / 100.00%` modules:** `CustomerPolicies.cs`, `CustomerContext.cs`, `ResourceAcl.cs`, `OperationTelemetry.cs`, `OAuthPkceGuard.cs`, `PromptInjectionGuard.cs`, `QuotaKillSwitch.cs`, `AcceleratorMcpTools.cs`, `scripts/mcp/Program.cs`, `.github/scripts/uptime-alert.mjs`, `.github/scripts/verify-swa-csp.mjs`, `scripts/mbr/Costs.cs`, and `scripts/mbr/Metrics.cs`.
- **`#191` (`M02.99`) exact-HEAD progression:** At PR `#198` (`74800ff15d1a02de0b6e4c45147ede688280fdbd`), the repository contained 7 components (`4,212/4,259` lines `98.90%`, `1,929/2,000` branches `96.43%`). Subsequent `M03`–`M05` merges (`#201`–`#203`, `#212`–`#215`) added the 7 client-hosted `.NET 11` Aspire accelerator components and expanded `website-browser`, `github-automation`, `monthly-business-review`, and `mcp-server` to **14 components** (`8,643/8,704` lines `99.30%`, `3,926/4,070` branches `96.46%`), all passing with `errors: []`.

---

## 3. Requirements-to-test traceability matrix

Every required success, failure, privacy, security, isolation, and recovery class in [#109](https://github.com/Jamula/Jamula-www-Website/issues/109) is mapped below to concrete offline executable test suites and assertions (using deterministic fakes, injected `TimeProvider` clocks, ephemeral loopback listeners, and zero paid provider or live-host dependencies in CI). Normative control IDs reference [`control-test-matrix.md`](control-test-matrix.md) and [`quality-strategy.md`](quality-strategy.md).

| Failure / security class (`#109` & control IDs) | Executable test files | Verified behavior and concrete assertions |
|---|---|---|
| **1. Representative success paths** (`SEC-01`, `SEC-02`, `SEC-15`) | `www/scripts/test_built_site.mjs`, `www/tests/tech-and-llms.test.mjs`, `www/tests/homepage-title.test.mjs`, `www/tests/homepage-contact.test.mjs`, `scripts/monitor/tests/SelfTests.cs`, `scripts/mcp/tests/Program.cs`, `accelerator/Api.Tests/Program.cs`, `accelerator/Rag.Tests/Program.cs`, `accelerator/AppHost.Tests/Program.cs` | Built Astro routes (`/`, `/privacy/`, `/tech/`, `/tech/evidence-gated-static-delivery/`, `/404.html`), `Organization` JSON-LD, `/llms.txt` & `/llms-full.txt` manifest parity, and `mailto:spam@jamula.net` fallback pass; `AllApprovedHosts_CheckContentCanonicalUpgradeAnd404` verifies all four `.net`/`.com` hostnames; `McpHost_ServesReadyEndpointSecurityHeadersAndStreamableHttpMcpTools` and `McpClient_ExternalHttpClientVerifiesToolsIsolationRateLimitAndKillSwitches` verify Streamable HTTP `/mcp` discovery and corpus search; `accelerator/Api.Tests` and `Rag.Tests` verify end-to-end single-tenant Entra JWT -> ACL check -> cited RAG answer (`[source:src-1]`) and `/mcp` tool calls; `AppHost.Tests` verifies `--validate-topology` and private-VNet Bicep/`azd` IaC without secrets. |
| **2. Malformed input, parser differentials, and archive/path traversal** (`SEC-01`, `SEC-13`) | `scripts/validation.tests/Program.cs`, `scripts/validation.cli.tests/Program.cs`, `www/scripts/test_built_site.mjs`, `www/tests/verify-wcag-cls.test.mjs`, `www/tests/measure-local-performance.test.mjs`, `scripts/coverage/gate.test.mjs`, `scripts/mcp/tests/Program.cs`, `accelerator/Rag.Tests/Program.cs` | `PreviewArtifactValidator` tests (`Artifact_UnsafePaths_AreRejectedBeforeWrites`, `Artifact_TraversalDirectoryEntry_IsRejectedBeforeWrites`, `Artifact_SymlinkEntry_IsRejected`, `Artifact_EncryptedEntry_IsRejectedBeforeWrites`, `Artifact_DeclaredSizeMismatch_IsRejectedBeforeWrites`, `Artifact_UnicodeCaseFoldCollisions_AreRejected`, `Artifact_AggregatePathSegmentLimit_IsEnforcedBeforeTreeAllocation`) block ZIP-slip, symlinks, bombs, and checksum mismatches before disk writes; `startDistServer` returns `403` on `%2e%2e%2f` traversal; `CoverageGate_RejectsMalformedCoberturaAndBranchCounts` rejects malformed XML/counts; `McpHost_SupportsCurrentStatelessProtocolAndRejectsInvalidMetadata` and `McpHost_RejectsUntrustedHostOriginAndFetchSiteBeforeDispatch` reject invalid JSON-RPC, oversized bodies, and untrusted `Host`/`Origin`/`Sec-Fetch-Site` (`403`); `PromptInjectionGuard` neutralizes bidi/zero-width/control characters, XML attribute breakouts, and prompt-injection directives before model invocation. |
| **3. Identity/auth denial, RBAC intersection, and live revocation** (`SEC-04`, `SEC-05`, `SEC-06`, `REL-04`) | `accelerator/Authorization.Tests/Program.cs`, `accelerator/Api.Tests/Program.cs`, `accelerator/Rag.Tests/Program.cs` | `Authorization.Tests` rejects unauthenticated, wrong-scheme, missing-expiry, expired, not-yet-valid, missing/invalid/duplicate `tid` or `oid`, and mid-lookup mutated principals without consulting membership storage; enforces effective roles as the immutable intersection of server-resolved `CustomerMembership` and token claims; verifies mid-flight context/membership expiration during async ACL lookups (`ContextExpired`, `MembershipRevoked`); `Api.Tests` verifies `401` on missing/expired/wrong-audience JWTs, `403` on missing server membership or insufficient role (`Viewer` denied `/api/admin/kill-switch` and `get_deployment_quota_status`; `Admin`-only denied `rag_query_authorized`), and immediate `403`/refusal upon live `acls.Revoke(...)` or `memberships.Revoke(...)`; `Rag.Tests` verifies mid-flight ACL revocation during both embedding and chat inference fails closed. |
| **4. Cross-tenant, cross-user, and section leakage** (`SEC-07`, `SEC-09`, `SEC-10`, `SEC-14`) | `accelerator/Authorization.Tests/Program.cs`, `accelerator/Connectors.Tests/Program.cs`, `accelerator/Api.Tests/Program.cs`, `accelerator/Rag.Tests/Program.cs` | `SingleTenantEntraOptions.Validate()` rejects `/common` and `/organizations` multi-tenant authorities; `Api.Tests` rejects cross-tenant Entra JWTs (`wrongDirectoryTenantId` -> `401`) and enforces tenant-scoped `ResourceAclEntry` (`PrincipalNotAllowed` when user/role is unlisted); `Connectors.Tests` enforces RFC 9700 S256 PKCE, rejects `plain` challenges, wildcard/unlisted redirects, legacy `Files.Read.Selected`, and write scopes (`Files.ReadWrite.All`, `drive`, `root_readwrite`), binds OAuth callbacks and `ConnectorConnection` to `(TenantId, UserId, ProviderId)`, and denies mismatched `ETag`/versions; `GroundedCitationVerifier` rejects uncited sentences, fabricated `[source:...]` keys, leaked delimiter nonces, and unsupported numeric claims (`365` vs `90` days -> `UngroundedResponse`). |
| **5. Missing or fail-closed policy, configuration, or AI service** (`SEC-06`, `SEC-24`) | `accelerator/Authorization.Tests/Program.cs`, `accelerator/Api.Tests/Program.cs`, `accelerator/ServiceDefaults.Tests/Program.cs`, `scripts/coverage/gate.test.mjs` | `CustomerPolicies` default and fallback ASP.NET Core authorization policies deny unnamed/unmapped routes (`/api/default-denied` -> `403` even for valid `Admin` JWT); direct `AcceleratorMcpTools` invocation outside an authenticated `HttpContext` returns `{"authorized":false}`; missing ACL entries (`AclMissing`) and membership store failures fail closed; `FailClosedChatClient` and `FailClosedEmbeddingGenerator` emit empty outputs with zero network calls when no AI backend is configured; `ServiceDefaults.Tests` fails closed at startup on plain-HTTP non-loopback or malformed OTLP endpoints (`OTEL_EXPORTER_OTLP_*`); `gate.mjs` fails closed on missing reports or unclassified files. |
| **6. Stale, replayed, or duplicate actions, tokens, and state** (`SEC-05`, `SEC-09`, `SEC-12`, `REL-02`, `REL-08`) | `accelerator/Connectors.Tests/Program.cs`, `accelerator/Authorization.Tests/Program.cs`, `accelerator/Rag.Tests/Program.cs`, `www/tests/analytics-consent.test.mjs`, `.github/scripts/uptime-alert.test.mjs`, `.github/scripts/swa-preview.test.mjs` | `InMemoryPkceSessionStore.TryConsume` atomically consumes OAuth `state` once and rejects replay, expired sessions, or cross-user consumption; `LiveResourceAuthorizer` denies ACLs older than `MaxAclStaleness` (`15 min`), future-dated `LastValidatedAt`, and expired ACLs (`AclStale`); `InMemoryDeploymentQuotaStore.Reconcile` makes duplicate quota-reservation reconciliation idempotent across replicas; `analytics-consent.test.mjs` rejects expired, future-dated, wrong-host, wrong-version, and wrong-purpose consent receipts and prevents duplicate event emission on repeated `init`/`accept`; `uptime-alert.test.mjs` deduplicates open scheduled alerts while ignoring lookalike issues/PRs; `swa-preview.test.mjs` withholds deployment on stale/changed PR heads during last-minute recheck. |
| **7. Unpublished media, draft, and withdrawn corpus isolation** (`SEC-15`) | `www/tests/astro-config.test.mjs`, `www/tests/tech-and-llms.test.mjs`, `scripts/mcp/tests/Program.cs` | `astro-config.test.mjs` (`publication manifest excludes drafts and withdrawn entries...` and `publication manifest fails closed on altered files, missing files, unapproved entries, symlinks, and malformed input`) verifies that `www/src/content/publication-manifest.json` excludes `draft` and `withdrawn` entries from Astro pages, `/sitemap-0.xml`, `/llms.txt`, and `/llms-full.txt`, and fails closed on SHA-256 digest drift; `PublicCorpus_EnforcesManifestApprovalDigestsDraftExclusionAndFailClosedValidation` and `McpClient_ExternalHttpClientVerifiesToolsIsolationRateLimitAndKillSwitches` verify `JamulaMcp` returns `0` matches and denies retrieval for draft, withdrawn, unapproved, or unlisted Markdown files. |
| **8. Provider, network, and MCP tool failures** (`SEC-11`, `SEC-24`, `REL-01`) | `scripts/mcp/tests/Program.cs`, `accelerator/Connectors.Tests/Program.cs`, `accelerator/Rag.Tests/Program.cs`, `scripts/monitor/tests/SelfTests.cs`, `.github/scripts/verify-preview.test.mjs`, `scripts/mbr/tests/Program.cs`, `scripts/mbr/tests/ui.test.mjs` | `McpGuardrails_EnforcesRateLimitsTokenQuotasKillSwitchesAndProviderFailures` verifies `GroundedAdvisor` handles model timeouts and provider exceptions with explicit ungrounded refusal and `jamula.mcp.provider.errors` counters without paid fallback; `Connectors.Tests` verifies HTTP `404`/`500`/malformed upstream responses return empty/`null` safely; `Rag.Tests` verifies empty/zero-similarity embeddings fail closed while still charging conservative token usage, and upstream model exceptions propagate without masking; `SelfTests.cs` verifies DNS failures, empty/IPv6/multi-IP drift, TLS failures, HTTP timeouts, and `503` responses; `verify-preview.test.mjs` verifies bounded exponential backoff on transient statuses while never retrying redirects, TLS errors, `401`/`403`, or deterministic content/CSP failures; `mbr` `.NET` and UI tests keep unavailable/failed billing or MCP sources `unknown`/`invalid` rather than `0`. |
| **9. Quota exhaustion, rate limits, and operator kill switches** (`SEC-03`, `REL-05`, `REL-10`) | `accelerator/Rag.Tests/Program.cs`, `accelerator/Api.Tests/Program.cs`, `scripts/mcp/tests/Program.cs` | `DeploymentQuotaGuard` (`Rag.Tests`) enforces per-deployment request, token, and USD cost ceilings (`RequestBudgetExceeded`, `TokenBudgetExceeded`, `CostBudgetExceeded`), atomic pre-inference allowance reservation across replicas, candidate download caps (`MaxCandidateSources`), prompt input/output token caps, automatic `budget_exhausted` kill-switch tripping, and operator `SetKillSwitch(true)` before model calls; `Api.Tests` verifies `/api/admin/kill-switch` transitions `/api/rag/query` to `503 Service Unavailable`; `scripts/mcp/tests/Program.cs` verifies `JAMULA_MCP_MAX_REQUESTS_PER_MINUTE` (`429 Too Many Requests` + `Retry-After` + `-32029`), `JAMULA_MCP_MAX_TOKENS_PER_WINDOW` pre-dispatch reservation, global `JAMULA_MCP_KILL_SWITCH` (`503` on `/mcp` and `/health/ready`), `JAMULA_MCP_MODEL_KILL_SWITCH`, and per-tool `JAMULA_MCP_DISABLED_TOOLS`. |
| **10. Content-suppressed telemetry, consent gating, and listener failure resilience** (`SEC-17`, `REL-09`) | `accelerator/Telemetry.Tests/Program.cs`, `accelerator/ServiceDefaults.Tests/Program.cs`, `accelerator/Rag.Tests/Program.cs`, `accelerator/Api.Tests/Program.cs`, `scripts/mcp/tests/Program.cs`, `www/tests/analytics-consent.test.mjs` | `Telemetry.Tests` verifies detached `OperationTelemetry` spans strip parent trace/baggage, emit only closed `outcome` tags, preserve `Activity.Current`, and clean up instruments on listener/publication exceptions; `ServiceDefaults.Tests` injects 7 secret canaries (`prompt`, `QueryString`, HTTP query, raw body, handled/unhandled exceptions, logger scopes) through ASP.NET Core and verifies `ContentSuppressingActivityProcessor` and `ContentSuppressingLogProcessor` strip every canary, `Body`, `FormattedMessage`, `Exception`, and non-allowlisted attribute; `Rag.Tests` verifies throwing `ActivityListener` callbacks never mask valid RAG answers; `McpTelemetry_EmitsContentSuppressedSpansAndCountersWithoutQueryLeakage` verifies zero query/corpus leakage in `Jamula.Mcp` spans/metrics; `analytics-consent.test.mjs` verifies default-off GA4, Global Privacy Control (`navigator.globalPrivacyControl`) override, immediate cookie/queue teardown on withdrawal, storage-failure safety, and fixed safe page paths without query/referrer leakage. |
| **11. Partial dual-site deployment, preview isolation, SLSA provenance, and recovery** (`SEC-20`, `SEC-21`, `SEC-22`) | `.github/scripts/release.test.mjs`, `.github/scripts/swa-preview.test.mjs`, `scripts/validation.tests/Program.cs` | `GovernanceValidator` (`validation.tests`) enforces secretless PR `prepare`/`build` jobs, `main`-only `workflow_dispatch` + secretless `attest` (`actions/attest-build-provenance`), environment-scoped `SWA_NET_DEPLOYMENT_TOKEN` / `SWA_COM_DEPLOYMENT_TOKEN`, `publish` requiring both `deploy` (`net`) and `deploy-com` (`com`), and trusted `workflow_run` preview execution without `npm install`/`npm ci`; `swa-preview.test.mjs` verifies SHA-bound artifact selection, numeric non-production environment routing, live CSP/security header verification across redirects, and closed/non-site PR cleanup; `release.test.mjs` (`dual-site recovery rehearsal covers partial failures, first-release recovery, interrupted publish, orphan tags, and rollback`) verifies `planDualSiteRecovery`, `no-tag-on-partial-success`, `orphan-tag-conflict` blocking, `published-with-post-check-failure` protection, and source-recovery classification per [`dual-site-release-recovery.md`](../operations/dual-site-release-recovery.md). |

---

## 4. Test count, sequential vs. parallel duration, flake rate, and provisional CI budgets

All **17** offline test suites (**5** Node.js TAP suites and **12** `.NET 11` test projects from [`Jamula.slnx`](../../Jamula.slnx)) were executed across **3 consecutive sequential runs** followed by **3 consecutive process-parallel runs** (`6` complete repository passes = `102` suite executions) against `main` commit `2ba69032d8350a3f7c5e5eceec0f3d04133d943e` using prebuilt `Release` binaries (`dotnet run --no-build --configuration Release`) and prebuilt `www/dist` (`PUBLIC_RELEASE_VERSION=0.1.0`) on a 12-core `win-arm64` workstation (Windows 11 Enterprise Insider Preview, Microsoft Surface Laptop 7th Edition, Snapdragon X `X1E80100 @ 3.40 GHz`, `32 GiB` RAM, Node.js `v26.12.1`, `.NET SDK 11.0.100`).

### 4.1 Per-suite test counts and median execution durations

| Suite ID | Runner command | Runner-reported tests / checks | Sequential median (ms) | Parallel median (ms) | 6-run failures / flakes |
|---|---|---:|---:|---:|---:|
| `www-unit` | `node --test www/tests/*.test.mjs` (`8` files) | `116` TAP tests | `2,345.0` | `5,456.1` | `0 / 0` |
| `www-built-site` | `node --test www/scripts/test_built_site.mjs` | `55` TAP tests | `4,364.4` | `6,573.0` | `0 / 0` |
| `github-automation` | `node --test .github/scripts/*.test.mjs` (`4` files) | `103` TAP tests | `6,751.3` | `9,925.8` | `0 / 0` |
| `coverage-gate` | `node --test scripts/coverage/gate.test.mjs` | `34` TAP tests | `776.8` | `2,231.5` | `0 / 0` |
| `mbr-ui` | `node --test scripts/mbr/tests/ui.test.mjs` | `29` TAP tests | `349.4` | `777.9` | `0 / 0` |
| `monitor-tests` | `dotnet run --no-build --configuration Release --project scripts/monitor/tests/JamulaMonitor.Tests.csproj` | `62` self-tests | `1,290.2` | `2,800.2` | `0 / 0` |
| `mbr-dotnet-tests` | `dotnet run --no-build --configuration Release --project scripts/mbr/tests/JamulaMbr.Tests.csproj` | `219` fixture checks | `6,719.0` | `9,889.3` | `0 / 0` |
| `validation-tests` | `dotnet run --no-build --configuration Release --project scripts/validation.tests/JamulaValidation.Tests.csproj` | `52` offline checks | `9,575.3` | `12,875.0` | `0 / 0` |
| `validation-cli-tests` | `dotnet run --no-build --configuration Release --project scripts/validation.cli.tests/JamulaValidation.Cli.Tests.csproj` | `7` CLI checks | `1,546.1` | `3,967.0` | `0 / 0` |
| `mcp-tests` | `dotnet run --no-build --configuration Release --project scripts/mcp/tests/JamulaMcp.Tests.csproj` | `8` MCP suites | `3,539.7` | `5,439.1` | `0 / 0` |
| `accelerator-authorization-tests` | `dotnet run --no-build --configuration Release --project accelerator/Authorization.Tests/JamulaAccelerator.Authorization.Tests.csproj` | `1` assertion suite | `1,188.9` | `2,992.3` | `0 / 0` |
| `accelerator-telemetry-tests` | `dotnet run --no-build --configuration Release --project accelerator/Telemetry.Tests/JamulaAccelerator.Telemetry.Tests.csproj` | `1` assertion suite | `999.6` | `2,700.6` | `0 / 0` |
| `accelerator-service-defaults-tests` | `dotnet run --no-build --configuration Release --project accelerator/ServiceDefaults.Tests/JamulaAccelerator.ServiceDefaults.Tests.csproj` | `1` assertion suite | `6,466.7` | `7,514.8` | `0 / 0` |
| `accelerator-connectors-tests` | `dotnet run --no-build --configuration Release --project accelerator/Connectors.Tests/JamulaAccelerator.Connectors.Tests.csproj` | `1` assertion suite | `1,031.3` | `3,100.9` | `0 / 0` |
| `accelerator-rag-tests` | `dotnet run --no-build --configuration Release --project accelerator/Rag.Tests/JamulaAccelerator.Rag.Tests.csproj` | `1` assertion suite | `1,056.7` | `3,263.7` | `0 / 0` |
| `accelerator-api-tests` | `dotnet run --no-build --configuration Release --project accelerator/Api.Tests/JamulaAccelerator.Api.Tests.csproj` | `1` assertion suite | `2,364.6` | `4,118.8` | `0 / 0` |
| `accelerator-apphost-tests` | `dotnet run --no-build --configuration Release --project accelerator/AppHost.Tests/JamulaAccelerator.AppHost.Tests.csproj` | `1` assertion suite | `1,114.7` | `3,647.5` | `0 / 0` |
| **Total (`17` suites)** | **`5` Node.js TAP suites (`337`) + `12` `.NET 11` projects (`355`)** | **`692` reported checks** | **`52,567.0` (wall)** | **`12,925.0` (wall)** | **`0 / 0` (`0.00%`)** |

*Counting note:* **`692`** is the single-pass 17-suite local benchmark tally above (`3` passes = `2,076` checks per mode in §4.2), where the `7` `JamulaAccelerator.*.Tests` projects execute top-level deterministic `Check(...)` / `ExpectThrows(...)` programs that exit `0` with one summary line each (`1` suite unit each rather than inflated assertion counts). In CI ([`.github/workflows/required-pr-validation.yml`](../../.github/workflows/required-pr-validation.yml)), **`171`** is only the additional versionless-preview website pass (`55` in `test_built_site.mjs` + `116` in `www/tests/*.test.mjs` with `PUBLIC_RELEASE_VERSION=""` and `EXPECT_NO_RELEASE="1"`), not total CI executions: the workflow runs a standalone `scripts/coverage/gate.test.mjs` pre-check (`34`), conditional release (`171`) and versionless (`171`) website passes plus containerized `verify-wcag-cls.mjs` (`10` route/viewport checks) when `www/` changes, conditional `JamulaMonitor --self-test` (`62`) when `scripts/monitor/`, `global.json`, or `Directory.Build.props` changes, `validate-governance .`, and `scripts/coverage/collect.mjs` (`685` coverage-instrumented runner checks: `116` in `www/tests/*.test.mjs`, `7` in `collect-astro-config-coverage.mjs`, `41` in `measure-local-performance.test.mjs` + `verify-wcag-cls.test.mjs`, `103` in `.github/scripts/*.test.mjs`, `29` in `scripts/mbr/tests/ui.test.mjs`, `34` in `scripts/coverage/gate.test.mjs`, and `355` across the `12` `.NET 11` test projects) — totaling `719` runner-reported test checks on base runs, `1,061` when `www/` changes, and `1,123` when both `www/` and monitor inputs change.

### 4.2 Multi-run wall-clock comparison, parallel speedup, and flake rate

| Execution mode | Run 1 | Run 2 | Run 3 | Median | Mean | Min–Max range | Observed flake rate |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Sequential (`17` suites serially)** | `52,567.0 ms` (`52.57 s`) | `49,907.4 ms` (`49.91 s`) | `54,621.3 ms` (`54.62 s`) | **`52,567.0 ms` (`52.57 s`)** | `52,365.2 ms` (`52.37 s`) | `[49,907.4, 54,621.3] ms` | `0 / 2,076` (`0.00%`) |
| **Parallel (`17` isolated processes)** | `12,235.3 ms` (`12.24 s`) | `13,172.9 ms` (`13.17 s`) | `12,925.0 ms` (`12.93 s`) | **`12,925.0 ms` (`12.93 s`)** | `12,777.7 ms` (`12.78 s`) | `[12,235.3, 13,172.9] ms` | `0 / 2,076` (`0.00%`) |
| **Parallel speedup factor** | `4.30x` | `3.79x` | `4.23x` | **`4.07x` (median)** | **`4.10x` (mean)** | — | **`0` flakes across `102` suite runs** |

All 17 suites use isolated temporary directories, ephemeral `127.0.0.1:0` loopback ports, and injected `TimeProvider` / fake clocks, so process-level parallel execution achieved a **`4.07x` median speedup** bounded by the longest single suite (`validation-tests`, which spawns `git check-ignore` subprocesses across governance fixtures at `12.17–13.13 s`).

### 4.3 Baseline-backed local suite budgets and unestablished full-job CI budget

Per `#109`, numeric duration and regression gates are established **only** where comparable baseline timings have been recorded:

- **Prebuilt parallel suite budget (local / multi-core benchmark, baseline-backed from §4.2):** provisional target **`<= 30 s`**, investigation threshold **`<= 45 s`** (`~2.3x–3.5x` the observed `12.93 s` 12-core `win-arm64` median).
- **Prebuilt sequential suite budget (local / `--no-build` benchmark, baseline-backed from §4.2):** provisional target **`<= 90 s`**, investigation threshold **`<= 120 s`** (`~1.7x–2.3x` the observed `52.57 s` local median).
- **Full `Required PR Validation` CI job budget (`ubuntu-latest`): UNESTABLISHED.** The §4.1–§4.2 timings measure warm, prebuilt (`--no-build` / prebuilt `www/dist`) suites on a 12-core `win-arm64` workstation and do **not** measure the end-to-end GitHub-hosted `ubuntu-latest` job (verified `npm` install, `npm --prefix www ci`, dual release + versionless Astro builds, `--network=none` Docker Playwright WCAG/CLS verification, `.NET 11` SDK + `dotnet-coverage` setup, cold Release compilation, conditional `JamulaMonitor --self-test`, and sequential 14-component Cobertura collection + `gate.mjs`). No numeric full-job `ubuntu-latest` duration budget is claimed until repeated full-path (`website=true` and `monitor=true`) `ubuntu-latest` CI runs on `main` are recorded and summarized.
- **Per-suite regression trigger & zero-flake rule:** Investigate any PR that increases an individual prebuilt suite's median runtime by **`> 25%` and `> 2.0 s`** on the same benchmark host without proportionate new test scope. Security, authorization, tenant-isolation, artifact-validation, and coverage-gate suites maintain a **0% flake budget** (flaky checks are treated as defects, never retried-to-green).
- **Environment caveats:** Local measurements ran on warm OS/NuGet caches with `--no-build` on 12-core `win-arm64` hardware; `collect.mjs` runs `c8` and `dotnet-coverage` sequentially with CLR profiler instrumentation overhead; and concurrent Windows worktrees must pass `--disable-build-servers` / `UseSharedCompilation=false` / `MSBUILDDISABLENODEREUSE=1` to avoid cross-worktree `VBCSCompiler` and `MSBuild` node contention.

---

## 5. Offline containerized route performance, WCAG 2.2 AA, and field measurement status

Normative experience and performance gates remain defined solely in [`accessibility-seo-performance.md`](../experience/accessibility-seo-performance.md) §3–§6:

- **Field Core Web Vitals targets (p75 per critical route class, segmented mobile and desktop):** **`LCP <= 2.5 s`**, **`INP <= 200 ms`**, and **`CLS <= 0.1`**.
- **Cold-cache encoded initial transfer budgets (public content routes):** total **`<= 900 KiB`** (`1 KiB = 1,024 bytes`), HTML **`<= 75 KiB`**, CSS **`<= 100 KiB`**, JavaScript **`<= 225 KiB`** (third-party subset **`<= 75 KiB`**), initial fonts **`<= 120 KiB`**, initial imagery **`<= 450 KiB`**.

### 5.1 Browser egress isolation boundary (`#109` & `#190`)

Per `#109` and [`www/tests/browser-egress-isolation.mjs`](../../www/tests/browser-egress-isolation.mjs), browser CLI flags (`--proxy-server`, `--host-resolver-rules`, `about:blank`, CDP `Fetch` interception) and environment-variable acknowledgements (`JAMULA_BROWSER_EGRESS_ISOLATION_ACK=1`) do **not** create or verify OS-level network isolation. Unisolated host-browser launches (`www/scripts/measure-local-performance.mjs`, `www/tests/*.browser.mjs`) are therefore never run in routine validation without an independently enforced kernel/OS egress boundary.

Instead, routine CI and local browser verification execute headless Chromium inside a rootless-capability Linux container with **`docker run --rm --network=none --cap-drop=ALL --security-opt=no-new-privileges`** using the SHA-256-pinned `mcr.microsoft.com/playwright:v1.66.0-noble@sha256:34fd38488e4367bb217f88795119f8f07eb2822ee8684d7f24d3430945319bbe` image. At startup, `verifyKernelNetworkNone()` in [`www/scripts/verify-wcag-cls.mjs`](../../www/scripts/verify-wcag-cls.mjs) inspects `os.networkInterfaces()` to confirm only internal loopback (`lo`) exists and probes `192.0.2.1:443` to confirm immediate kernel `ENETUNREACH` rejection before starting the loopback `127.0.0.1` static server or launching Chromium.

### 5.2 Containerized WCAG 2.2 AA, landmark stability, and CLS audit (`5` routes)

Executed against fresh `www/dist` (`PUBLIC_RELEASE_VERSION=0.1.0`, `31` files checked by `astro check` with `0` errors/warnings/hints, `55/55` `test_built_site.mjs` contract tests passing in both release and versionless modes):

```sh
npm --prefix www run build
node www/scripts/test_built_site.mjs
docker run --rm --network=none --cap-drop=ALL --security-opt=no-new-privileges \
  -v "$PWD:/work:ro" -w /work/www \
  mcr.microsoft.com/playwright:v1.66.0-noble@sha256:34fd38488e4367bb217f88795119f8f07eb2822ee8684d7f24d3430945319bbe \
  node scripts/verify-wcag-cls.mjs --dist /work/www/dist --require-network-none
```

Observed result (`2026-12-07 UTC`, Chromium `159.0.8154.6`, Playwright `1.65.1`, `@axe-core/playwright` `4.14.0`, `linux/arm64` `--network=none` container):

- **Kernel isolation:** `networkNoneVerified: true`, `externalRequests: 0`.
- **Routes verified (`5` routes × `2` viewports = `10` fresh browser contexts):** `/`, `/privacy/`, `/tech/`, `/tech/evidence-gated-static-delivery/`, and `/404.html` (served with HTTP `404` status by `startDistServer`) across `desktop` (`1365×768`, DPR `1`) and `mobile` (`390×844`, DPR `2`, touch/mobile emulation).
- **WCAG 2.2 AA automated scans (`40` audits):** `0` violations across `wcag2a`, `wcag2aa`, `wcag21a`, `wcag21aa`, and `wcag22aa` in both `light` and `dark` color schemes, audited both while `#analytics-consent` is visible on initial load and after clicking `#analytics-reject`.
- **Landmark stability & CLS across consent dismissal:** `html` `scrollbar-gutter: stable` verified on all `10` route/viewport checks; `<header>`, `<main id="main-content">`, and `<footer>` `x` and `width` coordinates remained invariant within `<= 0.5 px` across consent dismissal and theme switching; **`maxObservedCls: 0`** (`<= 0.1` budget).

### 5.3 Containerized `--network=none` 50-sample lab route measurements and built payload sizes

Reproducible containerized 50-sample invocation importing `VIEWPORTS` (`desktop` `1365×768` DPR `1`; `mobile` `390×844` DPR `2` with `isMobile: true, hasTouch: true`), `discoverRoutes`, `startDistServer`, and `verifyKernelNetworkNone` from [`www/scripts/verify-wcag-cls.mjs`](../../www/scripts/verify-wcag-cls.mjs) alongside `installPerformanceObservers` and `extractPerformanceMetrics` from [`www/scripts/measure-local-performance.mjs`](../../www/scripts/measure-local-performance.mjs) (`5` cold-context samples × `5` routes × `2` viewports = **`50` samples**, `serviceWorkers: "block"`, CDP `Network.setCacheDisabled({ cacheDisabled: true })`, `waitUntil: "load"`, `500 ms` post-`load` settle window, `0` external requests, and sorted 5-sample **`median` (`sorted[2]`) `[min` (`sorted[0]`), `max` (`sorted[4]`)]`** aggregation):

```sh
PUBLIC_RELEASE_VERSION=0.1.0 npm --prefix www run build
docker run --rm -i --network=none --cap-drop=ALL --security-opt=no-new-privileges \
  -v "$PWD:/work:ro" -w /work/www \
  mcr.microsoft.com/playwright:v1.66.0-noble@sha256:34fd38488e4367bb217f88795119f8f07eb2822ee8684d7f24d3430945319bbe \
  node --input-type=module - <<'EOF'
import { stat } from "node:fs/promises";
import path from "node:path";
import { chromium } from "/work/www/node_modules/playwright/index.mjs";
import {
  discoverRoutes,
  startDistServer,
  verifyKernelNetworkNone,
  VIEWPORTS,
} from "/work/www/scripts/verify-wcag-cls.mjs";
import {
  installPerformanceObservers,
  extractPerformanceMetrics,
} from "/work/www/scripts/measure-local-performance.mjs";

const summarizeFive = (values) => {
  const sorted = [...values].sort((a, b) => a - b);
  return { median: sorted[2], min: sorted[0], max: sorted[4] };
};

await verifyKernelNetworkNone();
const distRoot = "/work/www/dist";
const routes = await discoverRoutes(distRoot);
const server = await startDistServer(distRoot);
const externalRequests = [];
const cells = [];
let browser;

try {
  browser = await chromium.launch({ headless: true });
  for (const route of routes) {
    const htmlRel = route === "/404.html" ? "404.html" : `${route.slice(1)}index.html`;
    const { size: htmlBytes } = await stat(path.join(distRoot, htmlRel));
    for (const viewport of VIEWPORTS) {
      const samples = [];
      for (let sample = 1; sample <= 5; sample++) {
        const context = await browser.newContext({
          viewport: { width: viewport.width, height: viewport.height },
          isMobile: viewport.isMobile,
          hasTouch: viewport.hasTouch,
          deviceScaleFactor: viewport.deviceScaleFactor,
          serviceWorkers: "block",
        });
        try {
          context.on("request", (request) => {
            if (!request.url().startsWith(`${server.origin}/`)) {
              externalRequests.push(request.url());
            }
          });
          await context.addInitScript(installPerformanceObservers);
          const page = await context.newPage();
          const cdp = await context.newCDPSession(page);
          await cdp.send("Network.enable");
          await cdp.send("Network.setCacheDisabled", { cacheDisabled: true });
          await page.goto(`${server.origin}${route}`, { waitUntil: "load" });
          await page.waitForTimeout(500);
          const metrics = await page.evaluate(extractPerformanceMetrics);
          if (metrics.lcp == null || metrics.fcp == null || metrics.ttfb == null) {
            throw new Error(`Missing timing sample for ${viewport.name} ${route} (#${sample})`);
          }
          const totalTransferEstimate =
            (metrics.documentTransfer ?? 0) +
            metrics.resources.reduce((sum, entry) => sum + (entry.transferSize ?? 0), 0);
          samples.push({ ...metrics, totalTransferEstimate });
        } finally {
          await context.close();
        }
      }
      cells.push({
        route,
        htmlBytes,
        loopbackTransferBytes: summarizeFive(samples.map((s) => s.totalTransferEstimate)),
        viewport: `${viewport.name} (${viewport.width}x${viewport.height}, DPR ${viewport.deviceScaleFactor})`,
        samples: samples.length,
        lcpMs: summarizeFive(samples.map((s) => s.lcp)),
        fcpMs: summarizeFive(samples.map((s) => s.fcp)),
        ttfbMs: summarizeFive(samples.map((s) => s.ttfb)),
        cls: summarizeFive(samples.map((s) => s.cls)),
      });
    }
  }
  if (externalRequests.length !== 0) {
    throw new Error(`Unexpected external requests: ${externalRequests.join(", ")}`);
  }
  console.log(JSON.stringify({ externalRequests: externalRequests.length, cells }, null, 2));
} finally {
  await browser?.close();
  await server.close();
}
EOF
```

| Route | HTML file bytes (`<=75 KiB`) | Loopback transfer sum (`<=900 KiB`) | Viewport | Samples | LCP ms (lab `<=2,500`) | FCP ms (lab `<=1,800`) | TTFB ms (lab `<=800`) | CLS (`<=0.1`) |
|---|---:|---:|---|---:|---:|---:|---:|---:|
| `/` | `15,021 B` (`14.67 KiB`) | `42,546 B` (`41.55 KiB`) | `desktop` (`1365×768`) | `5` | `48.0 [40.0, 52.0]` | `48.0 [40.0, 52.0]` | `6.9 [5.0, 9.6]` | `0 [0, 0]` |
| `/` | `15,021 B` (`14.67 KiB`) | `42,546 B` (`41.55 KiB`) | `mobile` (`390×844`) | `5` | `60.0 [44.0, 72.0]` | `60.0 [44.0, 72.0]` | `7.4 [6.3, 12.5]` | `0 [0, 0]` |
| `/privacy/` | `8,907 B` (`8.70 KiB`) | `27,978 B` (`27.32 KiB`) | `desktop` (`1365×768`) | `5` | `44.0 [40.0, 48.0]` | `44.0 [40.0, 48.0]` | `6.9 [6.7, 8.0]` | `0 [0, 0]` |
| `/privacy/` | `8,907 B` (`8.70 KiB`) | `27,978 B` (`27.32 KiB`) | `mobile` (`390×844`) | `5` | `40.0 [40.0, 56.0]` | `40.0 [40.0, 56.0]` | `9.3 [6.4, 14.2]` | `0 [0, 0]` |
| `/tech/` | `8,649 B` (`8.45 KiB`) | `27,720 B` (`27.07 KiB`) | `desktop` (`1365×768`) | `5` | `44.0 [40.0, 52.0]` | `44.0 [40.0, 52.0]` | `7.0 [5.7, 7.9]` | `0 [0, 0]` |
| `/tech/` | `8,649 B` (`8.45 KiB`) | `27,720 B` (`27.07 KiB`) | `mobile` (`390×844`) | `5` | `44.0 [40.0, 268.0]` | `44.0 [40.0, 268.0]` | `6.4 [5.8, 131.8]` | `0 [0, 0]` |
| `/tech/evidence-gated-static-delivery/` | `10,365 B` (`10.12 KiB`) | `29,436 B` (`28.75 KiB`) | `desktop` (`1365×768`) | `5` | `60.0 [48.0, 64.0]` | `60.0 [48.0, 64.0]` | `9.2 [6.7, 12.2]` | `0 [0, 0]` |
| `/tech/evidence-gated-static-delivery/` | `10,365 B` (`10.12 KiB`) | `29,436 B` (`28.75 KiB`) | `mobile` (`390×844`) | `5` | `48.0 [40.0, 68.0]` | `48.0 [40.0, 68.0]` | `11.6 [8.0, 25.4]` | `0 [0, 0]` |
| `/404.html` | `5,327 B` (`5.20 KiB`) | `24,398 B` (`23.83 KiB`) | `desktop` (`1365×768`) | `5` | `48.0 [44.0, 60.0]` | `40.0 [36.0, 48.0]` | `6.5 [4.5, 10.1]` | `0.001769 [0, 0.001769]` |
| `/404.html` | `5,327 B` (`5.20 KiB`) | `24,398 B` (`23.83 KiB`) | `mobile` (`390×844`) | `5` | `52.0 [40.0, 76.0]` | `52.0 [40.0, 76.0]` | `10.0 [6.3, 21.8]` | `0 [0, 0]` |

Built static asset inventory in `www/dist` (`PUBLIC_RELEASE_VERSION=0.1.0`):

- **Stylesheets (`<=100 KiB` budget):** `/_astro/BaseLayout.BBJ7LkkR.css` (`7,555 B` / `7.38 KiB`) on all routes plus `/_astro/index.BbTg8Jz_.css` (`8,154 B` / `7.96 KiB`) on `/` (`15,709 B` / `15.34 KiB` max CSS).
- **JavaScript (`<=225 KiB` total / `<=75 KiB` third-party budget):** `/analytics-consent.js` (`9,185 B` / `8.97 KiB` uncompressed); **`0 B` (`0 KiB`)** third-party JavaScript loaded prior to explicit user opt-in.
- **Fonts & initial raster images:** **`0 B` (`0 KiB`)** webfont or initial page raster downloads (system font stack; icons are `/favicon-32x32.png` `1,131 B`, `/favicon-16x16.png` `502 B`, `/favicon.ico` `1,754 B`, and `/apple-touch-icon.png` `13,743 B`).
- **Diagnostic caveats & uncertainty:** Five unthrottled loopback runs per cell (`[min, max]` observed range, not a population confidence interval) execute on desktop `aarch64` container CPU without WAN TLS/CDN latency or mobile CPU/network throttling. **INP is not measured** in passive load runs (the single `#analytics-reject` click in `verify-wcag-cls.mjs` verifies functional dismissal and `0` layout shift, not field p75 INP). Note also that [`www/scripts/measure-local-performance.mjs`](../../www/scripts/measure-local-performance.mjs) retains its original 3-route list (`["/", "/privacy/", "/404.html"]`) for optional Edge diagnostics, whereas [`www/scripts/verify-wcag-cls.mjs`](../../www/scripts/verify-wcag-cls.mjs) dynamically walks `www/dist` and gates all 5 routes in CI. Manual assistive-technology testing (NVDA, VoiceOver, JAWS, 200%/400% zoom) per [`accessibility-seo-performance.md`](../experience/accessibility-seo-performance.md) §3.6 remains required before claiming full WCAG 2.2 AA conformance.

### 5.4 Live production field data status (`#183`, `#94`, `#95`)

- **Live production field Core Web Vitals (`p75 LCP <= 2.5 s`, `INP <= 200 ms`, `CLS <= 0.1` by route and device class): UNAVAILABLE / PROVISIONAL.** No real-user CrUX, Search Console, or production RUM sample exists yet.
- **Dependency coordination (no duplicate setup or unsupported claims):**
  - [#183](https://github.com/Jamula/Jamula-www-Website/issues/183) owns inaugural owner-authorized `workflow_dispatch` production cutover and live four-host verification across `jamula.net`, `www.jamula.net`, `jamula.com`, and `www.jamula.com` ([`two-free-static-apps.md`](../architecture/two-free-static-apps.md)).
  - [#94](https://github.com/Jamula/Jamula-www-Website/issues/94) owns Google Search Console property verification, sitemap submission (`https://jamula.net/sitemap-index.xml`), and CrUX/search baseline collection.
  - [#95](https://github.com/Jamula/Jamula-www-Website/issues/95) owns consent-gated GA4 production configuration, honoring default-off consent, immediate withdrawal, Global Privacy Control, and strict separation from operational/MCP telemetry ([`mcp-telemetry-runbook.md`](../operations/mcp-telemetry-runbook.md)).
  - Until post-launch traffic accumulates sufficient sample volume, any low-volume field readout must remain labeled **provisional**, and no public speed, uptime, traffic, or search-ranking claim may be made.

---

## 6. M02.99 (`#191`) exact-HEAD verification summary

| `M02` requirement | Evidence in current `main` (`db39aa518cd99aa126f3b15a144abfdb2aba2dcf`) | Disposition |
|---|---|---|
| `M02.01` (`#110`) Python script retirement | Zero `.py` files in repository; `scripts/validation/` (`.NET 11`) passes `52` unit + `7` CLI offline checks and `validate-governance .`. | Verified |
| `M02.02` `.NET 11` (`net11.0`) & ESM toolchain | [`global.json`](../../global.json) (`11.0.100`), [`Directory.Build.props`](../../Directory.Build.props) (`net11.0`), [`Jamula.slnx`](../../Jamula.slnx) (`19` projects), and native `.mjs`/`.ts` scripts build and pass with `TreatWarningsAsErrors=true`. | Verified |
| `M02.03` (`#109`, `#185`, `#192`) `>=95%` line & `>=90%` branch gate | `node scripts/coverage/collect.mjs artifacts/coverage && node scripts/coverage/gate.mjs artifacts/coverage artifacts/coverage/summary.json` exits `0` across all **14** executable components and the aggregate (`8,643/8,704` lines = **`99.30%`**, `3,926/4,070` branches = **`96.46%`**). | Verified |
| `M02.04` (`#190`) `--network=none` WCAG/CLS & SLSA provenance | `verify-wcag-cls.mjs --require-network-none` passes `10/10` route/viewport checks (`40` WCAG 2.2 AA scans, `maxObservedCls: 0`, `externalRequests: 0`); [`.github/workflows/azure-static-web-apps.yml`](../../.github/workflows/azure-static-web-apps.yml) gates `deploy` and `deploy-com` on `main`-only `attest` (`actions/attest-build-provenance`, [`supply-chain.md`](supply-chain.md)). | Verified |
| `M02.99` (`#191`) Human gate & release authorization | Requires independent Data review and Cyrus exact-SHA approval on the integrated delivery head; live field vitals remain provisional pending `#183`, `#94`, and `#95`. | **Pending human review & owner sign-off** |
