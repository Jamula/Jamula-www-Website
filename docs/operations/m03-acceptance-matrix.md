# M03 Exact-Artifact Acceptance Matrix and Human Release Gate (#120)

**Milestone:** `M03 — Zero-inference-cost MCP & content-suppressed OTel`  
**Covered issues:** [#108](https://github.com/Jamula/Jamula-www-Website/issues/108) (`M03.01`), [#109](https://github.com/Jamula/Jamula-www-Website/issues/109) (`M02.03` cross-cutting quality gate), [#115](https://github.com/Jamula/Jamula-www-Website/issues/115) (`M03.03`), [#116](https://github.com/Jamula/Jamula-www-Website/issues/116) (`M03.02`), [#119](https://github.com/Jamula/Jamula-www-Website/issues/119) (`M03.04`), [#207](https://github.com/Jamula/Jamula-www-Website/issues/207) (`M03.05`), and [#120](https://github.com/Jamula/Jamula-www-Website/issues/120) (`M03.99`)  
**Evaluation date:** `2026-12-07 UTC`  
**Repository & toolchain baseline:** `.NET 11` (`11.0.100` / `net11.0` via `global.json`, `Directory.Build.props`, `Jamula.slnx`) and `Node.js` (`v26.12.1` ESM `.mjs` / `.ts`; Python-free)  
**Candidate source provenance:** Base `main` merge-base `3c4200c5b9622472cd343de63152803875babd6c`; initial PR [#223](https://github.com/Jamula/Jamula-www-Website/pull/223) revision `dec18626c935321d16bd367a16cf00cca5bbedf2` and Round-1 CI-verified revision `8ee8fb90fbb69782623146dea4c1b2c0e04096f6` (plus Round-2 PR #223 review updates); approved corpus manifest [`www/src/content/publication-manifest.json`](../../www/src/content/publication-manifest.json) (`manifestVersion: "2026-12-05.1"`, `schemaVersion: 1`) and published technical note [`www/src/content/tech/evidence-gated-static-delivery.md`](../../www/src/content/tech/evidence-gated-static-delivery.md) (normalized LF SHA-256 `d163faacc6fb59aa166faaad1c6290926131bd5a285c55629cfdcb2b573fe1da`)  
**Report & CI check references:** Tracked coverage inventory [`scripts/coverage/inventory.json`](../../scripts/coverage/inventory.json) (`schemaVersion: 2`); deterministic transient local artifacts `artifacts/coverage/summary.json` and component Cobertura XMLs (including `artifacts/coverage/mcp.cobertura.xml` / `mcp.cobertura.xml`) produced by `node scripts/coverage/collect.mjs` + `scripts/coverage/gate.mjs`; sanitized MBR dry-run record in [`docs/operations/side-quest-operations-review.md`](./side-quest-operations-review.md); and PR [#223](https://github.com/Jamula/Jamula-www-Website/pull/223) required CI check runs (`required-pr-validation`, `validate`, `CodeQL` / `Analyze (actions)`, `Analyze (csharp)`, `Analyze (javascript-typescript)`, `Select deployment`)  
**Evidence stage boundary:** Because embedding a commit's own SHA inside a tracked file mutates that commit's Git tree SHA, all `PASS` / `Verified offline` counts and measurements recorded below are **pre-commit worktree verification evidence**. Authoritative **final-head validation** is established only post-push on the exact published PR [#223](https://github.com/Jamula/Jamula-www-Website/pull/223) head SHA via required GitHub Actions check runs, independent **Data** acceptance review on that exact head SHA, and **Cyrus Jamula**'s exact-SHA human approval.

## 1. Executive gate disposition

- **Repository implementation & offline verification:** **PASS (pre-commit worktree/offline scope; final PR #223 head CI & Data review pending).** All first-party M03 code, publication-manifest parity controls (`manifestVersion: "2026-12-05.1"`), `ModelContextProtocol.Client` transport/auth/proxy isolation checks, content-suppressed OpenTelemetry (`ActivitySource` / `Meter`) counters, quota/kill-switch hard cutoffs, loopback hosting-boundary mechanism benchmarks, sanitized comparable-window MBR evidence review, and `>=95%` line / `>=90%` branch Cobertura thresholds (`99.36%` aggregate line, `96.57%` aggregate branch across `14/14` components in `artifacts/coverage/summary.json`) pass deterministically offline; post-push CI check runs and independent Data acceptance review remain mandatory on the final PR [#223](https://github.com/Jamula/Jamula-www-Website/pull/223) head SHA.
- **Public MCP deployment & milestone release gate:** **EXPLICITLY BLOCKED.** Neither CI success nor issue-level code completion authorizes public MCP exposure, cloud provisioning, DNS changes, spend, or merge without clearing the two remaining gates below:
  1. **Blocker 1 — Public Zero-Paid-Overflow Hosting Qualification ([#108](https://github.com/Jamula/Jamula-www-Website/issues/108)):** Local loopback mechanism tests (`scripts/mcp/HostingBoundaryProbe.cs`) verify `/mcp` and `/api/mcp` routing, `X-Robots-Tag: noindex` preview isolation, independent backend hot-swap, and application-layer `413`/`429`/`503` cutoffs, **but** no cloud candidate (Azure SWA Free `/api`, Cloudflare Workers Free, or Azure Container Apps Consumption) has proven native `.NET 11` `/mcp` routing across the four approved HTTPS hostnames with an account-enforced **$0 hard paid-overflow cap**, secretless PR preview isolation, and `<=30`-day content-free telemetry retention.
  2. **Blocker 2 — Independent Acceptance Review & Cyrus Exact-SHA Release Gate ([#120](https://github.com/Jamula/Jamula-www-Website/issues/120)):** Independent Data review on the published top-level PR head SHA and explicit human approval from **Cyrus Jamula** are required before merging to `main`, approving public MCP copy, or authorizing any disposable cloud experiment or production deployment. Any new commit invalidates prior SHA approval.

## 2. Issue-by-issue requirement-to-artifact matrix

### 2.1 Issue [#108](https://github.com/Jamula/Jamula-www-Website/issues/108) (`[M03.01 P1]`) — Zero-spend MCP hosting boundary

| Acceptance requirement | Exact source / documentation artifacts | Automated tests & verification commands | Status |
| --- | --- | --- | --- |
| Dated official-source comparison distinguishing proven capabilities from unknowns (SWA `/api`, Cloudflare Workers Free, Container Apps Consumption) | `docs/architecture/side-quests-feasibility.md` (`Current M03.01 public MCP assessment`, `Shared numeric scenario evaluation`, `Official-source register`) | `dotnet run --project scripts/validation/JamulaValidation.csproj --configuration Release -- validate-governance .` | **Verified (documentation)** |
| Disposable local mechanism experiment comparing at least two routing topologies (`/mcp` direct path vs. `/api/mcp` prefix rewrite) alongside static routes (`/`, `/tech/`), preview `noindex`, 1 MiB limit, independent backend restart/swap, and `429`/`503` cutoffs | `scripts/mcp/HostingBoundaryProbe.cs`, `scripts/mcp/Program.cs` (`--probe-hosting-boundary`) | `HostingBoundaryProbe_VerifiesTopologiesFailClosedControlsAndCliBenchmark` in `scripts/mcp/tests/Program.cs`; `dotnet run --project scripts/mcp/JamulaMcp.csproj --configuration Release -- --probe-hosting-boundary` | **Verified offline (mechanism only)** |
| Measured local unit metrics (p50/p95 latency, request/response bytes, single-process combined client+edge+backend CPU ms/invocation, managed allocation/invocation) evaluated against `1,000 req/day` (`30k/mo`) and `100,000 req/day` (`3M/mo`) scenarios without claiming production/zero-spend proof | `scripts/mcp/HostingBoundaryProbe.cs` (`MeasureWorkloadBurstAsync`, `BuildScenarioProjections`), `docs/architecture/side-quests-feasibility.md` | `HostingBoundaryProbe_VerifiesTopologiesFailClosedControlsAndCliBenchmark` (`8` operation benchmarks, `publicHostingQualified: false`, `zeroSpendProven: false`) | **Verified offline (mechanism only)** |
| Every unmet hard requirement stated as a concrete blocker; zero cloud resources provisioned, zero DNS changes, zero spend | `scripts/mcp/HostingBoundaryProbe.cs` (`DefaultUnmetHardBlockers`), `docs/architecture/side-quests-feasibility.md` | `HostingBoundaryProbe_VerifiesTopologiesFailClosedControlsAndCliBenchmark` | **Blocked on authorized cloud account & hard $0 cap (#108)** |

### 2.2 Issue [#207](https://github.com/Jamula/Jamula-www-Website/issues/207) (`[M03.05 P1]`) — Single approved publication manifest across Astro, LLM indexes, and MCP

| Acceptance requirement | Exact source / documentation artifacts | Automated tests & verification commands | Status |
| --- | --- | --- | --- |
| Versioned, owner-approved manifest with stable IDs, canonical `https://jamula.net/...` URLs, normalized LF SHA-256 digests, provenance, and default-deny validation | `www/src/content/publication-manifest.json`, `scripts/mcp/PublicCorpus.cs`, `www/src/lib/publication-manifest.ts` | `PublicCorpus_EnforcesManifestApprovalDigestsDraftExclusionAndFailClosedValidation` (`scripts/mcp/tests/Program.cs`); `www/tests/tech-and-llms.test.mjs` | **Verified offline** |
| Identical manifest drives Astro `/tech/`, sitemap, `/llms.txt`, `/llms-full.txt`, and `JamulaMcp` tools; `draft`, `withdrawn`, and unlisted Markdown excluded everywhere | `www/src/pages/llms.txt.ts`, `www/src/pages/llms-full.txt.ts`, `www/src/content.config.ts`, `scripts/mcp/PublicCorpus.cs`, `scripts/mcp/JamulaMcpTools.cs` | `PublicCorpus_LoadsRealRepositoryManifestAndMatchesLlmsOutputs`, `McpClient_ExternalHttpClientVerifiesToolsIsolationRateLimitAndKillSwitches`, `www/tests/tech-and-llms.test.mjs` | **Verified offline** |
| Symlink/reparse-point traversal, altered digests, removed files, malformed YAML/JSON, and withdrawal rebuild tested | `scripts/mcp/PublicCorpus.cs`, `docs/operations/mcp-telemetry-runbook.md` (`Section 1`) | `PublicCorpus_EnforcesManifestApprovalDigestsDraftExclusionAndFailClosedValidation`; `dotnet run --project scripts/mcp/JamulaMcp.csproj --configuration Release -- --verify-corpus www/src/content/publication-manifest.json` | **Verified offline** |

### 2.3 Issue [#116](https://github.com/Jamula/Jamula-www-Website/issues/116) (`[M03.02 P1]`) — `.NET 11` caller-brings-LLM read-only MCP server & `Microsoft.Extensions.AI` seam

| Acceptance requirement | Exact source / documentation artifacts | Automated tests & verification commands | Status |
| --- | --- | --- | --- |
| Read-only MCP tools (`get_jamula_overview`, `list_tech_notes`, `search_public_corpus`) and optional `GroundedAdvisor` (`IChatClient`) grounded strictly in approved manifest content | `scripts/mcp/JamulaMcpTools.cs`, `scripts/mcp/GroundedAdvisor.cs`, `scripts/mcp/Program.cs` | `McpHost_ServesReadyEndpointSecurityHeadersAndStreamableHttpMcpTools`, `McpHost_SupportsCurrentStatelessProtocolAndRejectsInvalidMetadata` | **Verified offline** |
| External `ModelContextProtocol.Client` (`HttpClientTransport`) verification of Streamable HTTP discovery/tools, plus explicit `401`/`403` rejection of malformed/expired/unexpected `Authorization` headers and proxy-forwarding headers (`Forwarded`, `X-Forwarded-*`, `Proxy-Authorization`, `X-MS-CLIENT-PRINCIPAL*`) with zero credential echo | `scripts/mcp/Program.cs` (`AllowsRequest`, `HasProhibitedProxyHeader`, `ClassifyAuthorizationRejection`), `docs/operations/mcp-telemetry-runbook.md` (`Sections 3–4`) | `McpClient_ExternalHttpClientVerifiesToolsIsolationRateLimitAndKillSwitches`, `McpHost_RejectsAuthorizationAndProxyHeadersViaHttpClientTransportWithoutTokenLeakage`, `McpHost_RejectsUntrustedHostOriginAndFetchSiteBeforeDispatch` | **Verified offline** |
| Offline groundedness, draft/withdrawn exclusion, out-of-domain refusal, and prompt-injection `safety_refusal` evaluation recorded without raw prompt/passage retention | `scripts/mcp/GroundedAdvisor.cs` (`IsPromptInjectionAttempt`), `docs/operations/mcp-telemetry-runbook.md` (`Section 5`) | `McpOfflineEvaluationSuite_VerifiesGroundednessSafetyIsolationAndAggregateTelemetry` (`19` evaluation cases, `0` canary leaks) | **Verified offline (public exposure blocked by #108 / #120)** |

### 2.4 Issue [#115](https://github.com/Jamula/Jamula-www-Website/issues/115) (`[M03.03 P1]`) — Content-suppressed OpenTelemetry & quota kill-switches

| Acceptance requirement | Exact source / documentation artifacts | Automated tests & verification commands | Status |
| --- | --- | --- | --- |
| Typed `.NET 11` `ActivitySource` and `Meter` (`Jamula.Mcp` `1.0.0`) instruments covering invocations, latency, input/output tokens, quota denials, kill-switch activations, provider errors, and auth/proxy denials with zero raw content leakage | `scripts/mcp/McpTelemetry.cs`, `docs/operations/mcp-telemetry-runbook.md` (`Section 2`) | `McpTelemetry_EmitsContentSuppressedSpansAndCountersWithoutQueryLeakage`, `McpHost_RejectsAuthorizationAndProxyHeadersViaHttpClientTransportWithoutTokenLeakage`, `McpOfflineEvaluationSuite_VerifiesGroundednessSafetyIsolationAndAggregateTelemetry` | **Verified offline** |
| Strict isolation from consent-gated marketing analytics (#95), documented retention (`<=30d` metrics / `<=7d` traces when an exporter is authorized), sampling, deletion, and incident shutdown runbook | `docs/operations/mcp-telemetry-runbook.md` (`Sections 2–3`) | `www/tests/analytics-consent.test.mjs`, `scripts/mcp/tests/Program.cs` | **Verified offline** |
| Hard per-window request rate caps (`429` + `Retry-After` + `-32029`), atomic `IChatClient` token reservations (`quota_exceeded`), service/model/tool kill switches (`503` + `-32001`), and explicit provider timeout/outage handling without paid fallback | `scripts/mcp/McpGuardrails.cs`, `scripts/mcp/GroundedAdvisor.cs`, `scripts/mcp/Program.cs` | `McpGuardrails_EnforcesRateLimitsTokenQuotasKillSwitchesAndProviderFailures`, `McpClient_ExternalHttpClientVerifiesToolsIsolationRateLimitAndKillSwitches` | **Verified offline** |

### 2.5 Issue [#119](https://github.com/Jamula/Jamula-www-Website/issues/119) (`[M03.04 P2]`) — Monthly MBR & MCP operations evidence review

| Acceptance requirement | Exact source / documentation artifacts | Automated tests & verification commands | Status |
| --- | --- | --- | --- |
| Monthly cadence, accountable owners, UTC windowing, equal-duration preceding-month comparison rule, prior-action check, and privacy-minimized handling integrated with `JamulaMbr` | `docs/operations/side-quest-operations-review.md`, `scripts/mbr/README.md`, `scripts/mbr/OperationsEvidence.cs` | `dotnet run --project scripts/mbr/tests/JamulaMbr.Tests.csproj --configuration Release`; `node --test scripts/mbr/tests/ui.test.mjs` | **Verified offline** |
| `OperationsEvidence` (`public-only`) schema enforces unknown-never-zero defaults, rejects unmapped/raw-content fields and `"local-only"` `"verified-live"` claims, and evaluates exact integer coverage counts | `scripts/mbr/OperationsEvidence.cs`, `scripts/mbr/Program.cs` | `scripts/mbr/tests/Program.cs`, `scripts/mbr/tests/MbrIntegrationTests.cs` | **Verified offline** |
| Sanitized `2026-12` MTD (`145.86 h`) vs. equal-duration `2026-11` (`145.86 h`) dry run executed, `mcp-ops-2026-12.json` validated, gaps marked `unknown`/`unavailable`, and `.local/` deleted | `docs/operations/side-quest-operations-review.md` (`M03 comparable-window MBR and operations evidence dry run (2026-12-07 UTC)`) | Verified read-only via `JamulaMbr -- --snapshot 2026-11` and `--snapshot 2026-12`; `.local/` removed post-check | **Verified** |

### 2.6 Issue [#109](https://github.com/Jamula/Jamula-www-Website/issues/109) (`[M02.03 P0]`) — `>=95%` line and `>=90%` branch coverage across all executable components

All `14` first-party executable components in `scripts/coverage/inventory.json` (`schemaVersion: 2`) and the summed repository aggregate exceed the required `>=95%` line and `>=90%` branch thresholds in pre-commit worktree verification using exact Cobertura counts (`node scripts/coverage/collect.mjs artifacts/coverage && node scripts/coverage/gate.mjs artifacts/coverage artifacts/coverage/summary.json`, including `artifacts/coverage/mcp.cobertura.xml`; subject to post-push CI re-verification on the final PR [#223](https://github.com/Jamula/Jamula-www-Website/pull/223) head SHA):

| Component ID | Lines covered / valid | Line % (`>=95%`) | Branches covered / valid | Branch % (`>=90%`) | Gate result |
| --- | ---: | ---: | ---: | ---: | --- |
| `website-browser` *(+ 9 validated declarative `.astro` templates)* | `1,957 / 1,964` | `99.64%` | `554 / 572` | `96.85%` | `PASS` |
| `github-automation` *(+ 5 validated declarative `.yml` workflows)* | `1,159 / 1,163` | `99.66%` | `416 / 430` | `96.74%` | `PASS` |
| `monitor` *(+ 1 validated metadata `InternalsVisibleTo.cs`)* | `206 / 208` | `99.04%` | `92 / 96` | `95.83%` | `PASS` |
| `monthly-business-review` | `675 / 676` | `99.85%` | `545 / 554` | `98.38%` | `PASS` |
| `validation-tool` | `428 / 436` | `98.17%` | `292 / 310` | `94.19%` | `PASS` |
| `coverage-gate` | `889 / 916` | `97.05%` | `354 / 368` | `96.20%` | `PASS` |
| `accelerator-authorization` | `287 / 287` | `100.00%` | `194 / 194` | `100.00%` | `PASS` |
| `accelerator-telemetry` | `48 / 48` | `100.00%` | `12 / 12` | `100.00%` | `PASS` |
| `accelerator-service-defaults` | `212 / 212` | `100.00%` | `95 / 96` | `98.96%` | `PASS` |
| `accelerator-connectors` | `631 / 634` | `99.53%` | `443 / 464` | `95.47%` | `PASS` |
| `accelerator-rag` | `633 / 635` | `99.69%` | `271 / 278` | `97.48%` | `PASS` |
| `accelerator-api` | `436 / 439` | `99.32%` | `148 / 152` | `97.37%` | `PASS` |
| `accelerator-apphost` | `36 / 37` | `97.30%` | `12 / 12` | `100.00%` | `PASS` |
| **`mcp-server`** *(7 measured `.cs` sources including `HostingBoundaryProbe.cs`)* | **`1,861 / 1,864`** | **`99.84%`** | **`653 / 688`** | **`94.91%`** | **`PASS`** |
| **Aggregate (summed counts across all 14 components)** | **`9,458 / 9,519`** | **`99.36%`** | **`4,081 / 4,226`** | **`96.57%`** | **`PASS`** |

#### `mcp-server` per-file Cobertura breakdown

| Source file | Lines covered / valid | Line % | Branches covered / valid | Branch % |
| --- | ---: | ---: | ---: | ---: |
| `scripts/mcp/GroundedAdvisor.cs` | `134 / 134` | `100.00%` | `43 / 46` | `93.48%` |
| `scripts/mcp/HostingBoundaryProbe.cs` | `616 / 616` | `100.00%` | `73 / 74` | `98.65%` |
| `scripts/mcp/JamulaMcpTools.cs` | `60 / 60` | `100.00%` | `11 / 12` | `91.67%` |
| `scripts/mcp/McpGuardrails.cs` | `217 / 217` | `100.00%` | `87 / 102` | `85.29%` |
| `scripts/mcp/McpTelemetry.cs` | `108 / 108` | `100.00%` | `31 / 34` | `91.18%` |
| `scripts/mcp/Program.cs` | `290 / 290` | `100.00%` | `132 / 132` | `100.00%` |
| `scripts/mcp/PublicCorpus.cs` | `436 / 439` | `99.32%` | `276 / 288` | `95.83%` |

## 3. Preserved milestone and governance boundaries

- **Public website & domains:** `jamula.net`, `www.jamula.net`, `jamula.com`, and `www.jamula.com` continue serving static Astro artifacts from protected `main` via manual `workflow_dispatch` only; PR previews remain isolated and secretless.
- **M01 separation:** Search Console/SEO baseline ([#94](https://github.com/Jamula/Jamula-www-Website/issues/94)), USA-only consent-gated GA4 ([#95](https://github.com/Jamula/Jamula-www-Website/issues/95)), and `/tech/` content expansion ([#182](https://github.com/Jamula/Jamula-www-Website/issues/182)) remain in `M01` with zero operational MCP telemetry sent to marketing analytics.
- **Retired scope & M05 separation:** Retired multi-process CMS/portal issues (`#111`–`#114`, `#117`–`#118`) remain `NOT_PLANNED`; authenticated single-tenant Entra customer RAG and OAuth storage connectors remain strictly scoped to the client-deployable `.NET 11` Aspire accelerator in `M05` ([#188](https://github.com/Jamula/Jamula-www-Website/issues/188), [#189](https://github.com/Jamula/Jamula-www-Website/issues/189)).

## 4. Repeatable offline verification commands

```powershell
dotnet build Jamula.slnx --configuration Release
dotnet run --project scripts\mcp\JamulaMcp.csproj --configuration Release -- --verify-corpus www\src\content\publication-manifest.json
dotnet run --project scripts\mcp\JamulaMcp.csproj --configuration Release -- --probe-hosting-boundary
dotnet run --project scripts\mcp\tests\JamulaMcp.Tests.csproj --configuration Release
node --test "scripts/coverage/*.test.*"
dotnet run --project scripts\validation\JamulaValidation.csproj --configuration Release -- validate-governance .
node scripts\coverage\collect.mjs artifacts\coverage
node scripts\coverage\gate.mjs artifacts\coverage artifacts\coverage\summary.json
```
