# M04 Exact-Issue Acceptance Matrix and Human Gate (#193)

**Milestone:** `M04 - Prospects can book and Jamula can follow up`
**Covered issues:** [#186](https://github.com/Jamula/Jamula-www-Website/issues/186)
(`M04.01`), [#193](https://github.com/Jamula/Jamula-www-Website/issues/193)
(`M04.99`), and [#256](https://github.com/Jamula/Jamula-www-Website/issues/256)
(`M04.02`, synthetic booking/CRM rehearsal). [#187](https://github.com/Jamula/Jamula-www-Website/issues/187)
was formerly `M04.02`; it is now independent M08 hosted invoicing (`M08.01`), with `#255` rehearsal.
The [current milestone map](../roadmap/current-roadmap.md#independent-product-outcome-milestones-2026-12-19-utc) is authoritative: `#193` no longer depends on `#187`, CPA/acquirer/broker gates, or M01 milestone completion. M04 requires its own verified equal-service commercial email fallback, `#256` synthetic rehearsal and an owner-authorized non-customer production-readiness check. The historical combined packet below is retained; its payment rows belong to M08, which requires its own `#255` rehearsal and non-customer readiness check.
The [M04 offline booking/CRM rehearsal](m04-booking-rehearsal.md) provides an executable
synthetic consistency fixture; it does not replace live `#256` evidence, vendor selection,
or the `#193` owner gate.
**Official-source checkpoint:** `2026-12-20 UTC`; the historical
`2026-12-12 UTC` checkpoint and its evidence classifications are retained below.
**Repository reconciliation:** `2026-12-21 UTC`, distinct from the official
vendor-source reads.
**Repository baseline:** `main` `0bc71dbc17caf37c53f0ff1a645d8317dd56dfe0`;
the qualification packet was merged in [#241](https://github.com/Jamula/Jamula-www-Website/pull/241)
at head `a9a1b2bd249388d7cd0727d631ae33bc7f0d17d0`. The final review raised
a circular selection/testing dependency; this matrix resolves that documentation
conflict without treating the review as vendor approval.
**Disposition:** **Repository preparation verified; operational activation
blocked; owner and professional approval not recorded.** A passing build, test,
CLI receipt, issue comment, commit, or PR merge cannot substitute for a named
human or licensed-professional decision.

## Current M04 issue boundaries

| Issue | Current boundary and evidence | Remaining disposition |
| --- | --- | --- |
| [#186](https://github.com/Jamula/Jamula-www-Website/issues/186) | Qualification and selection; merged [#241](https://github.com/Jamula/Jamula-www-Website/pull/241) contains official-source research and a no-middleware configuration blueprint. No vendor is selected. | Cyrus: commercial entitlement or written Microsoft confirmation, current US quote/plan and named data owner; qualified counsel: DPA/region/transfer and control disposition. Candidate approval for disposable testing is distinct from final selection/activation. |
| [#256](https://github.com/Jamula/Jamula-www-Website/issues/256) | Separately owned synthetic booking/CRM/follow-up rehearsal; [#266](https://github.com/Jamula/Jamula-www-Website/pull/266) reviewed preparation but did not change its runbook or execute its live rehearsal. The [offline verifier](m04-booking-rehearsal.md) checks synthetic consistency only. | Named operator and owner-authorized disposable account, commercially permitted and verified equal-service fallback, synthetic booking/reschedule/cancel/conflict, CRM/export/delete and accessibility evidence. Reference that issue; no duplicate or live rehearsal is claimed here. |
| [#193](https://github.com/Jamula/Jamula-www-Website/issues/193) | Parent human gate: depends on `#186` and `#256` plus a separately authorized non-customer production-readiness check. M01 completion, M03, M08, M09 and M10 are not prerequisites. | Cyrus: exact final PR head/affected Git blob OIDs, selected vendors/accounts, DPA/privacy/export-deletion approvals, named operators, staffing and explicit activation scope. No live customer data is authorized. |

## 1. Issue #193 acceptance criterion

| Required approval | Repository evidence prepared | Current evidence gap | Outcome |
| --- | --- | --- | --- |
| DPA register approved by Cyrus | Candidate-specific DPA, controller-role, region, transfer, and subprocessor gates are documented in the [M04 turnkey readiness packet](m04-turnkey-readiness.md). | No CRM/scheduler has been selected, no exact governing DPA has been bound to an account and artifact SHA, and qualified counsel disposition plus Cyrus approval are absent. | **BLOCKED** |
| Privacy notice approved by Cyrus | The M04 runbook identifies the notices, data categories, consent separation, transfer, retention, and deletion updates required before Phase 2 activation. | The published [`/privacy/` notice](../../www/src/pages/privacy.astro) covers optional website analytics only; it does not disclose an approved CRM or scheduler. The revised notice has not been drafted for a selected live configuration, reviewed by counsel, or approved by Cyrus. | **BLOCKED** |
| Export/deletion runbook approved by Cyrus | The CRM/scheduling pre-test, structured export, single-subject purge, shared-mailbox safeguard, retained-record, backup-expiry, and provider-exit steps are documented in the M04 packet. | No owner-authorized disposable tenant test proves export completeness, re-import fidelity, permanent single-subject purge, recycle-bin/backup behavior, accessible fallback, or provider closure. Counsel and Cyrus approval remain absent. | **BLOCKED** |
| Independent M08 accounting row (not an M04 exit criterion) | The processor-to-accounting-to-bank runbook, exception matrix, and local zero-PAN verifier are implemented in [`scripts/mbr/OperationsEvidence.cs`](../../scripts/mbr/OperationsEvidence.cs) and documented in [`scripts/mbr/README.md`](../../scripts/mbr/README.md). | `#187` / `#255` own hosted invoicing qualification and rehearsal, including their professional gates. No M08 approval is recorded here. | **OUT OF SCOPE / NOT A BLOCKER FOR M04** |

The acceptance criterion is therefore **not complete**. This checkpoint does not
close [#193](https://github.com/Jamula/Jamula-www-Website/issues/193), approve
runbooks, authorize account creation or spend, or permit live customer data or
payments.

## 2. Prerequisite state

As observed during the `2026-12-21 UTC` repository reconciliation,
[#186](https://github.com/Jamula/Jamula-www-Website/issues/186),
[#193](https://github.com/Jamula/Jamula-www-Website/issues/193), and
[#256](https://github.com/Jamula/Jamula-www-Website/issues/256) are **open**.
The repository packet alone cannot satisfy their external/professional/owner
acceptance criteria. `#187` / `#255` are separate M08 issues, not M04 prerequisites.

### #186: CRM and scheduling

- The existing Microsoft tenant contains academic/nonprofit SKUs and no
  commercial Microsoft 365 Business Basic/Standard seat. Commercial client
  scheduling on `_FACULTY` or `Nonprofit` entitlements is not authorized.
- The recorded `2026-12-10 UTC` Exchange Online check found `spam@jamula.net`
  and `hello@jamula.net` unprovisioned; the M01 packet also records missing
  `_dmarc.jamula.net` / `_dmarc.jamula.com` at that time. No new DNS, mailbox
  or account check was performed for this checkpoint. M04 may independently
  verify a commercially permitted equal-service fallback without waiting for
  M01 milestone completion; none is currently recorded as verified.
- CRM/scheduler selection, commercial quote, DPA/counsel disposition,
  disposable export/deletion test, WCAG 2.2 AA assistive-technology journey,
  and equal-service fallback test remain open.

### #187 / #255: Independent M08 hosted invoicing and accounting

- No hosted processor or accounting ledger is selected or configured.
- The offline reconciliation verifier reduces repository implementation risk;
  it does not authenticate provider exports, live/test merchant mode, account
  ownership, settlement provenance, or an approved chart of accounts.
- Acquirer/QSA, payments counsel, CPA, insurance broker, funded staffing, and
  independent reviewer evidence belong to M08 and do not block M04.

### #256: Synthetic booking/CRM rehearsal

- The existing session owns the rehearsal; the readiness packet and this matrix
  reference it but do not duplicate its runbook or claim its execution.
- Merged [PR #279](https://github.com/Jamula/Jamula-www-Website/pull/279) added
  the [offline verifier and synthetic fixture](m04-booking-rehearsal.md) for
  booking timing and conflicts, reschedule/cancel, CRM follow-up, structured
  export/re-import parity and subject-safe deletion. This does not verify a
  provider account, keyboard or assistive-technology behavior, mailbox
  delivery, backup purge or provider exit.
- `#193` remains blocked until `#256` supplies the dated sanitized evidence
  linked above, including the separately verified equal-service email fallback.

## 3. Actionable human and professional blockers

| Gate | Required actor and exact action | Evidence required before status can change |
| --- | --- | --- |
| `M04-G00` | **Cyrus:** verify M04's commercial equal-service direct-email fallback independently if M01 remains open. `#180` retains the separate M01 delivery and authorization evidence after `#181` and `#209` closed. | Commercially permitted mailbox/alias, applicable DMARC/delivery evidence and an equal-service round-trip pass; record an alternative approved commercial address separately if used. Do not publish `hello@jamula.net` without explicit owner approval. |
| `M04-G01` | **Cyrus:** approve candidates and bounded disposable-test scope, commercial licensing/seat disposition, dated quote, named data owner, staffing and default-off policy; select final vendors only after evidence review. | Candidate scope, spend ceiling, exact terms/plan, workload band, named owner, and exact-SHA candidate authorization; a separate final selection decision follows testing and professional disposition. No selection is recorded. |
| `M04-G02` | **Qualified privacy, commercial, and marketing counsel:** review candidate DPA/transfer, notice, messaging/recording, retention and vendor purge posture before disposable configuration; disposition final terms before activation. | Written disposition tied to exact artifact SHA, provider plan, jurisdictions, conditions and expiry; re-review if the plan, account, region or terms change. |
| `M04-G03` | **Designated Data/Experience Operator + Cyrus:** execute the approved disposable CRM/scheduling rehearsal under `#256`, plus qualification evidence required by `#186`. | Sanitized MFA, least privilege, default-off controls, export/re-import, purge, provider exit, WCAG 2.2 AA journeys and independently verified live equal-service fallback; do not treat the documentation or PR as execution. |
| `M04-G04`-`M04-G08` | **M08 only:** acquirer/QSA, payments counsel, CPA, broker, Payment Operator and Independent Reviewer. | `#187` / `#255` own these gates and their evidence. They do not block M04 and are not required for its approval row. The distinct M08 owner/readiness gate is [`M08-G09`](../payments/stripe-hosted-billing-runbook.md#61-owner-authorized-non-customer-production-readiness-check), not M04 `M04-G09`. |
| `M04-G09` | **Cyrus:** after M04 gates `M04-G00`–`M04-G03` and `#256`, execute the separately authorized non-customer production-readiness check and record the final M04 decision. | Exact final PR head and affected Git blob OIDs, conditions, expiry/re-review trigger, named operators, approved DPA/privacy/export-deletion artifacts and explicit live-activation scope in the [approval register](../decisions/approvals.md). This is not a payment approval. |

## 4. Safe current operating posture

Until the applicable M04 gates (`M04-G00` through `M04-G03`, `M04-G09` and
`#256` evidence) are recorded:

- keep `www/` static and free of CRM/booking scripts, iframes, custom middleware,
  or credential stores; the existing no-payment-code boundary is separate and
  remains unchanged;
- before M04 gates `M04-G00` through `M04-G03` and `#256` evidence are
  recorded, do not create or configure production CRM or scheduling accounts
  under this issue; after those gates are recorded, the separately Cyrus-authorized `M04-G09`
  configuration and readiness check may use only synthetic, non-customer data
  and must keep real customer data disabled;
- do not publish an M04 booking URL or ingest real client data;
- do not describe the M04 DPA, privacy or export/deletion runbooks as approved;
- do not rely on the current analytics-only `/privacy/` notice for Phase 2
  CRM/scheduling processing; and
- keep the issue and `M04` milestone open until the exact external evidence and
  human decisions exist.

M08 `#187` / `#255` own their separate payment activation, accounting approvals,
professional gates and `M08-G09`; none is an M04 prerequisite, and M04 does not
authorize or block M08 activation.

## 4.1 Dated official-source checkpoint (`2026-12-20 UTC`)

Read-only verification of the official pages below supplements, not replaces,
the December 12 shortlist. No account, DNS, or production mutation was made;
no vendor is selected and no control or commercial entitlement is claimed.

| Publisher and source | Official claim verified at this checkpoint | Boundary |
| --- | --- | --- |
| Microsoft Learn, [Manage the Bookings app in Microsoft Teams](https://learn.microsoft.com/en-us/microsoftteams/bookings-app-admin) (page updated `2026-05-27`) | Exchange mailbox must be in Exchange Online; Bookings must be enabled; all app users and staff participating in meetings need a Teams-meeting-capable license. Lists commercial Business Basic/Standard/Premium among supported plans and states SMS is now Teams Premium and default-on, with a disable control. | No verification of Jamula's commercial entitlement or tenant settings. The existing academic/nonprofit SKU observation remains a blocker; a commercial seat or explicit written Microsoft commercial-use confirmation is required. |
| Microsoft, [Microsoft 365 Business Basic](https://www.microsoft.com/en-us/microsoft-365/business/microsoft-365-business-basic) | US public list price `$7.00/user/month` paid yearly or `$8.40/user/month` monthly; advertises custom business email. | Public list price, not a Jamula quote, contract, entitlement or mailbox-delivery proof. Recheck at `2027-01-19 UTC` or on change. |
| Cal.com, [pricing](https://cal.com/pricing) | Individuals is free forever for one user, with unlimited links/calendars/meetings, conflict checking, cancellation, rescheduling and a `Requires confirmation` feature. | Vendor statement only; the mandatory commercial mailbox is separate and FIFO/conflict, accessibility and control effectiveness require disposable proof. Recheck at `2027-01-19 UTC` or on change. |
| Cal.com, [Terms of service](https://cal.com/terms) and [DPA](https://cal.com/dpa) (both effective `2026-11-01`, versions `2.0` / `2.3`) | Terms allow internal business use subject to plan limits; DPA applies to every account/plan and distinguishes Cal.com's independent controller data from customer data processed as processor. | Counsel must disposition exact terms, region/transfer and retained-data carve-outs; no live account, DPA acceptance or production selection. Recheck at `2027-03-20 UTC` or on change. |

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
