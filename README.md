# Jamula Website

Source of truth for the public website of **Jamula, Inc.** ([`www/`](www/)), its
evidence-first architecture, privacy, legal, and product decision ledger
([`docs/`](docs/)), and first-party `.NET 11` and Node.js governance,
discovery, and operational tooling ([`scripts/`](scripts/)).

Documentation for future business-platform milestones (turnkey CRM/scheduling/billing
and the client-deployable `.NET 11` Aspire RAG accelerator) records internal
requirements, evaluations, and approval gates—not shipped features or public
commitments.

See the [current delivery roadmap](docs/roadmap/current-roadmap.md) and
[current architecture and trust boundaries](docs/architecture/current-architecture.md)
for the reconciled `M01`–`M06` milestone ledger (11 open issues as of
`2026-12-19 UTC`: M01 `7`, M03 `1`, M04 `3`, M06 `1`; M02 and M05 closed),
the implementation baseline on `main` (`4b82e4d`, `2026-12-11 UTC`) and live
[v0.1.0](https://github.com/Jamula/Jamula-www-Website/releases/tag/v0.1.0)
evidence, and the boundary between live production endpoints, loopback tooling,
and client-hosted deliverables.

## Architecture overview

```mermaid
flowchart TB
  subgraph Repo["Repository Components on Protected main (14 Coverage-Gated Components — 4b82e4d)"]
    MAN["www/src/content/publication-manifest.json<br/>Owner-Approved Public Corpus (#207 Closed)"]
    WWW["www/ — Astro 7 Static Site<br/>Woven Plane CSS · /tech/ Collection<br/>/llms.txt & /llms-full.txt · analytics-consent.js"]
    VAL["scripts/validation/ (.NET 11)<br/>Governance, Markdown Links, Gitignore & ZIP/CRC32"]
    GHA[".github/workflows + .github/scripts/*.mjs<br/>Secretless PR Build, .westus2.3 Preview, Release & Exact Rollback"]
    MCP["scripts/mcp/ (.NET 11, 127.0.0.1 Loopback)<br/>Caller-Brings-LLM MCP · Guardrails · Probe · Content-Free OTel"]
    MON["scripts/monitor/ (.NET 11)<br/>4-Host DNS/HTTPS/404 Monitor + --audit-readiness CLI"]
    MBR["scripts/mbr/ (.NET 11 + Vanilla JS)<br/>127.0.0.1 MBR Dashboard + OperationsEvidence"]
    ACC["accelerator/ (7 .NET 11 Aspire Projects + Bicep)<br/>Offline-Verified Single-Tenant Entra + Cited RAG Kit (M05 Closed)"]
    COV["scripts/coverage/ (Node MJS)<br/>14-Component Cobertura Gate (>=95% Line / >=90% Branch — M02 Closed)"]
  end

  subgraph Prod["Azure Production ($0 Incremental Spend — v0.1.0 Live Across All 4 HTTPS Origins)"]
    SWA1["swa-jamula-web-prod (West US 2)<br/>jamula.net (canonical) + www.jamula.net"]
    SWA2["swa-jamula-com-prod (West US 2)<br/>jamula.com + www.jamula.com"]
  end

  MAN --> WWW & MCP
  WWW --> GHA
  VAL --> GHA
  COV --> WWW & VAL & GHA & MCP & MON & MBR & ACC
  GHA -->|"Authorized manual workflow_dispatch (material | fix | rollback)"| SWA1 & SWA2
  MON -->|"Scheduled checks (>80h 0-failure window) + --audit-readiness"| SWA1 & SWA2
```

## Current repository state

- **Static public website (`www/`, live at `v0.1.0`):** Astro (`output: "static"`,
  [`www/astro.config.ts`](www/astro.config.ts)) implementing the
  [Woven Plane design system](DESIGN.md). Renders the homepage capability
  narrative (`AI Strategy`, `Custom Software`, `Cloud Consulting`), an
  accessible `mailto:spam@jamula.net` inquiry link with plain-text fallback
  (Exchange Online recipient provisioning and `_dmarc` TXT remediation tracked
  in [`docs/operations/production-readiness.md`](docs/operations/production-readiness.md)
  under `#209` and `#181`), `Organization` structured data, build-time
  [`/tech/`](www/src/pages/tech/index.astro) Astro Content Collections, static
  [`/llms.txt`](www/src/pages/llms.txt.ts) and [`/llms-full.txt`](www/src/pages/llms-full.txt.ts)
  discovery endpoints bound to [`www/src/content/publication-manifest.json`](www/src/content/publication-manifest.json),
  a dedicated [`/privacy/`](www/src/pages/privacy.astro) notice, and consent-gated
  GA4 measurement controls (no server-side CMS database or contact form is deployed).
- **Approved domain and live hosting posture:** `jamula.net`, `www.jamula.net`,
  `jamula.com`, and `www.jamula.com` serve [v0.1.0](https://github.com/Jamula/Jamula-www-Website/releases/tag/v0.1.0)
  (`e753976bed605d3a59a1d971a57ff6f678e43a37`) directly over HTTPS across two
  Free Azure Static Web Apps in West US 2 (`swa-jamula-web-prod` and
  `swa-jamula-com-prod`), while PR previews isolate to
  `https://victorious-ocean-0d4abea1e-<pr>.westus2.3.azurestaticapps.net`
  ([`docs/operations/swa-preview-isolation-and-cleanup.md`](docs/operations/swa-preview-isolation-and-cleanup.md)).
  `jamula.net` is canonical for indexing; HTTP upgrades to HTTPS on the same
  hostname. Website operation must not add paid operating services; free-tier
  quotas and lack of an SLA remain real constraints rather than availability
  guarantees. See [`docs/architecture/two-free-static-apps.md`](docs/architecture/two-free-static-apps.md).
- **Canonical milestones (`M01`–`M06`; 11 open issues as of `2026-12-19 UTC`):**
  - `M01 - Public website launch & buyer trust` (`#182`, `#183`, `#204`, `#205`,
    and `#206` closed; remaining open gates: [#94](https://github.com/Jamula/Jamula-www-Website/issues/94),
    [#95](https://github.com/Jamula/Jamula-www-Website/issues/95),
    [#180](https://github.com/Jamula/Jamula-www-Website/issues/180),
    [#181](https://github.com/Jamula/Jamula-www-Website/issues/181),
    [#209](https://github.com/Jamula/Jamula-www-Website/issues/209),
    [#244](https://github.com/Jamula/Jamula-www-Website/issues/244), and
    [#249](https://github.com/Jamula/Jamula-www-Website/issues/249)).
  - `M02 - .NET 11, 95%/90% coverage & CI modernization` (`100%` closed across
    all `8` issues: `#110`, `#184`, `#185`, `#190`, `#192`, `#109`, `#208`, `#191`).
  - `M03 - Zero-inference-cost MCP & content-suppressed OTel` (`#108`, `#115`,
    `#116`, `#119`, and `#207` closed via [`docs/operations/m03-acceptance-matrix.md`](docs/operations/m03-acceptance-matrix.md);
    [#120](https://github.com/Jamula/Jamula-www-Website/issues/120) human/RAI
    release gate open).
  - `M04 - Turnkey business operations (CRM, scheduling & billing)` (readiness
    packet merged; external gates [#186](https://github.com/Jamula/Jamula-www-Website/issues/186),
    [#187](https://github.com/Jamula/Jamula-www-Website/issues/187), and
    [#193](https://github.com/Jamula/Jamula-www-Website/issues/193) open).
  - `M05 - Client-deployable .NET 11 Aspire RAG accelerator` (`100%` closed:
    `#189`, `#188`, and `#194` via [`accelerator/RELEASE_READINESS.md`](accelerator/RELEASE_READINESS.md)).
  - `M06 - Dependency & supply-chain maintenance` (open:
    [#245](https://github.com/Jamula/Jamula-www-Website/issues/245), three
    remaining `css-what` alerts after the merged `glob` / `minimatch` fixes).
- **Operational, MCP, accelerator, and governance tooling (`scripts/`, `accelerator/`, and `Jamula.slnx`):**
  - [`scripts/validation/`](scripts/validation/) — `.NET 11` repository governance,
    relative Markdown link, `.gitignore` parity, and preview-archive validator
    (`JamulaValidation`; live preview, dual-site recovery/exact-rollback, and
    production HTTP/CSP verification run via `.github/scripts/verify-preview.mjs`,
    `.github/scripts/release.mjs`, and `.github/scripts/production-deployment.mjs`).
  - [`scripts/monitor/`](scripts/monitor/) — zero-dependency `.NET 11` scheduled
    apex DNS A-record, HTTP-to-HTTPS same-host upgrade, HTTPS 200 content,
    canonical link, and Jamula custom 404 drift monitor (`JamulaMonitor`), plus
    a read-only post-release readiness audit CLI (`JamulaMonitor --audit-readiness [--json]`)
    checking 4-origin `/release.json` convergence, core canonical-host routes
    (`/robots.txt`, `/sitemap-index.xml`, `/llms.txt`, `/tech/`), and
    `jamula.net`/`jamula.com` `MX`, `SPF`, `google-site-verification`, and `_dmarc`
    DNS posture. Scheduled failures open one GitHub issue with the failing run
    link via `.github/scripts/uptime-alert.mjs`; further failures reuse it until
    an operator verifies recovery and closes it.
  - [`scripts/mbr/`](scripts/mbr/) — local loopback (`127.0.0.1`) `.NET 11`
    Monthly Business Review dashboard (`JamulaMbr`), including fail-closed
    public-only M03 operations evidence validation (`OperationsEvidence.cs`).
  - [`scripts/mcp/`](scripts/mcp/) — loopback-only (`127.0.0.1`) `.NET 11`
    caller-brings-LLM read-only Model Context Protocol (`MCP`) server
    (`JamulaMcp`) built on `ModelContextProtocol.AspNetCore`,
    `Microsoft.Extensions.AI.Abstractions`, [`publication-manifest.json`](www/src/content/publication-manifest.json),
    `McpGuardrails` rate/token/kill-switch ceilings, `HostingBoundaryProbe`, and
    content-suppressed BCL OpenTelemetry (`ActivitySource` / `Meter`).
  - [`accelerator/`](accelerator/) — offline-verified `7`-project `.NET 11`
    Aspire single-tenant RAG reference topology (`AppHost`, `Api`, `Authorization`,
    `Connectors`, `Rag`, `ServiceDefaults`, `Telemetry`) plus private-Key-Vault
    Azure Bicep IaC ([`accelerator/infra/main.bicep`](accelerator/infra/main.bicep),
    [`accelerator/DEPLOYMENT_PLAYBOOK.md`](accelerator/DEPLOYMENT_PLAYBOOK.md),
    and [`accelerator/RELEASE_READINESS.md`](accelerator/RELEASE_READINESS.md))
    for client-owned tenant deployments (`$0` Jamula custody; `M05` closed).
  - [`scripts/coverage/`](scripts/coverage/) — Cobertura inventory and coverage
    evaluator enforcing asymmetric `>=95%` line and `>=90%` branch thresholds
    across all `14` first-party executable components and the overall aggregate
    ([`scripts/coverage/README.md`](scripts/coverage/README.md)).

Repository workflow configuration documents the intended deployment boundary; it
does not by itself prove live DNS, TLS, secret, or account-side configuration.

## Releasing

Production is deployed only by an authorized manual, versioned `workflow_dispatch`
run from protected `main`; merging a pull request never deploys to production, and
isolated pull-request previews are never promoted.

After owner authorization, dispatch `.github/workflows/azure-static-web-apps.yml`
with the required `change_type` classification:

```sh
# Material production change: creates baseline v0.1.0 (if no release exists yet)
# or increments the next patch tag vMAJOR.MINOR.(PATCH+1) with attached .zip + .sha256 assets
gh workflow run azure-static-web-apps.yml --ref main -f change_type=material

# Non-material operational/script fix: reuses the latest immutable published release tag
gh workflow run azure-static-web-apps.yml --ref main -f change_type=fix

# Exact-artifact rollback: restores permanent release assets (v0.1.1+)
# or an unexpired Actions artifact (-f rollback_run_id=<run-id> within the 5-day retention cap;
# once an Actions-only artifact expires, use reviewed main revert + change_type=fix source recovery)
gh workflow run azure-static-web-apps.yml --ref main -f change_type=rollback -f rollback_tag=<vX.Y.Z>
```

Monitor the run through `swa-deployment` environment approval, `.net` and `.com`
deployments, live CSP/release verification, and GitHub Release publication.
Published GitHub Releases and their `vMAJOR.MINOR.PATCH` tags (stamped into
`/release.json`) are the authoritative release history; `www/package.json` remains
the local development baseline. See the
[release runbook](docs/architecture/two-free-static-apps.md) and
[dual-site release recovery and exact-artifact rollback](docs/operations/dual-site-release-recovery.md)
for permissions, verification, retries, and partial-deployment recovery.

## Local development

CI uses a single root [`global.json`](global.json) (`11.0.100`), shared MSBuild
settings in [`Directory.Build.props`](Directory.Build.props),
and the [`Jamula.slnx`](Jamula.slnx) solution alongside Node.js `26.13.0` and
npm `12.2.1` (all first-party Node automation and tests use ES modules in `.mjs`
or TypeScript in `.ts`). From the repository root:

```sh
npm --prefix www ci
npm --prefix www run dev
```

Run website formatting checks, `astro check` + production static build, generated-HTML/contrast checks, and website regression suites:

```sh
npm --prefix www run format:check
npm --prefix www run build
node www/scripts/test_built_site.mjs
node --test "www/tests/*.test.mjs"
```

## Governance, security, licensing, and sponsorship

- [`PRODUCT.md`](PRODUCT.md) and [`DESIGN.md`](DESIGN.md) define current product
  truth, non-fabricated evidence boundaries, and the Woven Plane visual system.
- [`docs/README.md`](docs/README.md) indexes the architecture, legal, privacy,
  security, experience, and roadmap records.
- [`CONTRIBUTING.md`](CONTRIBUTING.md) covers branch hygiene, coding/toolchain
  standards, required validation commands, and exact-SHA PR approval rules.
- [`SECURITY.md`](SECURITY.md) covers supported versions and private vulnerability
  reporting via GitHub Security Advisories.
- [`LICENSE`](LICENSE), [`LICENSE_SCOPE.md`](LICENSE_SCOPE.md),
  [`TRADEMARKS.md`](TRADEMARKS.md), and
  [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) define the Apache-2.0 license
  grant for Jamula-authored code/technical docs, reserved Jamula brand/editorial
  exclusions, and third-party MIT attributions.
- [`.github/FUNDING.yml`](.github/FUNDING.yml) configures optional GitHub Sponsors
  support (`@cyrusjamula`) for open-source stewardship of the Apache-2.0 tooling
  and engineering templates in this repository. Sponsorship is strictly optional
  and does not purchase commercial Jamula, Inc. consulting services, support SLAs,
  or rights in reserved brand/content materials.

For governance, workflow, MCP, and `.NET 11` validation checks from the repository root:

```sh
dotnet build Jamula.slnx --configuration Release --nologo
dotnet run --project scripts/validation/JamulaValidation.csproj --configuration Release -- validate-governance .
dotnet run --project scripts/validation.tests/JamulaValidation.Tests.csproj --configuration Release
dotnet run --project scripts/validation.cli.tests/JamulaValidation.Cli.Tests.csproj --configuration Release
dotnet run --project scripts/monitor/tests/JamulaMonitor.Tests.csproj --configuration Release
dotnet run --project scripts/mcp/tests/JamulaMcp.Tests.csproj --configuration Release
node --test .github/scripts/swa-preview.test.mjs .github/scripts/verify-preview.test.mjs .github/scripts/release.test.mjs .github/scripts/uptime-alert.test.mjs
```

For `#109` coverage-inventory and template checks (requires `npm --prefix www ci`
first; see [`scripts/coverage/README.md`](scripts/coverage/README.md)):

```sh
node --test "scripts/coverage/*.test.*"
```
