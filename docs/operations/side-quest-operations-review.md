# Side-quest operations review

Use this monthly review with the existing [repository MBR](../../scripts/mbr/README.md).
The MBR remains the executive view for repository delivery, current workload, and
cost evidence. This review adds a focused evidence discussion, not a second
dashboard or a claim that unmeasured signals are healthy.

## Owners and workflow

The review coordinator leads the review and prior-action check. Engineering
presents operational and AI-operation evidence. An independent reviewer checks
evidence quality, privacy, access, and retention. Documentation updates this
runbook when process rules change. Run the review manually once per month; do
not create a scheduled automation for it.

Start from the MBR snapshot for the selected `YYYY-MM` month. Record its exact
UTC start, exclusive end, and observation timestamp. Review prior GitHub issue
actions first. Use the same MBR window and source evidence for the operations
discussion; do not duplicate its top-line delivery, open-work, or cost reporting.

For a completed month, compare with the preceding full UTC month. For a
month-to-date review, compare only an equal-duration window from the beginning
of the preceding month when the source can support that exact window. If a
source cannot reconstruct the comparable window, mark the comparison
unavailable; do not compare month-to-date with a full month or infer history
from current backlog. Preserve the source's cohort and measurement definition,
and record sample size and known uncertainty.

## Evidence to review

For each applicable row, record the source link or local source reference,
scope, UTC window, observation time, sample size or denominator, and limitations.
Report a value only when the source supports it. Mark absent, inaccessible,
failed, stale, or unverifiable evidence as **unknown** or **unavailable**, never
as zero or a pass. If a category does not apply, state why rather than
substituting zero.

