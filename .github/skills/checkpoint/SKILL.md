---
name: checkpoint
description: Run an evidence-based project checkpoint or deep retrospective. Use when asked to reassess remaining work, reconcile docs and GitHub milestones/issues, triage package, security or quality findings, or repair failing CI across this project.
---

# Project checkpoint

Own the checkpoint from evidence collection through verified follow-through. A checkpoint is not a status-only report: make in-scope, reversible fixes and reconcile stale records without asking the owner to do work the agent can verify. Honor review-only requests without writes. Neither this skill nor old approvals authorize new scope, privileged operations, or a release.

## 1. Establish the baseline

- Read the current organization Copilot instructions that are available, the repository and applicable path instructions, `CONTRIBUTING.md`, and the product roadmap, phase gates, ownership and approval records. Apply them to the checkpoint plan and handoffs; do not rewrite or override instructions or approval rules to make a task pass. If organization guidance is unavailable, state that limit; resolve material conflicts before proceeding with the affected action.
- Record the review window, repository, protected-branch SHA, and last checkpoint if one exists. Compare past commitments against intervening changes, current deployment identity when relevant, and the live GitHub ledger. Keep observed time, event/report time, and exact artifact identity distinct.
- Inventory all in-scope milestones, issues, and open PRs with pagination; include closed records when checking dependencies, prior decisions, or suspected stale closures. Read relevant comments, linked PRs, checks, and acceptance evidence. Check live sessions and recent handoffs before assigning work; reuse their owners, do not duplicate their branches or PRs, and parallelize only independent work. Coordinate competing integrations when exact-head checks would otherwise go stale.

## 2. Reassess the work and reconcile the records

- Map each active outcome to its acceptance criteria, release or account evidence, owner, dependencies, and next action. Use `complete`, `partial`, or `blocked` for delivery, and keep `deferred` distinct from `complete`. Separate implementation, independent review, owner acceptance, live operation, and account evidence. A passing test, merged PR, reported account change, or queued external request is evidence only for what it actually establishes.
- Verify what you can first: public read-only checks, authorized account reads limited to the relevant properties, existing receipts, isolated tests, or sanitized fixtures. Distinguish an owner report from independent verification and a fixture from live behavior. Fix issues the evidence supports, including a false verifier failure, without relaxing a valid acceptance rule. Recheck evidence that may have changed before escalating.
- For a remaining blocker, record the unmet criterion, evidence, and minimum next action and owner. Classify it as implementation, external evidence, product/permission decision, or external execution. Ask once with concrete choices and a recommendation only when access, authority, independent review, or a genuine product decision is needed. Continue unrelated work. Do not ask for credentials, raw private exports, or evidence you can obtain through an already authorized path.
- Review current docs across the affected scope and update every stale statement, checklist, or cross-reference that the evidence supports. Preserve historical snapshots, approved decisions, and unrelated content. Use GitHub as the live work ledger and the relevant docs for durable rationale, requirements, and procedures.
- Reconcile issue descriptions, state, links, and milestone membership using current accepted scope and evidence. Close completed issues and milestones only when their exit criteria are verified and closure is authorized. Use **Not planned** for authorized deferrals, with rationale and a revisit trigger. Do not invent dates, assignments, priority changes, deferrals, or scope decisions; propose unsupported changes instead. Do not let a linked PR stand in for a child outcome or close an issue via a PR that only supports it.

## 3. Triage packages, security, and quality

- Review available dependency advisories, open update PRs, direct and transitive lockfile resolutions, quality gates, and recent regressions. Confirm advisory applicability and compatible supported remediation against the current graph and official sources. Separate an ordinary update from an actionable security or quality issue; do not treat an upstream proposal as a published fix or force an incompatible override to clear an alert.
- Match findings to existing alerts, issues, PRs, and owners before creating anything. Update existing records or create the smallest outcome-specific issue with evidence, affected scope, impact, proposed action, dependencies, and observable acceptance criteria. Link related or parent work, apply the appropriate milestone and template, and use private reporting for sensitive findings as directed by `SECURITY.md`. Keep work defensive; do not develop exploits or offensive automation.
- Fix bounded, authorized remediation and verify the resulting dependency graph and behavior. After integration, confirm the applicable live alert state before claiming resolution. If a compatible fix is unavailable, record the constraint, owner, interim mitigation, and recheck trigger; never dismiss an alert just to close the checkpoint.

## 4. Repair failing CI

- Read the failed job and logs on the latest relevant SHA; distinguish change regressions, baseline failures, runner/service failures, and required human gates. Inspect the owning PR, existing fixes, and repository validation commands before editing. Rerun only when logs support a transient failure or after a meaningful fix.
- Fix the root cause with targeted regressions and the smallest applicable test, lint, build, and governance checks. Delegate fixes to the existing PR owner rather than editing their branch. Report baseline or infrastructure failures separately and track them with an owner when they cannot be fixed in scope. Never silence failures, weaken assertions or coverage, disable protections, or bypass required review.
- Verify the exact remote head and required checks for published fixes. Treat a changed head as a new candidate and refresh the applicable checks and reviews before seeking exact-SHA approval. Keep isolated PR validation separate from production dispatch or activation; DNS, account writes, live sends, and other external changes need their own authority.

## 5. Retrospective and handoff

- Compare expected and actual outcomes using dated evidence. Trace consequential misses and successes from the original decision through the observed result. Distinguish root cause from symptoms and list unknowns or alternative explanations; look for repeated review churn, duplicate ownership, stale evidence, false positives, and avoidable owner asks.
- Identify what to keep, change, and stop. Turn the most useful improvements into specific actions with an owner, evidence, a success measure, and a review trigger. Check whether prior retrospective actions actually worked. Update the appropriate docs or issue when authorized; use native Memory only for durable, verified facts or clearly scoped preferences, not transient checkpoint status.
- Read back changes to GitHub and any externally observable outcomes before reporting success. Hand off a concise summary of completed work, exact evidence, changed docs/issues/milestones, remaining blockers, and recommended priority or sequencing changes. Separate parallel agent work from independent review and external gates. If a schedule is requested, label assumptions and do not estimate unknown approval, upstream, or reporting delays as committed dates.
