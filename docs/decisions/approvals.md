# Approval Register

## Scope and freshness

This register records the August 2026 platform-evaluation work package plus
current gate entries explicitly added below. Historical pending entries and
lifecycle steps remain a snapshot; PR #10 has since merged. The current
implementation and follow-up issues are summarized in the
[documentation index](../README.md).

## Current M01.99 release-gate snapshot (2026-12-12 UTC)

**Current scope reconciliation (`2026-12-19 UTC`):** M01 `#180` depends on `#181`, `#209` and `#254` (manual visitor journey); `#94` moved to independent M09 and `#95` to independent M10. Neither blocks buyer-contact completion. The historical combined table below is retained as an evidence snapshot; it is not current milestone dependency or analytics approval.

[#180](https://github.com/Jamula/Jamula-www-Website/issues/180) remains open.
The published `v0.1.0` release at `e753976bed605d3a59a1d971a57ff6f678e43a37`
and its successful four-origin deployment are lifecycle and live-service
evidence, not Cyrus's exact-SHA approval or production release authorization.
No exact-SHA approval or separate release authorization is recorded in this
section.

| Gate                                                    | Required approver                                      | Recorded outcome                   | Remaining requirement                                                                                                                                                           |
| ------------------------------------------------------- | ------------------------------------------------------ | ---------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `M01.99` final candidate head                           | Cyrus Jamula                                           | **Pending; not approved here**     | Required checks, independent review, the in-scope `M01` PR-head inventory, and an explicit full-SHA approval after the candidate is stable                                      |
| Production `workflow_dispatch` authorization            | Cyrus Jamula                                           | **Pending; not approved here**     | Separate explicit authorization for the exact final `main` release candidate after all applicable gates are satisfied                                                           |
| `#94`, `#95`, `#181`, and `#209` owner/account evidence | Named issue owner / administrator / qualified reviewer | **Open; not recorded as complete** | Dated Search Console, GA4, mailbox/DMARC/delivery, claims, and counsel evidence identified in the [M01.99 release-gate status matrix](../operations/m01-release-gate-status.md) |

Any new commit invalidates an exact-SHA approval. Recording a future approval
must identify the full commit SHA, the approving owner, the decision scope
(merge, release, analytics activation, or other), the UTC date, and the evidence
reviewed; one scope must not be inferred from another.

## Canonical identifier rule

After commit, an artifact approval must record:

1. the artifact's Git blob OID resolved from the exact PR head, for example
   `git rev-parse <full-PR-head-SHA>:docs/path.md`; and
2. the full PR head commit SHA.

Git's configured repository object format controls OID length. A changed artifact
has a new blob OID; any new commit creates a new PR head and invalidates an
approval tied to the prior head.

Raw filesystem SHA-256 is not canonical because Git checkout conversion can
produce CRLF or LF bytes for the same committed blob. The historical evaluation
plan value
`DCBAB8BC95E5DEEA46ADF3C0C2D869D3523F99CBEB4D1F60712768F1BD429748`
was calculated from a **CRLF byte representation**. The current LF checkout has a
different raw SHA-256. The CRLF value is retained only as a legacy audit note; it
is not portable artifact proof and must not approve this evaluation work package.

## Current M04.99 gate entry

**Current scope reconciliation (`2026-12-20 UTC`):** M04 `#193` gates CRM/scheduling `#186` and synthetic rehearsal `#256`; hosted invoicing `#187` and rehearsal `#255` are independent M08 and retain their own CPA/counsel/acquirer-QSA/broker/owner gates. M04 does not require M01 milestone completion when it has an independently verified equal-service commercial email fallback. The historical combined snapshot below does not add payment gates to M04.

The [M04 acceptance matrix](../operations/m04-acceptance-matrix.md) records the
repository preparation state for `#193`; it does not approve or close the gate.

| Gate | Required approver(s) | Exact artifact / provenance | Current outcome | Blocking condition and required record | Checked |
| --- | --- | --- | --- | --- | --- |
| `M04.99` CRM and scheduling readiness (`#193`) | Cyrus Jamula, after applicable qualified privacy/commercial/marketing counsel, named data/experience operator and independent review of `#256` evidence | Full final PR head SHA and affected Git blob OIDs **pending**; governing artifact set is identified in the M04 acceptance matrix | **BLOCKED - no approval recorded** | `#186` and `#256` remain open. Record selected CRM/scheduler vendors/accounts, completed DPA/privacy-notice and export/deletion runbook approvals, M04 `M04-G00`–`M04-G03` evidence (including independently verified commercial email fallback), a separately authorized non-customer production-readiness check, operator/staffing roster, conditions, expiry/re-review trigger and explicit activation scope. M08 gates are separate; M01 milestone completion is not required. A repository merge or passing test is not approval. | `2026-12-20 UTC` |

## Current M08 hosted-payment gate entry

[#187](https://github.com/Jamula/Jamula-www-Website/issues/187) is independent
of M04 `#193` and M01 milestone completion. The
[Stripe runbook](../payments/stripe-hosted-billing-runbook.md#11-current-187-acceptance-checkpoint-2026-12-21-utc)
records the repository checkpoint and exact external blockers; it is not
vendor selection or an approval. `#255` owns the synthetic hosted-payment
rehearsal and does not duplicate this gate.

| Gate | Required approver(s) | Exact artifact / provenance | Current outcome | Blocking condition and required record | Checked |
| --- | --- | --- | --- | --- | --- |
| M08 hosted-payment qualification (`#187`) | Cyrus; active Washington/multistate CPA; qualified payments/consumer/privacy counsel; acquirer/payment brands or QSA; Washington-licensed commercial broker when applicable | Governing artifact SHAs and restricted account/quote/DPA evidence **pending** | **BLOCKED - no selection or professional approval recorded** | Named hosted provider and exact accounting/bank path, dated Jamula quote, DPA/privacy terms, operator/independent reviewer, funded 24x7 coverage and applicable written professional dispositions remain external. | `2026-12-21 UTC` |
| `M08-G09` non-customer production readiness and live activation (`#187`; historical alias `M04-G09`) | Cyrus, separately for readiness and activation; authorized operator and independent reviewer | Full final PR head and affected Git blob OIDs **pending**; `#255` evidence reference **pending** | **BLOCKED - no readiness or activation approval recorded** | After applicable gates and independent `#255` evidence, separately authorize a synthetic non-customer check of the exact selected production configuration (no live funds); record results and blockers, then separately record exact-SHA live activation approval, conditions, expiry and re-review trigger. The M04 `M04-G09` gate is CRM/scheduling only. Merge, sandbox and offline verifier evidence are not approval. | `2026-12-21 UTC` |

## Historical approval snapshot

The reviewed incorporation commit
`d02a2448a5438fb0e895c4c46166fe39c79ccb86` and merged PR
[#10](https://github.com/Jamula/Jamula-www-Website/pull/10) are lifecycle
evidence, not approval. PR #2 is also merged. The rows below preserve the
evaluation package's SHA-bound approval state at the time; they do not
supersede later implementation records or establish current DNS, deployment,
public-claim, legal, or professional status.

| Gate | Required approver | Canonical artifact blob OID / PR head | Outcome at snapshot | Conditions / residual action at snapshot | Recorded |
|---|---|---|---|---|---|
| Evaluation-plan historical baseline | Cyrus Jamula | Git blob OID and relevant committed head not yet recorded here; legacy CRLF SHA-256 above | Historical execution approval only; **not evaluation work-package approval** | Record canonical Git identifiers if the baseline must be cited for this work package | 2026-08-25 legacy record |
| Issue DAG, original ownership and Cycle 2 lockouts | Cyrus Jamula | `docs/planning/work-ownership.md` blob OID **pending** / exact final PR head **pending** | Pending at snapshot; lockouts and N-11 reconciliation preserved; lifecycle evidence recorded | At snapshot, #4-#9 were closed after comments and #3 remained open while PR #10 was draft; ledger validation and identifiers were pending | 2026-08-25 lifecycle update |
| Child artifact incorporation/remediation | Cyrus Jamula | reviewed incorporation commit `d02a2448a5438fb0e895c4c46166fe39c79ccb86`; per-artifact blob OIDs and exact final PR head **pending** | All six child workstreams incorporated; comments and explicit completed closures recorded; approval pending at snapshot | Draft PR #10 was evidence only; the Responsible AI review's Green verdict applied only to its fingerprinted revision, and material changes reopened affected findings | 2026-08-25 |
| `RWL-2026-08-25.3` workload dictionary | Cyrus Jamula | `docs/cost/reference-workloads.md` blob OID **pending** / PR head **pending** | Proposed / pending | Approve exact version, quantities, labor basis and change control; professional/coverage quotes remain separate | - |
| Bounded symmetric evidence cycle / **no platform selected** | Cyrus Jamula | framework/recommendation/fixture blob OIDs **pending** / PR head **pending** | Proposed / pending; all options unscored | Freeze exact fixtures, plans, quotes, RWL .3, hard gates, deductions, threshold, risk ceiling and raw-evidence protocol before running | - |
| Platform/vendor selection | Cyrus Jamula | No decision artifact | **No selection / no approval** | Symmetric evidence cycle, required reviews, professional gates and separate later decision SHA | - |
| ADR-001 through ADR-006 | Cyrus Jamula | individual ADR blob OIDs **pending** / PR head **pending** | Proposed / pending; **none accepted** | Final independent/domain/professional reviews; no scoring result can waive a gate | - |
| Phase gates, roadmap and implementation ownership | Cyrus Jamula | roadmap blob OIDs **pending** / PR head **pending** | Proposed / pending; Responsible AI reviewer Green for fingerprinted revision | No implementation issue/work authorized; canonical identifiers and Cyrus approval pending | - |
| Fact Checker remediation disposition | Eligible independent re-reviewer + Cyrus | changed-artifact blob OIDs **pending** / PR head **pending** | Original/intermediate Revise history preserved; terminal FCR-018 verdict **CLEAR: 0 unresolved content / 0 unresolved ledger / 0 new findings** | FCR-018 and remaining N-11 owner-provenance defect resolved; canonical identifiers/Cyrus approval remain pending | 2026-08-25 terminal FCR-018 verification |
| Responsible AI/content-safety disposition | Responsible AI reviewer + Cyrus | fingerprinted working-tree SHA-256 values recorded in `rai-review.md`; canonical blob OIDs **pending** / PR head **pending** | Original Red preserved; remediation re-review **GREEN: 4 resolved / 0 unresolved** | Green applies only to fingerprinted files; material change reopens affected finding; Cyrus/professional approvals pending | 2026-08-25 re-review |
| Adversarial F/N/R disposition | Independent adversarial reviewer + Cyrus | remediation ledger and changed-artifact blob OIDs **pending** / PR head **pending** | Original Reject and intermediate Revise history preserved; independent FCR-018 recheck **CLEAR: 0 unresolved content / 0 unresolved ledger / 0 new findings** | FCR-018 and remaining N-11 owner-provenance defect resolved; canonical identifiers/Cyrus approval remain pending | 2026-08-25 independent FCR-018 recheck |
| Founder wording and public claims | Cyrus Jamula | exact approved content/register blob OIDs **pending** / PR head **pending** | Pending / no wording approved | Founder facts remain absent; Fact Checker, Legal researcher, Responsible AI reviewer and applicable rights/professional review | - |
| Legal pages and professional gates | Named qualified professionals + Cyrus | approved text/opinion blob OIDs or controlled records **pending** / PR head **pending** | Pending professional review | Requirements are not legal drafts; AI cannot close counsel/CPA/acquirer-QSA/broker/accessibility gates | - |
| Draft PR #10 candidate final head | Cyrus Jamula | Reviewed incorporation commit `d02a2448a5438fb0e895c4c46166fe39c79ccb86`; exact final PR head **pending** | PR #10 was open as a draft to `main` at the recorded snapshot; it later merged | Validate ledger edits and report their exact SHA-bound identifiers; do not treat the old pending state as current | 2026-08-25 lifecycle evidence |
| PR #10 merge/deployment | Cyrus Jamula | Final approved PR head **pending** | At snapshot, merge/deployment remained pending; PR #10 later merged | Required checks, professional gates and Cyrus approval applied to that delivery; merge alone did not authorize production deployment | - |

## Historical lifecycle snapshot (2026-08-25; not current instructions)

The steps below preserve the workflow state and intended actions recorded at
that date. PR #10 has since merged; these are not instructions to resume that
workflow or evidence of current approval.

1. **Complete at snapshot:** freeze the reviewed domain tree in commit
   `d02a2448a5438fb0e895c4c46166fe39c79ccb86`; open draft PR #10 to `main`;
   comment on #4-#9 with the commit and PR; explicitly close those children.
2. **Pending at snapshot:** validate the ledger-only edits, then commit and push
   them. The next ledger-only commit would become the candidate final head only
   after validation and push; d02a244 was not to be labeled the final PR head.
3. **Pending at snapshot:** verify PR #10's exact head, draft state, and `main`
   base.
4. **Pending at snapshot:** resolve the four changed ledger artifacts' canonical
   Git blob OIDs from that exact head. Their OIDs could not be recorded before
   the commit existed.
5. **Pending at snapshot:** record/report the exact full candidate-final-head
   SHA externally for Cyrus. The prescribed disposition was to keep #3 open and
   PR #10 in draft and not merge at that time.
6. Every decision and professional gate remained pending until Cyrus explicitly
   approved that exact full SHA; approval was not to carry forward by filename
   or prose similarity.
