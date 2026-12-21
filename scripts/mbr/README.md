# Repository monthly business review

A small, reusable, read-only dashboard for `Jamula/Jamula-www-Website`. Runs on
.NET 11 with vanilla HTML/CSS/JavaScript and no third-party packages, analytics,
external fonts, cloud resources, deployment changes or paid services.

This is a **local web dashboard opened in the Copilot Browser canvas**, not a
registered project canvas extension. Extension scaffold/reload tooling was not
available during implementation; no undocumented SDK or hand-written extension
skeleton is used. Code is repository-shared; generated data stays local.

## Run and refresh

Requires a supported .NET 11 SDK and GitHub CLI (`gh`) already authenticated to
github.com. The API only reads this repository's pull requests and issues.
Public repository metadata can be read with ordinary CLI authentication; private
access needs repository visibility, **Issues: read** and **Pull requests: read**
for fine-grained credentials (classic credentials need the corresponding repo
scope). Do not broaden permissions just for this dashboard. No billing permission
is requested.

From the repository root in PowerShell:

```powershell
Set-Location scripts\mbr
dotnet run -- --snapshot 2026-11
dotnet run -- --verify-reconciliation .local\reconcile-sample.json
dotnet run
```

The first command reads GitHub and saves a real initial snapshot. It prints
repository-only JSON and exits nonzero on source failure/invalid cost input.
The server prints its OS-assigned `http://127.0.0.1:<port>` URL. Open it in the
Copilot Browser canvas or an ordinary browser. It listens only on IPv4 loopback,
ignores external URL bindings, and stops with Ctrl+C. Keep that process running
while reviewing. There is no background service installation.

The executive page defaults to the current **UTC** calendar month (November 2026
at initial delivery), displayed simply as "November 2026" and "Month to date".
Select **Refresh** to fetch every page and replace its snapshot. A missing snapshot presents
a refresh prompt, not invented metrics. Source failure shows Unknown for that
entire source; other successful sources remain usable. Snapshots and imports
live in `scripts\mbr\.local\` when launched as above; do not commit or publish them.
For a published executable or launch from another working directory, `.local`
is beside the executable unless the working directory contains `wwwroot`.
An interrupted refresh leaves the previous snapshot intact; retry refresh.

Use the [Side-quest operations review runbook](../../docs/operations/side-quest-operations-review.md)
for the monthly evidence discussion that builds on this MBR. The runbook does
not add dashboard metrics or change what the collector reads.

## Executive view and audit access

The page answers four business questions: what activity was delivered, what work
is open, what cost is known, and what needs management attention. A short business
readout leads; merged pull requests and completed issues remain **activity**, not
features shipped, customer outcomes, revenue or proof of deployment. There is no
invented overall health score, target, trend or approval/blocker state.

The owner requested a CEO/CTO briefing rather than an engineering tracker.
Accordingly, month inputs, filters, item links/lists, timestamps, median merge
time, cost evidence tables and source-definition panels are absent from this
view. One Refresh button remains. Saved, stale (at least 24 hours old), partial
and failed-refresh states stay visible in plain language. Failed refreshes keep
the previous review with a warning instead of silently presenting it as current.

When open issue #86 is present, the readout highlights the unresolved homepage
inquiry path and proposes confirming the owner-approved destination and wording
before publication. This is a curated interpretation of that issue's scope,
not an inference that approval is absent or that revenue was lost. On
2026-11-02 UTC, issue #86 was open and a read of `https://jamula.net` showed
only in-page navigation, not a contact destination. The dashboard does not
continuously inspect the live site; it only retains this focus while #86 is
open in its issue observation. It does not declare commercial readiness if the
issue disappears. Attention is limited to three evidence-supported items:
the contact-path work when open, data/cost gaps, and unmeasured business impact.
No customer or revenue analytics are collected.

