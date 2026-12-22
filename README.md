# Jamula Website

Source of truth for the public website of **Jamula, Inc.** ([`www/`](www/)), its
evidence-first architecture, privacy, legal, and product decision ledger
([`docs/`](docs/)), and first-party `.NET 11` and Node.js governance,
discovery, and operational tooling ([`scripts/`](scripts/)).

Documentation for future business-platform milestones (turnkey CRM/scheduling/billing
and the client-deployable `.NET 11` Aspire RAG accelerator) records internal
requirements, evaluations, and approval gates—not shipped features or public
commitments.

See the [product roadmap](docs/roadmap/product-roadmap.md), [current delivery roadmap](docs/roadmap/current-roadmap.md), and
[current architecture and trust boundaries](docs/architecture/current-architecture.md)
for product outcomes, milestone status, the implementation and live release
evidence, and the boundary between production endpoints, loopback tooling, and
client-hosted deliverables.

## Project status and remaining work

**2026-12-22 UTC checkpoint:** GitHub is the live tracker: [milestones](https://github.com/Jamula/JamulaWebsites/milestones),
[all open issues](https://github.com/Jamula/JamulaWebsites/issues?q=is%3Aissue+is%3Aopen),
and [project issue ledger](https://github.com/Jamula/JamulaWebsites/issues).
There are **9 open issues assigned to milestones** and **6 additional, currently unmilestoned tracking issues** (15 open overall).
M01, M06, M09 and M10 are open; M02, M03, M05 and M07 are closed; M04 and M08 are owner-deferred, not delivered.
The [delivery roadmap](docs/roadmap/current-roadmap.md) retains dated evidence and historical snapshots.

| Milestone | Status | Remaining evidence or next action |
| --- | --- | --- |
| [M01 – Visitors understand Jamula and can reach us](https://github.com/Jamula/JamulaWebsites/milestone/1) | Open · 2 open | [#254](https://github.com/Jamula/JamulaWebsites/issues/254): independent manual visitor comprehension and accessible inquiry journey. [#180](https://github.com/Jamula/JamulaWebsites/issues/180): mailbox/acceptance gate. Cyrus reports inbound external mail; `1.1.1.1` and `8.8.8.8` verified `p=none` DMARC on both domains, not outbound authentication or delivery. |
| [M02 – Reliable delivery with enforced quality gates](https://github.com/Jamula/JamulaWebsites/milestone/2) | Closed | Quality gates, coverage and provenance are delivered. |
| [M03 – AI clients can use approved Jamula knowledge safely](https://github.com/Jamula/JamulaWebsites/milestone/3) | Closed | [#120](https://github.com/Jamula/JamulaWebsites/issues/120) accepted local `127.0.0.1` MCP and public static LLM discovery; public `/mcp` and ChatGPT hosting are separate. |
| [M04 – Prospects can book and Jamula can follow up](https://github.com/Jamula/JamulaWebsites/milestone/4) | Owner-deferred · 0 open | No current assignment; [owner deferral](https://github.com/Jamula/JamulaWebsites/issues/193#issuecomment-7922457034), not delivered. |
| [M05 – Reusable client-owned AI retrieval accelerator](https://github.com/Jamula/JamulaWebsites/milestone/5) | Closed | Offline-verified client-owned accelerator; no live Jamula-hosted customer portal or client-tenant rollout is implied. |
| [M06 – Reliable releases and component maintenance](https://github.com/Jamula/JamulaWebsites/milestone/6) | Open · 4 open | [#261](https://github.com/Jamula/JamulaWebsites/issues/261), [#262](https://github.com/Jamula/JamulaWebsites/issues/262), [#263](https://github.com/Jamula/JamulaWebsites/issues/263): `css-what`; [#291](https://github.com/Jamula/JamulaWebsites/issues/291): preview quota; [#281](https://github.com/Jamula/JamulaWebsites/issues/281): closed after scheduled short-link evidence. New high YamlDotNet alert tracking: [#301](https://github.com/Jamula/JamulaWebsites/issues/301) (currently unmilestoned). |
| [M07 – Shareable Jamula-owned short links](https://github.com/Jamula/JamulaWebsites/milestone/7) | Closed | Cloudflare cutover and live redirects are delivered; ongoing monitoring is separate. |
| [M08 – Clients can receive and pay hosted invoices](https://github.com/Jamula/JamulaWebsites/milestone/8) | Owner-deferred · 0 open | No current assignment; [owner deferral](https://github.com/Jamula/JamulaWebsites/issues/187#issuecomment-7922458006), not delivered. |
| [M09 – Visitors can discover Jamula through Google](https://github.com/Jamula/JamulaWebsites/milestone/9) | Open · 1 open | [#282](https://github.com/Jamula/JamulaWebsites/issues/282): post-release Search Console account evidence, including Performance Pages/count and per-URL Indexing rows. |
| [M10 – Inquiry intent is measurable with consent](https://github.com/Jamula/JamulaWebsites/milestone/10) | Open · 2 open | [#95](https://github.com/Jamula/JamulaWebsites/issues/95): saved GA4 minimization settings are recorded; manual accessibility and separately authorized live activation/reception remain. [#283](https://github.com/Jamula/JamulaWebsites/issues/283): reusable four-origin verifier. |

**New tracking issues and user-named gaps:** The six issues below are open and currently unmilestoned; they are not counted in the milestone totals above. The suggested M01/M06 groupings are labels in their titles, not assigned milestones.

| Tracking issue | Current boundary and next evidence |
| --- | --- |
| [#298 – ASF / SoftwareFactory adoption](https://github.com/Jamula/JamulaWebsites/issues/298) | ASF is [Jamula/SoftwareFactory](https://github.com/Jamula/SoftwareFactory) (Autonomous Software Factory), as confirmed by Cyrus in [Jamula/Travel#18](https://github.com/Jamula/Travel/issues/18). No adoption is evident in this repository's local `.github` (no `softwarefactory-policy.json` or caller workflow); scope and owner still need confirmation. See the [SoftwareFactory onboarding guide](https://github.com/Jamula/SoftwareFactory/blob/main/docs/onboarding.md); Travel onboarding is separate and does not establish live autonomy here. |
| [#297 – travel.jamula.net](https://github.com/Jamula/JamulaWebsites/issues/297) | Earlier `NXDOMAIN` changed on 2026-12-22: DNS now points to `blue-flower-061bd8910.5.azurestaticapps.net`; HTTPS `/` and `/api/live` return `200`, but `/api/mcp` returns `404` and `/mcp` serves HTML fallback, not MCP. [Jamula/Travel#17](https://github.com/Jamula/Travel/issues/17) owns live domain wiring/verification and reports Azure `Validating`; the website's `/travel/` still returns `404`. This website issue tracks website-side links and boundary only. |
| [#300 – games.jamula.net](https://github.com/Jamula/JamulaWebsites/issues/300) | DNS returned `NXDOMAIN` from both public resolvers; Cyrus must identify the intended landing experience and operational owner. `Jamula/Games` was not found; [Jamula/Games-STO](https://github.com/Jamula/Games-STO) and [Jamula/Spellbook](https://github.com/Jamula/Spellbook) exist separately and are not established as hostname owners. |
| [#299 – public ChatGPT MCP](https://github.com/Jamula/JamulaWebsites/issues/299) | Public `/mcp` returned `404`; the local `127.0.0.1` MCP rejected `Authorization`. Public static `/llms.txt` and `/llms-full.txt` returned `200`; these are not a hosted ChatGPT connector. [#120](https://github.com/Jamula/JamulaWebsites/issues/120) closed for the local scope; public hosting needs a separate owner decision and account-enforced `$0` paid-overflow cap. [Jamula/Travel#24](https://github.com/Jamula/Travel/issues/24) owns separate Travel production MCP/ChatGPT access; Travel production `/api/mcp` returned `404` and has no OAuth discovery. The website issue tracks its own public-corpus boundary, not duplicate Travel implementation. |
| [#302 – true OIDC sign-in](https://github.com/Jamula/JamulaWebsites/issues/302) | The public static site has no visitor sign-in; `/login`, `/signin` and `/.well-known/openid-configuration` returned `404`. Workflow `id-token` is artifact attestation, not visitor login. M05 Entra JWT validation is offline; no Jamula-hosted customer portal or live Jamula sign-in is established. [Jamula/Travel#21](https://github.com/Jamula/Travel/issues/21) owns separate Travel production OIDC: the local interface exists, but production OIDC is not implemented and provider/timing await owner decision. The website issue tracks scope/boundary only. Cyrus must identify the intended product/hostname and identity owner; public visitor login is not an approved requirement. |
| [#301 – YamlDotNet high alert](https://github.com/Jamula/JamulaWebsites/issues/301) | GitHub Dependabot alert `#49` remains open for transitive `YamlDotNet` `18.1.0`. A compatible direct `18.1.2` pin is included in [PR #303](https://github.com/Jamula/JamulaWebsites/pull/303); AppHost restore/tests and the full Release solution build passed. The live alert remains open until protected-main integration and GitHub recheck; this is separate from `css-what`. |

The proposed `/travel/`, `/travel/2026/singapore/`, `/games/`, `/games/stfc/` and `/games/spellbook/` website routes also returned `404`.
[ADR-007](docs/decisions/adr-007-independent-app-hostnames.md) is **proposed**, not an approved DNS/alias change.
Travel's `main` at `a37e1dab0d` includes its separate YamlDotNet patch ([Jamula/Travel#5](https://github.com/Jamula/Travel/pull/5)); prior `909202b20c` was [Jamula/Travel#11](https://github.com/Jamula/Travel/pull/11). Neither proves website integration or website-side live OIDC/MCP.
For [#291](https://github.com/Jamula/JamulaWebsites/issues/291), all three Azure preview slots (`235`, `240`, `243`) were occupied on 2026-12-22; no Azure writes were made. Close-only reporting is fixed, but obsolete-slot reclamation requires an authorized release maintainer and a real eligible upload/live verification.

**Live baseline:** All four main HTTPS origins (`jamula.net`, `www.jamula.net`, `jamula.com`, `www.jamula.com`) returned `200`; all `/release.json` endpoints reported [v0.1.1](https://github.com/Jamula/JamulaWebsites/releases/tag/v0.1.1), revision `45d9c74d206d79a1256998d2b90e7745d3b36c73`. Protected `main`: `d733689f4305abe9d29e175ce776ed53b3a63dcf`. The newer main navigation fix is not in that release; no newer manual website dispatch exists beyond [run 50703568222](https://github.com/Jamula/JamulaWebsites/actions/runs/50703568222). No DNS write, production dispatch, analytics activation, public MCP exposure or other external authorization is implied.

## Architecture overview

```mermaid
flowchart TB
  subgraph Repo["Repository Components on Protected main (14 Coverage-Gated Components)"]
    MAN["www/src/content/publication-manifest.json<br/>Owner-Approved Public Corpus (#207 Closed)"]
    WWW["www/ — Astro 7 Static Site<br/>Woven Plane CSS · /tech/ Collection<br/>/llms.txt & /llms-full.txt · analytics-consent.js"]
    VAL["scripts/validation/ (.NET 11)<br/>Governance, Markdown Links, Gitignore & ZIP/CRC32"]
    GHA[".github/workflows + .github/scripts/*.mjs<br/>Secretless PR Build, .westus2.3 Preview, Release & Exact Rollback"]
    MCP["scripts/mcp/ (.NET 11, 127.0.0.1 Loopback)<br/>Caller-Brings-LLM MCP · Guardrails · Probe · Content-Free OTel"]
    MON["scripts/monitor/ (.NET 11)<br/>4-Host DNS/HTTPS/404 Monitor + --audit-readiness CLI"]
    MBR["scripts/mbr/ (.NET 11 + Vanilla JS)<br/>127.0.0.1 MBR Dashboard + OperationsEvidence"]
    ACC["accelerator/ (7 .NET 11 Aspire Projects + Bicep)<br/>Offline-Verified Single-Tenant Entra + Cited RAG Kit (M05 Closed)"]
    COV["scripts/coverage/ (Node MJS)<br/>98% Aggregate Line on Same-Repository PRs<br/>95% Line / 90% Branch on Fork PRs"]
  end

  subgraph Prod["Azure Production ($0 Incremental Spend · 4 Live HTTPS Origins)"]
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

- **Static public website (`www/`):** Astro (`output: "static"`,
  [`www/astro.config.ts`](www/astro.config.ts)) implementing the
  [Woven Plane design system](DESIGN.md). Renders the homepage capability
  narrative (`AI Strategy`, `Custom Software`, `Cloud Consulting`), an
  accessible `mailto:spam@jamula.net` inquiry link with plain-text fallback
  (Exchange Online recipient provisioning and `_dmarc` TXT remediation tracked
  in [#180](https://github.com/Jamula/JamulaWebsites/issues/180)),
  `Organization` structured data, build-time
  [`/tech/`](www/src/pages/tech/index.astro) Astro Content Collections, static
  [`/llms.txt`](www/src/pages/llms.txt.ts) and [`/llms-full.txt`](www/src/pages/llms-full.txt.ts)
  discovery endpoints bound to [`www/src/content/publication-manifest.json`](www/src/content/publication-manifest.json),
  a dedicated [`/privacy/`](www/src/pages/privacy.astro) notice, and consent-gated
  GA4 implementation. The next release candidate disables analytics; activation
  remains separately gated by [#95](https://github.com/Jamula/JamulaWebsites/issues/95).
  No server-side CMS database or contact form is deployed.
- **Approved domain and live hosting posture:** `jamula.net`, `www.jamula.net`,
  `jamula.com`, and `www.jamula.com` serve [v0.1.1](https://github.com/Jamula/JamulaWebsites/releases/tag/v0.1.1)
  (`45d9c74d206d79a1256998d2b90e7745d3b36c73`) directly over HTTPS across two
  Free Azure Static Web Apps in West US 2 (`swa-jamula-web-prod` and
  `swa-jamula-com-prod`), while PR previews isolate to
  `https://victorious-ocean-0d4abea1e-<pr>.westus2.3.azurestaticapps.net`
  ([`docs/operations/swa-preview-isolation-and-cleanup.md`](docs/operations/swa-preview-isolation-and-cleanup.md)).
  `jamula.net` is canonical for indexing; HTTP upgrades to HTTPS on the same
  hostname. Website operation must not add paid operating services; free-tier
  quotas and lack of an SLA remain real constraints rather than availability
  guarantees. See [`docs/architecture/two-free-static-apps.md`](docs/architecture/two-free-static-apps.md).
- **Independent product-outcome milestones (`M01`–`M10`):** See the
  [delivery roadmap](docs/roadmap/current-roadmap.md) for shipped, active and
  deferred outcomes. GitHub holds the live issue and milestone state.
- **Branded short links:** the website repository owns the
  [`shortlinks/`](shortlinks/) redirect source and manual Cloudflare deployment
  contract for `s.jamula.net` and `s.jamula.com`. The live cutover and observed
  routes are recorded in the [URL routing inventory](docs/operations/url-routing.md);
  ongoing drift monitoring is tracked separately in [#281](https://github.com/Jamula/JamulaWebsites/issues/281).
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
and the [`Jamula.slnx`](Jamula.slnx) solution alongside Node.js `26.15.1` and
npm `12.2.3` (all first-party Node automation and tests use ES modules in `.mjs`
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
