# M04 Exact-Issue Acceptance Matrix and Human Gate (#193)

**Milestone:** `M04 - Prospects can book and Jamula can follow up`
**Covered issues:** [#186](https://github.com/Jamula/Jamula-www-Website/issues/186)
(`M04.01`), [#193](https://github.com/Jamula/Jamula-www-Website/issues/193)
(`M04.99`), and [#256](https://github.com/Jamula/Jamula-www-Website/issues/256)
(`M04.02`, synthetic booking/CRM rehearsal). [#187](https://github.com/Jamula/Jamula-www-Website/issues/187)
was formerly `M04.02`; it is now independent M08 hosted invoicing (`M08.01`), with `#255` rehearsal.
The [current milestone map](../roadmap/current-roadmap.md#independent-product-outcome-milestones-2026-12-19-utc) is authoritative: `#193` no longer depends on `#187`, CPA/acquirer/broker gates, or M01 milestone completion. M04 requires its own verified equal-service commercial email fallback, `#256` synthetic rehearsal and an owner-authorized non-customer production-readiness check. The historical combined packet below is retained; its payment rows belong to M08, which requires its own `#255` rehearsal and non-customer readiness check.
**Checkpoint:** `2026-12-12 UTC`
**Repository baseline:** `a4f06f4889b2f6f058d977774a193ab0219537d5`; the M04
readiness packet and offline zero-PAN reconciliation verifier were merged in
`00b5998` before this checkpoint.
**Disposition:** **Repository preparation verified; operational activation
blocked; owner and professional approval not recorded.** A passing build, test,
CLI receipt, issue comment, commit, or PR merge cannot substitute for a named
human or licensed-professional decision.

## 1. Issue #193 acceptance criterion

| Required approval | Repository evidence prepared | Current evidence gap | Outcome |
| --- | --- | --- | --- |
| DPA register approved by Cyrus | Candidate-specific DPA, controller-role, region, transfer, and subprocessor gates are documented in the [M04 turnkey readiness packet](m04-turnkey-readiness.md). | No CRM/scheduler/payment provider has been selected, no exact governing DPA has been bound to an account and artifact SHA, and qualified counsel disposition plus Cyrus approval are absent. | **BLOCKED** |
| Privacy notice approved by Cyrus | The M04 runbook identifies the notices, data categories, consent separation, transfer, retention, and deletion updates required before Phase 2-4 activation. | The published [`/privacy/` notice](../../www/src/pages/privacy.astro) covers optional website analytics only; it does not disclose an approved CRM, scheduler, accounting system, or payment processor. The revised notice has not been drafted for a selected live configuration, reviewed by counsel, or approved by Cyrus. | **BLOCKED** |
| Export/deletion runbook approved by Cyrus | The CRM/scheduling pre-test, structured export, single-subject purge, shared-mailbox safeguard, retained-record, backup-expiry, and provider-exit steps are documented in the M04 packet. | No owner-authorized disposable tenant test proves export completeness, re-import fidelity, permanent single-subject purge, recycle-bin/backup behavior, accessible fallback, or provider closure. Counsel and Cyrus approval remain absent. | **BLOCKED** |
| Accounting reconciliation runbook approved by Cyrus | The processor-to-accounting-to-bank runbook, exception matrix, and local zero-PAN verifier are implemented in [`scripts/mbr/OperationsEvidence.cs`](../../scripts/mbr/OperationsEvidence.cs) and documented in [`scripts/mbr/README.md`](../../scripts/mbr/README.md). | No selected live processor/accounting/bank configuration, authorized sandbox evidence, CPA memorandum, independent reconciliation sign-off, funded `24x7` coverage, or exact-SHA Cyrus approval has been recorded. | **BLOCKED** |

The acceptance criterion is therefore **not complete**. This checkpoint does not
close [#193](https://github.com/Jamula/Jamula-www-Website/issues/193), approve
runbooks, authorize account creation or spend, or permit live customer data or
payments.

## 2. Prerequisite state

As observed on `2026-12-12 UTC`, both
[#186](https://github.com/Jamula/Jamula-www-Website/issues/186) and
[#187](https://github.com/Jamula/Jamula-www-Website/issues/187) are still
**open**. Their issue bodies require live qualification/configuration and
professional/owner approval; the repository packet alone cannot satisfy those
acceptance criteria.

### #186: CRM and scheduling

- The existing Microsoft tenant contains academic/nonprofit SKUs and no
  commercial Microsoft 365 Business Basic/Standard seat. Commercial client
  scheduling on `_FACULTY` or `Nonprofit` entitlements is not authorized.
- `spam@jamula.net` and `hello@jamula.net` remain unprovisioned in the recorded
  Exchange Online check, and `_dmarc.jamula.net` / `_dmarc.jamula.com` remain
  unresolved prerequisite observations from the M01 packet. The
  direct-email fallback cannot be treated as live.
- CRM/scheduler selection, commercial quote, DPA/counsel disposition,
  disposable export/deletion test, WCAG 2.2 AA assistive-technology journey,
  and equal-service fallback test remain open.

### #187: Hosted invoicing and accounting

- No hosted processor or accounting ledger is selected or configured.
- The offline reconciliation verifier reduces repository implementation risk;
  it does not authenticate provider exports, live/test merchant mode, account
  ownership, settlement provenance, or an approved chart of accounts.
- Acquirer/QSA, payments counsel, CPA, insurance broker, funded staffing, and
  independent reviewer evidence remain open.

## 3. Actionable human and professional blockers

| Gate | Required actor and exact action | Evidence required before status can change |
| --- | --- | --- |
| `M04-G00` | **Cyrus:** finish M01 inquiry-mailbox and DMARC readiness under `#181`, `#209`, and `#180`. | Commercially permitted mailbox/alias configuration, authoritative `_dmarc` records, and recorded external round-trip delivery pass. |
| `M04-G01` | **Cyrus:** select the CRM and scheduler path, approve the dated commercial licensing/seat disposition and quote, name the data owner, and approve the staffing and default-off policy. | Exact selected products/plan, spend boundary, workload band, owner, and artifact SHA. |
| `M04-G02` | **Qualified privacy, commercial, and marketing counsel:** review the selected DPA/transfer, notice, messaging/recording, retention, and vendor purge posture. | Written disposition tied to the exact artifact SHA, provider plan, jurisdictions, conditions, and expiry. |
| `M04-G03` | **Designated Data/Experience Operator + Cyrus:** execute the approved disposable CRM/scheduling rehearsal. | Sanitized evidence for MFA, least privilege, default-off controls, export/re-import, purge, provider exit, WCAG 2.2 AA journeys, and live equal-service fallback. |
| `M04-G04`-`M04-G07` | **Acquirer/QSA, payments counsel, active CPA, and WA commercial insurance broker:** provide the independent written dispositions listed in the M04 gate table. | Exact-architecture PCI scope/AOC, terms/consumer/sanctions approval, tax/chart-of-accounts memo, and coverage gap/quote or documented owner risk decision. |
| `M04-G08` | **Payment Operator + Independent Reviewer + Cyrus:** execute an owner-authorized test-mode hosted-payment and reconciliation rehearsal. | Sanitized provider-to-ledger-to-bank evidence, return/refund/dispute paths, passing verifier receipt, WCAG/non-card fallback checks, dated quotes, staffing model, and independent sign-off. |
| `M04-G09` | **Cyrus:** after `M04-G00` through `M04-G08`, execute the separately authorized non-customer production readiness check and record the final decision. | Exact final PR head and affected Git blob OIDs, conditions, expiry/re-review trigger, named operators, approved DPA/privacy/export-deletion/reconciliation artifacts, and explicit live-activation scope in the [approval register](../decisions/approvals.md). |

## 4. Safe current operating posture

Until every gate above is recorded:

- keep `www/` static and free of CRM, booking, and payment scripts, iframes,
  hosted-payment forms, custom middleware, or credential stores;
- before `M04-G00` through `M04-G08` are recorded, do not create or configure
  production CRM, scheduling, accounting, or payment accounts under this issue;
  after those gates are recorded, the separately Cyrus-authorized `M04-G09`
  configuration and readiness check may use only synthetic, non-customer data
  and must keep real customer data and live client payments disabled;
- do not publish a booking or payment URL, accept live client payment, or ingest
  real client data;
- do not describe the DPA, privacy, export/deletion, or reconciliation runbooks
  as approved;
- do not rely on the current analytics-only `/privacy/` notice for Phase 2-4
  processing; and
- keep the issue and `M04` milestone open until the exact external evidence and
  human decisions exist.

## 5. Repeatable repository checks

These checks validate repository behavior only:

```powershell
dotnet run --project scripts\mbr\tests\JamulaMbr.Tests.csproj --configuration Release
dotnet run --project scripts\validation\JamulaValidation.csproj --configuration Release -- validate-governance .
```

Checkpoint results on `2026-12-12 UTC`:

| Check | Result | Boundary |
| --- | --- | --- |
| M04 assertions in the MBR fixture runner | **`112` PASS** for reconciliation math, quarantine branches, strict schema, zero-PAN/credential rejection, and all `7` M04 CLI paths | Validates offline repository behavior only. The runner then failed during unrelated MBR Windows integration-fixture cleanup because `gh.exe` was locked; no M04 assertion failed. |
| `validate-governance .` | **PASS** | Validates relative links, governance files, deployment boundary, and ignore rules. It does not validate live vendors or approvals. |

Passing repository checks verifies the offline reconciliation implementation and
repository governance. It does **not** verify any live vendor tenant, licensed
professional opinion, human approval, customer-data readiness, or production
activation.