Exact source health, period bounds, observation times, item URLs, detailed cost
provenance and median merge time remain in `.local\snapshot-YYYY-MM.json` and the
read-only `/api/snapshot?month=YYYY-MM` endpoint. Use
`dotnet run -- --snapshot YYYY-MM` for another month's audited data. To view it,
open `http://127.0.0.1:<port>/?month=YYYY-MM`, for example `?month=2026-10`.
The page has no month-picker controls. Refresh stays scoped to the requested
month. Completed months show full-month activity; their open-work counts and
management priorities are explicitly current, not reconstructed historical
backlog or a statement about which constraints existed during that month.
Future months explicitly have no activity observations yet; present workload is
not a forecast.
Without an explicit `?month=`, Refresh follows the current UTC month even if the
page was left open across a month boundary. An explicit month stays pinned.
The heading changes only after data for the requested month loads successfully.
Freshness is rechecked at the 24-hour boundary and when the page becomes visible,
without fetching GitHub or replacing an in-progress refresh message.
Concurrent server/CLI collectors use separate temporary files before atomic
snapshot replacement; the last successful publication wins. A per-snapshot
`.lock` file serializes publication across processes (bounded sharing-lock retry);
it contains no data and remains in ignored local storage.
API readers allow delete sharing, so a reader can finish the old observation
while a collector publishes its replacement on Windows.

Only fixed endpoints are exposed. A same-origin POST with `X-MBR-Refresh: 1`
refreshes; GET only reads local data. Month input never becomes a shell command.
The CLI is spawned with argument arrays, no shell. Host/origin checks, no CORS,
CSP and text-only rendering protect the loopback interface. This is not a
multi-user/authenticated server: processes or people sharing your OS account can
read your local repository observations.

## KPI definitions and boundaries

| KPI | Definition |
| --- | --- |
| Active PRs | Currently open at refresh, including drafts. |
| Merged PRs | `merged_at` in the selected UTC month, through observation time. |
| Closed, not merged | Snapshot-only list using `closed_at`; not counted as delivered PRs. |
| Active issues | Currently open issues; REST issue records with `pull_request` are excluded. |
| Completed issues | Closed with latest `state_reason=completed`, `closed_at` in the month. |
| Other issue closures | `not_planned` or unavailable/other state reason; never assumed completed. |
| Median PR open-to-merge | Median elapsed hours from creation to merge, with sample size; not coding time. |

UTC windows are `[first day 00:00Z, next month first day 00:00Z)`. For example,
October 31 at 18:00 Pacific daylight time belongs to November in UTC. Current
months are month-to-date; future periods have no observations. The snapshot includes
the exact window, observation timestamp and collection start. Requests are live
and sequential within each source, not a transactional GitHub snapshot.

**Current backlog is never presented as historical month-end backlog.** Historical
delivery uses latest object state/timestamps, not an immutable event ledger.
Reopening/reclosing an issue or changing its reason can revise older results.
Snapshots overwrite the prior observation for that month; copy a local snapshot
outside the repo yourself if an immutable approved review is needed.

Each REST source is independently paginated in 100-record pages until a short
page; no GitHub search 1,000-result cap or CLI default list limit. Any page failure
discards that source, preventing partial counts. A 200-page safety ceiling reports
Unavailable rather than claiming completeness. Large repositories incur more
read calls. Review status, CI blocking and Actions job history are not queried.
Actions billing uses one additional, repository-filtered monthly summary request.

## AI tokens, Actions minutes and money

Refresh automatically reads the **repository-filtered Actions billing summary**:
`GET /organizations/Jamula/settings/billing/usage/summary?year=YYYY&month=M&repository=Jamula%2FJamula-www-Website&product=actions`.
It never falls back to organization-wide billing or another repository. Existing
`gh` credentials must already have access (the endpoint requires organization
administrator access); the dashboard never requests additional permissions.
If access, network, schema or attribution checks fail, the page reports
"Billing source unavailable" and a partial review, not zero. Future months
are not queried. Empty reports do not establish measured zero.