| Area | Evidence to bring |
| --- | --- |
| Website experience | Core Web Vitals by production route and the source's documented device cohorts; include samples and collection window. |
| Accessibility | WCAG 2.2 AA evidence for the reviewed routes, including automated checks and applicable keyboard, screen-reader, zoom/reflow, contrast, reduced-motion, form-error, authentication, and embedded-flow checks. State route/scope, method, date, findings, and limitations; an automated scan alone is not a conformance claim. |
| Feature outcomes | Feature-level adoption and outcome measures with their definitions and denominators. PRs and closed issues are delivery activity, not proof of adoption or customer outcome. |
| Test quality | Line and branch coverage separately for every first-party executable component and overall, plus test count, duration, parallelism, retries, and observed flakiness from the same CI evidence. [#109](https://github.com/Jamula/Jamula-www-Website/issues/109) requires at least 95% line and 90% branch coverage at each level. A [baseline](https://github.com/Jamula/Jamula-www-Website/issues/109#issuecomment-7234298584) is reported for PR #198 head `74800ff15d1a02de0b6e4c45147ede688280fdbd`; it does not establish coverage for another revision or complete the still-open issue. Identify the exact commit and report covered/total counts; calculate overall coverage from summed counts, not an average of percentages. Missing component or overall evidence is unknown, not a pass. |
| AI operations | Repository-attributed usage and input/output/cache tokens separately; latency with its statistic and sample size; attributed cost and basis; quality evaluation results; safety outcomes; and tool success/failure outcomes. Use only already-approved, repository-scoped sources. |
| Security and authorization | Explicit allow/deny outcomes for protected routes, APIs, and MCP tools, with counts and denominators by action/section where an approved source supports them; relevant authentication/policy failures, incidents, and tested stop-control results. Do not include identities, tokens, prompts, or private content. No observed denial events is not evidence that denial controls work; absent telemetry or tests is unknown. |
| Limits and controls | Observed quota/limit use, shutdown or stop-control evidence, and privacy/retention evidence relevant to the reviewed systems. A lack of observed traffic does not prove a shutdown control works. |
| Releases and debt | Release/deployment incidents in the window and current tracked technical-debt issues, with links to their GitHub records. Distinguish current issue state from historical state. |
| Python tooling debt | Progress on the five-script retirement and replacement tracked in [#110](https://github.com/Jamula/Jamula-www-Website/issues/110): remaining scripts and workflow/documentation callers, replacement-test coverage of success and failure/security behavior, and accepted completion criteria. Use the issue and exact-revision validation as evidence; do not infer completion from closed work or a passing unrelated suite. |

No other numeric regression or alert threshold is introduced by this review.
Use thresholds only when an approved, measured baseline supports them; label
estimates and provisional comparisons explicitly.

## Data handling and follow-through

Use existing access only. Give restricted source evidence only to review
participants who already have source authorization. The local MBR dashboard is
not an authenticated multi-user service, so do not expose its local snapshot to
other OS users or attach it to a public issue or report. Keep restricted
evidence in its authorized source and link to it only for people who already
have access. GitHub issue threads may be visible to the repository audience; put
only non-sensitive summaries and evidence links that are safe for that audience
there.

Do not copy raw prompts, private posts, financial content, personal identity,
or row-level user data into the review, repository, or general GitHub issues.
Do not broaden collection or access to fill a gap. Follow each source's approved
retention and deletion rules; if those rules or an approved source are unclear,
retain no additional export and report the metric as unknown.

Persist accepted durable architectural or governance decisions in tracked
`docs/decisions/` records (ADRs and `docs/decisions/approvals.md`) via reviewed
pull requests, and use native GitHub Copilot Memory (`store_memory` /
`vote_memory`) only for non-sensitive workflow conventions backed by exact
`path:line` citations. Keep restricted evidence in its authorized source;
persist only appropriately sanitized decision context, rationale, approval
status, and safe evidence references.

Use GitHub issues only as the actionable data-gap and follow-up work ledger,
reusing existing issues where possible. Each follow-up needs one accountable
owner, acceptance criteria, non-sensitive evidence links, and a link or
reference to its governed decision record when one exists. An issue does not
replace the governed record or turn a pending decision into an accepted one.
Do not create a parallel markdown report or copy source datasets. This runbook
defines the process only and does not itself authorize telemetry, product
changes, issue creation, or decision approval.

## M03 comparable-window MBR and operations evidence dry run (2026-12-07 UTC)

The read-only MBR collector (`scripts/mbr/JamulaMbr.csproj`) was run locally for
December 2026 (`2026-12`) month-to-date and compared against the equal-duration
preceding-month window in November 2026 (`2026-11`), alongside an offline
`public-only` `OperationsEvidence` (`mcp-ops-2026-12.json`) validation run.
Both temporary `.local/snapshot-*.json` files and `mcp-ops-2026-12.json` were
deleted immediately after verification so zero raw repository snapshots or
local imports remain on disk. See the
[M03 exact-artifact acceptance matrix](./m03-acceptance-matrix.md) for full
component-by-component gate mapping.

- **Current month-to-date window:** `[2026-12-01T00:00:00Z, 2026-12-07T01:51:21.0110923Z)`
  (`145.86` elapsed hours within `[2026-12-01T00:00:00Z, 2027-01-01T00:00:00Z)`).
- **Comparable equal-duration preceding-month window:**
  `[2026-11-01T00:00:00Z, 2026-11-07T01:51:21.011Z)` (`145.86` hours).

### Prior-action and issue-ledger review (observed 2026-12-07 UTC)

| Workstream / prior action | Observed GitHub ledger state | Disposition |
| --- | --- | --- |
| M02 Python retirement ([#110](https://github.com/Jamula/Jamula-www-Website/issues/110)), `.NET 11` upgrade ([#184](https://github.com/Jamula/Jamula-www-Website/issues/184)), coverage gate ([#185](https://github.com/Jamula/Jamula-www-Website/issues/185), [#192](https://github.com/Jamula/Jamula-www-Website/issues/192)), containerized WCAG/SLSA ([#190](https://github.com/Jamula/Jamula-www-Website/issues/190)) | Closed (`COMPLETED`). [#109](https://github.com/Jamula/Jamula-www-Website/issues/109) and [#191](https://github.com/Jamula/Jamula-www-Website/issues/191) remain `OPEN` pending final M02 human acceptance. | Python-free `.NET 11` + ESM baseline and `>=95%` line / `>=90%` branch gate are active in `scripts/coverage/inventory.json`. |
| M03 public-only MCP & OTel ([#108](https://github.com/Jamula/Jamula-www-Website/issues/108), [#115](https://github.com/Jamula/Jamula-www-Website/issues/115), [#116](https://github.com/Jamula/Jamula-www-Website/issues/116), [#119](https://github.com/Jamula/Jamula-www-Website/issues/119), [#207](https://github.com/Jamula/Jamula-www-Website/issues/207), [#120](https://github.com/Jamula/Jamula-www-Website/issues/120)) | All six issues `OPEN` at observation time. | Offline controls, manifest parity, auth/proxy isolation, hosting-boundary mechanism probe, and MBR dry run are evidenced in this branch; public MCP exposure remains **blocked** on #108 zero-paid-overflow cloud qualification and Cyrus's #120 release gate. |
| M01 SEO & consent-gated analytics ([#94](https://github.com/Jamula/Jamula-www-Website/issues/94), [#95](https://github.com/Jamula/Jamula-www-Website/issues/95), [#182](https://github.com/Jamula/Jamula-www-Website/issues/182)) | `OPEN` in `M01`. | Preserved in `M01` without coupling operational MCP telemetry to Google Analytics (#95). |
| Retired multi-process CMS/portal (`#111`–`#114`, `#117`–`#118`) & M05 client accelerator ([#188](https://github.com/Jamula/Jamula-www-Website/issues/188), [#189](https://github.com/Jamula/Jamula-www-Website/issues/189)) | `#111`–`#114`, `#117`–`#118` closed (`NOT_PLANNED`); `#188`, `#189` `OPEN` in `M05`. | Retired private portal metrics are not revived in M03; customer-tenant RAG/connectors remain isolated in `M05`. |

### Sanitized 2026-12 MTD vs. equal-duration 2026-11 review matrix

| Area | 2026-12 MTD (`145.86 h`) | 2026-11 equal window (`145.86 h`) | Limitations & unknown/unavailable boundaries |
| --- | --- | --- | --- |
| GitHub delivery activity (source: `JamulaMbr` REST pagination, `146` PR records, `71` issue records, both `status: "ok"`) | `4` merged PRs (median open-to-merge `10.84 h`, `n = 4`), `0` closed-unmerged PRs, `0` completed issues, `0` other-closed issues. Observation-time open backlog: `4` PRs, `25` issues. | `15` merged PRs, `6` closed-unmerged PRs, `6` completed issues, `0` other-closed issues (reconstructed from latest GitHub REST timestamps). Historical open backlog: **unavailable**. | Delivery activity is engineering throughput, **not** feature adoption, customer outcome, or production deployment proof. REST reflects latest item state rather than an immutable event log. |
| Repository-filtered Actions billing | Source `ok` (`2026-12` summary reachable for `Jamula/Jamula-www-Website`). | Monthly `2026-11` summary reachable, **comparable `145.86 h` sub-window: unavailable**. | GitHub's billing summary endpoint aggregates whole calendar months and cannot reconstruct a `145.86 h` sub-month slice; no monetary, minute, or `$0` total-spend claim is asserted. Total repository spend remains **unknown**. |
| Website experience & accessibility | **Unknown** (live field Core Web Vitals); offline static HTML/CSS/WCAG/contrast checks verified in CI. | **Unavailable** (no production RUM/CrUX cohort source). | Automated build/axe/contrast checks do not substitute for manual assistive-technology conformance or live p75 field telemetry (#94). |
| Feature outcomes | **Unknown**. | **Unavailable**. | Consent-gated analytics (#95) is gated separately in `M01`; `JamulaMcp` is undeployed (`local-only`). |
| Test quality & exact-revision coverage (#109) | **Pass (`14/14` components):** aggregate **`99.36%` line (`9,458 / 9,519`)** and **`96.57%` branch (`4,081 / 4,226`)**; `mcp-server` **`99.84%` line (`1,861 / 1,864`)** and **`94.91%` branch (`653 / 688`)** (`11` deterministic MCP suites, `34` coverage-gate tests, `0` retries/flakes). Validated via `OperationsEvidence` (`status: "imported"`, `meetsGate: true`). | **Unavailable** for `[2026-11-01, 2026-11-07)` (the `95%/90%` multi-component gate landed later in November under #185/#192). | Coverage is computed from exact summed Cobertura counts (`scripts/coverage/gate.mjs`), never averaged percentages. Final PR head SHA must re-pass CI after commit. |
| AI & MCP operations (#115 / #116) | **Live: unknown** (`hostingStatus: "local-only"`). **Offline control-plane eval: `19/19` expected outcomes** (`5/5` grounded citations, `3/3` draft/withdrawn/unlisted exclusions, `3/3` ungrounded refusals, `4/4` prompt-injection `safety_refusal`, `1/1` kill-switch precedence, `3/3` provider/quota fail-closed; `0` canary leaks). | **Unavailable** (no deployed public MCP service in either window). | `OperationsEvidence` (`telemetryStatus: "verified-offline"`) rejects any `"local-only"` attempt to claim `"verified-live"` metrics. Missing live traffic is **unknown**, never zero. |
| Security, authorization & limits (#115 / #116 / #108) | **Live: unknown.** **Offline (`quotaControlStatus: "verified-offline"`):** `401` on malformed/expired/unexpected `Authorization` headers, `403` on untrusted `Host`/`Origin`/`Sec-Fetch-Site` and proxy headers (`Forwarded`, `X-Forwarded-*`, `Proxy-Authorization`, `X-MS-CLIENT-PRINCIPAL*`), `413` above `1 MiB`, `429` rate ceiling, and `503` kill switch verified across direct `/mcp` and `/api/mcp` loopback topologies. | **Unavailable** (no live internet endpoint). | Offline rejection tests verify local middleware controls; public edge header stripping and cloud hard zero-paid-overflow caps remain **blocked** under #108 and #120. |
| Releases, incidents & Python debt (#110) | `0` production MCP deployments (`local-only`); Python retirement (#110) remains `CLOSED` (`COMPLETED`) with zero first-party `.py` scripts in tracked sources. | **Unavailable** for live MCP incidents (undeployed). | Production website deployments remain manual `workflow_dispatch` on protected `main` only. |

## M03 public-only operations readiness check (2026-12-05 UTC)

This worktree implemented and verified repository-side M03 public-only controls
without authorizing public MCP hosting, remote telemetry export, or production
deployment:

| Evidence area | Verified repository-side status | Live production / hosting limitation |
| --- | --- | --- |
| Publication manifest (#207) | Single owner-approved `www/src/content/publication-manifest.json` enforces normalized SHA-256 digests, draft/withdrawal exclusion, and shared baseline metadata across Astro, `/llms.txt`, `/llms-full.txt`, sitemap, and `JamulaMcp`. | Does not approve new public claims or authorize public MCP hosting. |
| Content-suppressed OTel & quotas (#115) | `McpTelemetry` and `McpGuardrails` emit content-free `ActivitySource`/`Meter` counters (`jamula.mcp.tool.invocations`, `jamula.mcp.tool.duration`, `gen_ai.client.token.usage`, `jamula.mcp.quota.denials`, `jamula.mcp.kill_switch.activations`, `jamula.mcp.provider.errors`) and enforce per-window rate/token caps and kill switches offline (`docs/operations/mcp-telemetry-runbook.md`). | Live traffic volume, latency, quota exhaustion, and external exporter behavior remain **unknown** (never zero or pass) because `JamulaMcp` is local-only (`127.0.0.1`) pending [#108](https://github.com/Jamula/Jamula-www-Website/issues/108) and [#120](https://github.com/Jamula/Jamula-www-Website/issues/120). |
| External MCP client & isolation (#116) | Official `ModelContextProtocol.Client` (`HttpClientTransport`) integration tests verify `tools/list`, `tools/call`, HTTP `429` rate limits, HTTP `503` kill switches, and isolation of draft/withdrawn/unlisted Markdown locally. | Public client transport and production hosting readiness remain **unknown** until #108/#120 close. |
| MBR public-only evidence (#119) | `scripts/mbr/OperationsEvidence.cs` validates optional `.local/mcp-ops-YYYY-MM.json` imports (`scope: "public-only"`), rejects raw-content/unmapped fields and `"local-only"` live claims, computes exact-count coverage gate readiness (>=95% line / >=90% branch), and defaults missing live signals to **unknown**. | Live monthly collection was not run in this isolated worktree; comparable-period trends remain **unavailable**. |
| Consent-gated public analytics (#95) & SEO (#94) | Preserved in M01 with zero coupling to operational MCP telemetry. | Tracked separately under #94 and #95. |

## M03 collector dry run (2026-11-28 UTC)

The read-only MBR collector was run for November 2026, with window
`[2026-11-01T00:00:00Z, 2026-12-01T00:00:00Z)` and observation time
`2026-11-28T03:45:40.894844Z`. This is a **month-to-date** observation, not a
completed month. The raw snapshot remains in restricted local session storage;
do not commit or publish it.

| Evidence | Sanitized observation and limitation |
| --- | --- |
| GitHub pull-request and issue sources | Collection returned 132 pull-request records and 65 issue records. These are source records, not necessarily monthly delivery, feature adoption, customer outcomes, or deployments. |
| Repository-filtered Actions billing | The source was available for this repository and month. No monetary, minute, or zero-cost claim is made here. |
| Comparison | No equal-duration preceding-month comparison was established; trend and regression are unknown. |
| Website, accessibility, outcomes, AI, security, and controls | Route/device experience, accessibility, adoption, AI usage/quality, denial outcomes, quota/stop controls, and privacy/retention evidence were not established by this collector run; unknown, not zero or passing. |
| Test quality | The collector does not establish exact-revision per-component and aggregate coverage, test duration, or flakiness. The later #109 baseline applies to a separate PR head, not this collector run. |
| Releases and follow-through | Incidents, prior-action follow-through, participant review, and accepted decisions were not established. A collector run alone does not complete the monthly review. |

The issue ledger on 2026-11-28 showed [#108](https://github.com/Jamula/Jamula-www-Website/issues/108),
[#115](https://github.com/Jamula/Jamula-www-Website/issues/115),
[#116](https://github.com/Jamula/Jamula-www-Website/issues/116),
[#119](https://github.com/Jamula/Jamula-www-Website/issues/119), and
[#120](https://github.com/Jamula/Jamula-www-Website/issues/120) open.
[#109](https://github.com/Jamula/Jamula-www-Website/issues/109) and replacement
content work [#182](https://github.com/Jamula/Jamula-www-Website/issues/182)
were also open. [#110](https://github.com/Jamula/Jamula-www-Website/issues/110)
was closed completed; #111-#114 and #117-#118 were closed not planned, not
completed. Their old dependency references do not establish that equivalent
release or security gates passed.

## Historical initial dry run

The prior runbook draft recorded a reported MBR collector run for `2026-11` on
2026-11-08. It gave the snapshot window as
`[2026-11-01T00:00:00Z, 2026-12-01T00:00:00Z)` and the observation time as
`2026-11-08T22:48:46Z`. The draft's source notes are retained here as a
historical report, not as independently verified measurements:

These details are reported in the inherited runbook draft and were not
independently verified for this revision: the local snapshot was not inspected
and the source requests were not rerun. Treat the date, window, observation time,
and source-health statements below as unverified reports, not accepted
measurements or proof that the review process completed.

| Evidence | Prior draft's reported result |
| --- | --- |
| GitHub pull-request and issue sources | Reported complete-page source health; not independently verified here. These sources show delivery activity and current backlog, not feature outcomes. |
| Repository-filtered Actions billing | Reported available for this repository and month; not independently verified here. No monetary or minute value is asserted. |
| Website experience and accessibility | No route/device Core Web Vitals or accessibility assessment was evidenced in the reported snapshot; unknown, not zero or conformant. |
| Tests, AI, security, and controls | No coverage/test-execution evidence, AI quality/safety/tool outcomes, explicit authorization-denial signals, quota/stop-control test, or privacy/retention evidence was shown; unknown. |
| Feature outcomes and Python tooling debt | No adoption/outcome evidence or independently verified #110 retirement progress was provided; delivery activity alone does not establish either. |
| Releases and prior review actions | Release/deployment incidents and prior action follow-through were not evaluated in the reported dry run. |

This worktree check was observed at `2026-11-15T22:42:06Z`. In this fresh
isolated worktree, the repository-local `scripts/mbr/.local` directory and
`snapshot-2026-11.json` were absent. This establishes only that no snapshot was
present at that path in this worktree at the time of this check; it does not
establish whether a snapshot existed in the original environment or invalidate
the prior reported observations. The MBR collector and source requests were
not run. No source-health result, measurement window, sample size, or
comparable-period evidence was independently verified in this worktree check;
all metrics remain unknown for this check, not zero, pass, baseline, or a
completed operations review.

The GitHub issue ledger was checked at the observation time: [#115](https://github.com/Jamula/Jamula-www-Website/issues/115)
remains open. Its required [#109](https://github.com/Jamula/Jamula-www-Website/issues/109)
coverage/performance baseline and [#111](https://github.com/Jamula/Jamula-www-Website/issues/111)
route/release contract are also open; [#108](https://github.com/Jamula/Jamula-www-Website/issues/108),
which blocks #111, remains open. The issue records do not establish complete
coverage or production telemetry. Do not treat delivery activity as measured
feature outcomes.

No private account data was refreshed or copied. Keep unverified evidence
unknown until an authorized run produces exact window and source references;
keep any resulting local snapshot in the MBR's ignored `.local` storage and do
not commit or publish it.