The summary must confirm repository, organization, product and selected month.
Runner minutes sum minute-denominated SKUs' `grossQuantity` before discounts;
`netQuantity` is shown separately after discounts. Reported net Actions USD sums
`netAmount` across runner and storage rows. Storage quantities never become minutes.
These are GitHub-reported usage and charges, **not job wall time or a final invoice**;
reporting can lag, including after month end. Unknown units or malformed rows
make the source unavailable rather than silently dropping costs.

Official source: GitHub, [REST API billing usage / organization summary](https://docs.github.com/en/rest/billing/usage#get-billing-usage-summary-for-an-organization),
verified 2026-11-02 UTC against API version `2026-03-10`. This endpoint is public
preview. The live October 2026 filtered response confirmed the repository scope,
798 gross runner minutes, zero net minutes after discounts, and USD 0 net
reported Actions charges (including storage). This dated observation is not a
promise of future free operation.

AI tokens remain **unknown**, not zero, until a repository-attributed provider
export is imported. The UI says "No repository token source", not "Not tracked".
GitHub AI credits/premium requests are not input/output/cache token counts.
This tool deliberately does not read user-wide Copilot session history or
unrelated accounts. It does not interpret Copilot usage multipliers as dollars
or whole-session aggregates as monthly usage.

Use an optional, manually sourced `.local\costs-YYYY-MM.json`. Only attribute data
to this repo when your evidence supports that scope. Do not copy raw invoices,
credentials, personal account data or private session content into imports.
All monetary fields are **USD**; convert externally with evidence in `source`
before importing another currency. There is no implied currency conversion.

Schema example below is **synthetic documentation**, not measured operating data;
it is not loaded automatically:

```json
{
  "repo": "Jamula/Jamula-www-Website",
  "month": "2026-11",
  "measurements": [
    {
      "key": "aiInputTokens",
      "value": 120,
      "basis": "actual",
      "source": "Synthetic example: repository-attributed provider export",
      "scope": "Jamula/Jamula-www-Website",
      "asOf": "2026-11-02T00:00:00Z",
      "coveredFrom": "2026-11-01T00:00:00Z",
      "coveredThrough": "2026-11-02T00:00:00Z"
    }
  ]
}
```

Supported keys:

- `aiInputTokens`, `aiOutputTokens`, `aiCacheReadTokens`, `aiCacheWriteTokens`:
  separate nonnegative integer counts; do not double-count cache categories.
- `actionsElapsedMinutes`: summed elapsed **job** time, if independently sourced.
- `actionsRunnerMinutes`: reported runner usage before discounts.
- `actionsBillableMinutes`: reported runner usage after discounts, not workflow wall time.
- `aiUsd`, `actionsUsd`, `hostingUsd`, `domainUsd`: independently attributed amounts.

`basis` is `actual` or `estimated`. Every row needs a source, exact repository
scope, recorded timestamp and exclusive coverage end. Coverage must lie inside
the month and not extend beyond the observation or recorded timestamp.
For estimated USD rows, also supply `pricingSource` (provider URL/export reference
and calculation assumptions) and `pricingDate` (`YYYY-MM-DD`). State runner type,
rate, free allowances and retry/matrix handling in the evidence where relevant.
The importer validates structure/coverage, not the truth of user-supplied evidence.
Missing required fields (including an omitted amount), duplicate keys, negative
values, unknown fields, wrong scope and invalid estimates
reject the entire import explicitly. Refresh after changing an import.
Successful automatic billing takes precedence over matching imported keys;
other imports (including AI) are retained. If billing fails, valid imported
measurements remain visible with the source warning. An invalid supplemental
import remains an explicit error even when automatic billing succeeds.
The snapshot CLI exits nonzero for unavailable automatic billing as well as
work-item source failures or invalid imports. Future billing marked not-applicable
does not fail collection. The snapshot is still saved for inspection on partial
collection.

The snapshot retains actual/estimated basis, source, scope, coverage and recording
time. Imported values on the executive page label their basis and whether they
cover the month to date or only a partial period. AI input/output/cache categories
stay separate and Actions minutes distinguish usage before and after discounts,
not elapsed workflow time. Missing usage identifies its unconnected/unavailable
source; no recorded money is "Spend not measured". Recorded money is labeled
"Reported spend; total unverified", never total spend.
Each imported Actions minute row retains its own basis and coverage on the page;
an estimated partial-period net value cannot inherit an actual full-period label.
Positive amounts below one cent display as `< $0.01`, not a rounded `$0.00`;
an explicitly recorded zero still displays as `$0.00`.
**Total repo spend always remains Unknown**
because these optional categories do not establish exhaustive cost coverage.
Free hosting configuration is not proof of a measured $0 bill. Actions elapsed
job minutes are not billable runner minutes: OS/runner multipliers, rounding,
retries, matrices, included allowances and billing terms may differ.

## M03 public-only MCP operations evidence (`mcp-ops-YYYY-MM.json`)

The MBR snapshot (`Snapshot.McpOperations`) also supports an optional, local,
repository-scoped `.local\mcp-ops-YYYY-MM.json` file for the monthly
[Side-quest operations review](../../docs/operations/side-quest-operations-review.md).

- **Scope:** Strictly `"public-only"` (never revives retired private portal
  metrics).
- **Unknown-never-zero semantics:** When no file is present, `status` is
  `"unknown"`, `hostingStatus` is `"local-only"`, and all live telemetry,
  quota, coverage, and comparable-period metrics stay `"unknown"` / `null` —
  never zero or pass.
- **Privacy and schema enforcement:** Unmapped fields (such as raw prompts,
  queries, passages, or user identities), wrong repository/month scope,
  out-of-window timestamps, negative counts, or a `"local-only"` host claiming
  `"verified-live"` telemetry reject the entire import as `"invalid"` and cause
  the snapshot CLI to exit nonzero.
- **Coverage readiness:** Optional exact-revision `coverage` accepts 40-hex
  `commitSha`, summed `linesCovered`/`linesValid`, `branchesCovered`/`branchesValid`,
  and `componentCount`/`componentsPassing`, computing `meetsGate` strictly from
  exact integer counts (>=95% line, >=90% branch, all components passing).

## M04 local-only zero-PAN 3-way payment reconciliation verifier (`--verify-reconciliation`)

To support [#187](https://github.com/Jamula/Jamula-www-Website/issues/187)
(`M08.01`; historically `M04.02`) and the historical
[#193](https://github.com/Jamula/Jamula-www-Website/issues/193) runbook
without adding custom backend or `www/` middleware, `JamulaMbr`
provides an offline, local-only operator CLI mode that deterministically
verifies 3-way processor-to-accounting-to-bank reconciliation extracts. See
[M04 turnkey operations readiness](../../docs/operations/m04-turnkey-readiness.md)
and the [M08 Stripe runbook](../../docs/payments/stripe-hosted-billing-runbook.md)
for governing professional, owner, and operational gates.

From the repository root:

```powershell
dotnet run --project scripts\mbr\JamulaMbr.csproj --configuration Release -- --verify-reconciliation .local\reconciliation-sample.json
```

Keep real or sandbox extracts strictly inside gitignored local or restricted
operator storage — **never commit financial exports, customer PII, or payment
identifiers to Git**. `dotnet run --project` resolves relative input paths
from `scripts/mbr/`; use an absolute path for files elsewhere.

### Guardrails and exit codes

1. **Hard `SEV-1` Zero-PAN / CVC / Credential Guard (runs before schema binding):**
   Recursively scans every JSON property key, string value, and numeric token.
   Immediately fails closed (`InvalidOperationException` in C#, exit code `1`
   on CLI `stderr` with `SEV-1` quarantine and purge guidance, **never echoing
   raw digits, emails, or secrets**) if any field contains:
   - A 13–19 digit Luhn-valid PAN candidate (contiguous, space-separated,
     hyphen-separated, or numeric),
   - Prohibited payment/credential keys (`cvc`, `cvv`, `cid`, `pin`, `pan`,
     `cardNumber`, `routingNumber`, `accountNumber`, `iban`, `email`, `secret`,
     `apiKey`, `privateKey`, `password`, `accessToken`, `refreshToken`), or
   - Inline secret tokens (`sk_live_`, `sk_test_`, `rk_live_`, `whsec_`,
     `Bearer `, PEM blocks, `cvc=`/`cvv=`/`routing=`/`account=`) or raw email
     addresses.
2. **Strict schema (`JsonUnmappedMemberHandling.Disallow`):**
   Requires `repo` (`"Jamula/Jamula-www-Website"`), `environment` (`"test"`,
   `"sandbox"`, or `"live"`), `currency` (`"USD"`), `previousCutoffUtc` <
   `currentCutoffUtc`, opaque identifier tokens, and 2-decimal cent precision.
   `environment` records the caller-declared extract mode only; the offline
   verifier does not authenticate merchant-account or live/test mode provenance,
   which the reconciler and independent reviewer must verify directly against
   the authoritative processor, accounting, and bank exports. Unknown fields or
   malformed rows exit `1`. Invalid CLI flags exit `2`.
3. **Single-extract cutoff alignment & deterministic 3-way tie-out:**
   - Within the supplied extract, requires `lastReconciledCutoffUtc == previousCutoffUtc`
     (or `initialBaseline: true` on the initial activation run); because the CLI
     is stateless across runs, the reconciler and independent reviewer must
     verify `lastReconciledCutoffUtc`, `initialBaseline`, and carried-forward
     unsettled items (`pending` charges, `in_transit` payouts, and open
     quarantined exceptions) against the prior signed-off period archive so
     weekend/holiday intervals and outstanding items cannot be dropped.
   - Sums `gross - fee` across `settled` processor itemized rows (`charge`,
     `refund`, `dispute`, `adjustment`, `ach_return`), verifying exact tie-out
     to each processor payout's `netAmount`, matching accounting ledger entries
     (`invoice_payment`, `open_invoice`, `credit_memo`, `reversal`,
     `fee_adjustment`, `credit_adjustment`, `dispute_clearing`), and unique bank
     deposit settlement references (`payoutId`, `USD`, `amount`, and settlement
     window).
   - Ensures refunds with `retainsOriginalFee: true` never double-subtract
     retained original charge fees (while allowing explicitly flagged newly
     assessed refund fees via `newRefundFeeAssessed: true` paired with matching
     credit-memo fee expense), and unsettled/pending `T+4` ACH charges or
     pre-settlement `ach_return` rows (`priorChargeSettled: false`) never
     generate false ledger `reversal` entries (while still validating any
     supplied accounting postings on zero-value returns).
   - Emits structured `quarantinedExceptions` whenever any mismatch, cutoff
     gap/overlap, unauthorized partial payment, or open/under-review dispute
     exists (`status: "reconciled"` exits `0`; `status: "quarantined"` exits
     `1`).

Synthetic schema example (documentation only, opaque IDs):

```json
{
  "repo": "Jamula/Jamula-www-Website",
  "environment": "test",
  "currency": "USD",
  "lastReconciledCutoffUtc": "2026-12-04T23:00:00Z",
  "previousCutoffUtc": "2026-12-04T23:00:00Z",
  "currentCutoffUtc": "2026-12-07T23:00:00Z",
  "payouts": [
    {
      "payoutId": "po_20261207_01",
      "status": "settled",
      "currency": "USD",
      "netAmount": 76.00,
      "initiatedAtUtc": "2026-12-07T14:00:00Z"
    }
  ],
  "processorItems": [
    {
      "transactionId": "ch_1001",
      "kind": "charge",
      "status": "settled",
      "currency": "USD",
      "gross": 100.00,
      "fee": 3.20,
      "occurredAtUtc": "2026-12-05T15:30:00Z",
      "payoutId": "po_20261207_01",
      "invoiceId": "inv_1001"
    },
    {
      "transactionId": "re_1002",
      "kind": "refund",
      "status": "settled",
      "currency": "USD",
      "gross": -20.00,
      "fee": 0.00,
      "occurredAtUtc": "2026-12-05T17:30:00Z",
      "payoutId": "po_20261207_01",
      "invoiceId": "inv_1001",
      "originalTransactionId": "ch_1001",
      "retainsOriginalFee": true
    },
    {
      "transactionId": "adj_1003",
      "kind": "adjustment",
      "status": "settled",
      "currency": "USD",
      "gross": -0.80,
      "fee": 0.00,
      "occurredAtUtc": "2026-12-05T18:30:00Z",
      "payoutId": "po_20261207_01"
    }
  ],
  "accountingEntries": [
    {
      "entryId": "le_1001",
      "kind": "invoice_payment",
      "currency": "USD",
      "grossAmount": 100.00,
      "feeExpense": 3.20,
      "postedAtUtc": "2026-12-05T15:30:00Z",
      "invoiceId": "inv_1001",
      "processorTransactionId": "ch_1001",
      "invoiceAmountDue": 100.00
    },
    {
      "entryId": "le_1002",
      "kind": "credit_memo",
      "currency": "USD",
      "grossAmount": 20.00,
      "feeExpense": 0.00,
      "postedAtUtc": "2026-12-05T17:30:00Z",
      "invoiceId": "inv_1001",
      "processorTransactionId": "re_1002"
    },
    {
      "entryId": "le_1003",
      "kind": "fee_adjustment",
      "currency": "USD",
      "grossAmount": 0.80,
      "feeExpense": 0.00,
      "postedAtUtc": "2026-12-05T18:30:00Z",
      "processorTransactionId": "adj_1003"
    }
  ],
  "bankDeposits": [
    {
      "depositId": "dep_3001",
      "payoutId": "po_20261207_01",
      "currency": "USD",
      "amount": 76.00,
      "settledAtUtc": "2026-12-07T20:00:00Z"
    }
  ]
}
```

### M08 offline hosted-payment fixture (`--verify-payment-rehearsal`)

[#255](https://github.com/Jamula/Jamula-www-Website/issues/255) owns the
synthetic hosted-payment journey; [#187](https://github.com/Jamula/Jamula-www-Website/issues/187)
owns qualification and gates. The checked-in synthetic
[payment rehearsal fixture](tests/payment-rehearsal.fixture.json) adds a safe,
repeatable offline control without connecting Stripe, QuickBooks, a bank, or
any account. Run from the repository root:

```powershell
dotnet run --project scripts\mbr\JamulaMbr.csproj --configuration Release -- --verify-payment-rehearsal tests\payment-rehearsal.fixture.json
```

- This separate command accepts only `test` or `sandbox` top-level mode; `live`
  is rejected. It applies the same strict JSON and zero-PAN/credential guard
  recursively, including nested reconciliation input; output never echoes
  prohibited material. It accepts opaque IDs only; never put a bearer URL,
  customer data, a credential, or an actual financial export in Git.
- `paymentLink` requires invoice-specific fixed USD amount, customer scope,
  private delivery and configured Dashboard limit `1`. `observations` prove
  checkout completion (distinct from final settlement), deactivation, rejection
  of a second visit, and settlement of the **original** payment. An explicit
  `replayOf` references the original checkout event ID and must retain the
  original payment ID and checkout-time settlement state; repeated copies are
  ignored and do not increment checkout completions. A second distinct checkout
  is quarantined, including while the original payment is pending. Replay
  attempts are counted, but any invalid replay produces
  `invalid_replay_quarantined` rather than a safe-ignore disposition.
- Optional `cancellation` describes a **distinct unpaid** invoice/link and
  requires `invoiceStateBeforeCancellation` to be `open`, `uncollectible`,
  or `unpaid`; `paid`, `void`, or `draft` are quarantined. It checks final
  void/inactive states, canceled or not-applicable subscription, zero remaining
  unpaid invoices and disabled portal replacement payment. When supplied,
  reconciliation also quarantines current or prior settled processor charges
  for that invoice; prior anchors are not proof of an unpaid invoice, even
  when fully refunded. It must never void the primary settled invoice; a
  separate fixture case is required.
- Optional `fallback` checks a non-card, equal-service route available before
  payment. `keyboardStatus` and `screenReaderStatus` are strictly
  `not_tested`, `passed`, or `failed`. The checked-in fixture explicitly uses
  `not_tested`; operator-reported failure quarantines, and an operator-reported
  pass is never independent accessibility or WCAG evidence.
- Optional nested `reconciliation` runs the existing three-way verifier and
  requires exactly one pending or settled processor charge for that invoice; it
  must be the original settled payment. Failed charges do not count. The
  fixture includes a retained-fee refund, won dispute, payout and synthetic bank
  deposit; replaying an export row is quarantined rather than double-counted.
  Missing nested data is reported as absent, not as a pass.
- Exit `0` means only that supplied offline checks passed; exit `1` means
  quarantine or input failure. The result explicitly reports
  `accessibilityEvidenceStatus`, `replayDisposition`, checkout/replay counts
  and nested reconciliation status when supplied. The offline fixture does
  **not** verify an actual hosted page, provider configuration, connector,
  bank path, screen reader, or owner/professional approval. The real rehearsal
  still requires independently reviewed sanitized evidence in the restricted
  operator store, attached to [#187](https://github.com/Jamula/Jamula-www-Website/issues/187).

## Verify offline

From the repository root:

```powershell
dotnet run --project scripts\mbr\tests\JamulaMbr.Tests.csproj
node --test scripts\mbr\tests\ui.test.mjs
dotnet run --project scripts\validation\JamulaValidation.csproj --configuration Release -- validate-governance .
```

The dependency-free .NET fixture runner covers page traversal and page failure,
UTC boundaries (including Pacific conversion), merged versus abandoned PRs,
completed versus not-planned issues, missing access, missing costs, scoped import
validation and origin controls. Node's built-in runner checks the executive
readout, truthful activity/usage summaries, bounded attention, plain month
heading, refresh and stale/error states without installing packages. It also
prevents engineering tracker controls/links from returning to the main page.
No fixtures write to GitHub or load live billing.

The Windows integration fixtures use a private copied `gh.exe`, per-provider
gate markers, and loopback-only web hosts. Each web host owns a Windows job
attached before requests begin; teardown waits for the job's entire process tree
to exit before deleting fixture files, with a 15-second job deadline and bounded
parent-exit waits. Collector cancellation and the two-minute execution timeout
allow at most 15 seconds to confirm the owned provider's exit after a tree kill.
An unconfirmed exit or cleanup error is explicit; if collection also failed,
both errors are retained in an aggregate (including caller cancellation).
Successful cleanup preserves caller cancellation unchanged. Deterministic
in-process tests confirm a kill exception is ignored only after exit is confirmed;
non-exit and termination/wait failures remain explicit without networking.
Assertion failures release and settle pending refreshes. A cleanup failure
reports both the original failure and the cleanup error. These checks can run
alongside the offline Node suites without shared fixture directories.

API definitions: [repository issues](https://docs.github.com/en/rest/issues/issues#list-repository-issues)
and [pull requests](https://docs.github.com/en/rest/pulls/pulls#list-pull-requests).
The collector pins REST `2022-11-28` and GitHub.com. A server-side error deliberately
omits raw CLI stderr and GitHub response bodies; check `gh auth status` locally
when diagnosing access, without sharing credential output.
