# Jamula Website Documentation

This index separates the current website from the historical platform-evaluation
package. The research, legal, cost, security, and roadmap materials below are
dated planning records, not evidence that a control, vendor, phase, professional
review, or public claim is current or approved. Check each artifact's status and
source date before relying on it.

The [product roadmap](roadmap/product-roadmap.md) describes the visitor, prospect and client outcomes and the boundary between delivered, active and future work. The [current delivery roadmap](roadmap/current-roadmap.md) is the authoritative active issue map, dependency sequence, and release-gate ledger across `M01`–`M10`; GitHub holds live issue state and M02/M05 are closed. The [current architecture and trust boundaries](architecture/current-architecture.md) distinguishes live `v0.1.0` production and implemented repository components on `main` (`4b82e4d`, `2026-12-11 UTC`) from undeployed, client-hosted, or human-gated external boundaries.

## Architecture & milestone topology

```mermaid
flowchart LR
  subgraph M02["M02 — .NET 11 & 14-Component 95%/90% Gate (Closed)"]
    NET11[".NET 11 Governance, Monitor & MBR<br/>scripts/{validation,monitor,mbr}"]
    COV["Asymmetric Cobertura Gate<br/>14 Components >=95% Line / >=90% Branch"]
    NET11 --> COV
  end

  subgraph M01["M01 — Public Website & Buyer Trust (v0.1.0 Live)"]
    MAN["publication-manifest.json (#207 Closed)"]
    WEB["Astro 7 Static Site (www/)<br/>Woven Plane · /tech/ · /llms.txt"]
    SWA["Two Free Azure Static Web Apps (West US 2)<br/>LIVE v0.1.0 across jamula.net + jamula.com<br/>(>80h Green Monitor · M01: #180/#181/#209/#254 Open)"]
    MAN --> WEB
    WEB -->|"Authorized workflow_dispatch (material | fix | rollback)"| SWA
  end

  subgraph M03["M03 — Caller-Brings-LLM MCP & OTel (#120 Open)"]
    MCP["JamulaMcp (.NET 11, 127.0.0.1)<br/>McpGuardrails + Probe + Content-Free OTel<br/>($0 server inference · Public host blocked #120)"]
    MAN --> MCP
  end

  subgraph M04_M05["M04–M05 — Booking/CRM & Client IP"]
    OPS["M04: Prospects book and Jamula follows up<br/>M365 Bookings · CRM (#186/#193/#256 Open)"]
    ACC["M05: 7-Project .NET 11 Aspire + Bicep<br/>Single-Tenant VNet/KV/Entra + Cited RAG (100% Closed)"]
  end

  M06["M06 — Reliable releases and component maintenance<br/>#244/#245/#257/#258"]
  M07["M07 — Shareable Jamula short links<br/>#249/#253 · independent manual Cloudflare deployment"]
  M08["M08 — Clients receive and pay hosted invoices<br/>#187/#255 · independent payment gates and rehearsal"]
  M09["M09 — Google discoverability<br/>#94 · independent Search Console evidence"]
  M10["M10 — Consent-safe inquiry measurement<br/>#95 · independent GA4 account and activation evidence"]
```

## Current project state

- The repository contains a static Astro site under `www/` implementing the
  [Woven Plane design system](../DESIGN.md), build-time [`/tech/`](../www/src/pages/tech/index.astro)
  Astro Content Collections, and static [`/llms.txt`](../www/src/pages/llms.txt.ts) /
  [`/llms-full.txt`](../www/src/pages/llms-full.txt.ts) indexes governed by the
  owner-approved [`www/src/content/publication-manifest.json`](../www/src/content/publication-manifest.json),
  plus `.NET 11` governance, monitoring (including `JamulaMonitor --audit-readiness`),
  MBR, and loopback read-only MCP tooling under `scripts/`, the offline-verified
  `7`-project client-deployable `.NET 11` Aspire RAG accelerator under [`accelerator/`](../accelerator/),
  and native ESM CI verifiers under `.github/scripts/*.mjs` (pinned by root [`global.json`](../global.json),
  [`Directory.Build.props`](../Directory.Build.props), and [`Jamula.slnx`](../Jamula.slnx));
  local development and release commands are in the root [README](../README.md).
- Inaugural production release [v0.1.0](https://github.com/Jamula/Jamula-www-Website/releases/tag/v0.1.0)
  (`e753976bed605d3a59a1d971a57ff6f678e43a37`, workflow run [#47732869212](https://github.com/Jamula/Jamula-www-Website/actions/runs/47732869212))
  is live across all four HTTPS origins (`jamula.net`, `www.jamula.net`,
  `jamula.com`, and `www.jamula.com`) with `>80` elapsed hours of passing
  `uptime-apex-monitor.yml` runs (`10` consecutive passes, `0` failures;
  `#182`, `#183`, and `#204` closed; scheduled cron throttling caveats recorded
  in [`production-readiness.md`](operations/production-readiness.md)).
  The production deployment workflow
  ([`.github/workflows/azure-static-web-apps.yml`](../.github/workflows/azure-static-web-apps.yml))
  builds from protected `main` and deploys only via authorized manual
  `workflow_dispatch` (`change_type`: `material`, `fix`, or `rollback`), while
  isolated PR previews deploy to `https://victorious-ocean-0d4abea1e-<pr>.westus2.3.azurestaticapps.net`
  (`#205` and `#206` closed via PRs [#224](https://github.com/Jamula/Jamula-www-Website/pull/224)
  and [#225](https://github.com/Jamula/Jamula-www-Website/pull/225)).
- The approved hosting configuration uses two Free Azure Static Web Apps in
  West US 2 (`swa-jamula-web-prod` and `swa-jamula-com-prod`). The site must
  incur zero incremental paid operating-service spend; existing domain renewals
  and CI allowances are separate. Free-tier quotas and absence of an SLA remain
  constraints, not guarantees.
- On `main` and live `v0.1.0`, the homepage ([`www/src/pages/index.astro`](../www/src/pages/index.astro))
  renders the baseline capability narrative, `Organization` structured data, and
  an accessible `mailto:spam@jamula.net` inquiry link with plain-text fallback
  (Exchange Online mailbox/alias provisioning and `_dmarc` TXT remediation tracked
  in [`production-readiness.md`](operations/production-readiness.md) under `#209`
  and `#181`), alongside [`/tech/`](../www/src/pages/tech/index.astro) technical
  notes, a scoped analytics privacy notice at [`/privacy/`](../www/src/pages/privacy.astro),
  and consent-gated GA4 controls (`#95` open).
- Work across ten independent product-outcome milestones (live issue state is in GitHub):
  - `M01 - Visitors understand Jamula and can reach us` (`4` open: `#180`, `#181`, `#209`, `#254`; `5` closed)
  - `M02 - Reliable delivery with enforced quality gates` (closed: `8` issues)
  - `M03 - AI clients can use approved Jamula knowledge safely` (`1` open: `#120`; `5` closed)
  - `M04 - Prospects can book and Jamula can follow up` (`3` open: `#186`, `#193`, `#256`)
  - `M05 - Reusable client-owned AI retrieval accelerator` (closed: `3` issues)
  - `M06 - Reliable releases and component maintenance` (`#244`, `#245`, `#257`, `#258`)
  - `M07 - Shareable Jamula-owned short links` (`2` open: `#249`, `#253`)
  - `M08 - Clients can receive and pay hosted invoices` (`2` open: `#187`, `#255`)
  - `M09 - Visitors can discover Jamula through Google` (`1` open: `#94`)
  - `M10 - Inquiry intent is measurable with consent` (`1` open: `#95`)
  - Bespoke multi-process internal `/admin` and `/finance` CMS issues (`#111`–`#114`,
    `#117`–`#118`) were retired as negative-ROI in favor of static Astro Content
    Collections, caller-brings-LLM MCP, and the client-hosted `.NET 11` Aspire
    accelerator.
- Platform-evaluation PR [#10](https://github.com/Jamula/Jamula-www-Website/pull/10)
  and bootstrap PR [#2](https://github.com/Jamula/Jamula-www-Website/pull/2)
  are merged. Their historical drafts, review findings, and approval records
  remain part of the archive; they are not current open PRs or work instructions.
- A Blazor-based site with build-time HTML articles has been discussed as a
  future direction. Astro remains the current implementation; no Blazor
  migration or prototype is authorized by the proposal.

## Current implementation and operating guidance

<a id="integration-and-governance"></a>

- [Current delivery roadmap](roadmap/current-roadmap.md) —
  authoritative `M01`–`M10` ledger (M02 and M05 closed),
  `main` (`4b82e4d`, `2026-12-11 UTC`) & live `v0.1.0`
  implementation evidence, and `#208` reference-audit disposition
- [Product roadmap](roadmap/product-roadmap.md) — shipped, active and future
  visitor/prospect/client outcomes, with explicit exclusions and owner gates
- [Current architecture and trust boundaries](architecture/current-architecture.md) —
  live `v0.1.0` hosting, publication-manifest, dual-SWA release/exact-rollback,
  and client-owned M05 `.NET 11` Aspire trust-boundary diagrams
- [Two Static Web Apps: domain and deployment boundary](architecture/two-free-static-apps.md)
- [M01.99 release-gate status matrix](operations/m01-release-gate-status.md),
  [M01 preflight, buyer-trust packet, and GA4 worksheet](operations/m01-preflight-and-buyer-trust.md),
  [dual-site release recovery and exact-artifact rollback](operations/dual-site-release-recovery.md),
  [SWA preview isolation and cleanup](operations/swa-preview-isolation-and-cleanup.md),
  and [production readiness evidence](operations/production-readiness.md) —
  live `v0.1.0` verification, `.westus2.3` preview isolation, exact-artifact
  `change_type=rollback`, and `#209`/`#180` acceptance runbooks (`#182`, `#183`, `#204`, `#205`, `#206` closed)
- [M03 exact-artifact acceptance matrix](operations/m03-acceptance-matrix.md) and
  [MCP telemetry, quotas, kill-switch, and transport runbook](operations/mcp-telemetry-runbook.md) —
  loopback `127.0.0.1` `JamulaMcp` guardrails, hosting-boundary probe,
  content-suppressed OTel inventory, and [`publication-manifest.json`](../www/src/content/publication-manifest.json)
  withdrawal rules (`#108`, `#115`, `#116`, `#119`, `#207` closed; `#120` open)
- [Client-deployable `.NET 11` Aspire RAG accelerator](../accelerator/README.md),
  [deployment playbook](../accelerator/DEPLOYMENT_PLAYBOOK.md), and
  [M05.99 release readiness dossier](../accelerator/RELEASE_READINESS.md) —
  offline-verified single-tenant reference topology, compiled Bicep/ARM security
  invariants, and `RAI-CARD-M05-CUSTOMER-AI-V1` evaluation (`M05` `100%` closed: `#189`, `#188`, `#194`)
- [Platform portability and exit contract](architecture/platform-portability.md) —
  research fixture only; not a current infrastructure inventory
- [Acceptance journeys](experience/acceptance-journeys.md) and
  [accessibility, SEO, and performance requirements](experience/accessibility-seo-performance.md) —
  proposed requirements and test plans, not proof of passing results
- [Security and quality strategy](security/quality-strategy.md) —
  proposed controls and future tests
- [Side-quest feasibility assessment](architecture/side-quests-feasibility.md) —
  dated hosting, identity, inference, and local-routing evidence; not a platform approval
- [Side-quest component release contract](architecture/side-quest-release-contract.md) —
  proposal-only artifact identity, independent releases, collective manifests, and recovery
- [Side-quest quality baseline](security/side-quests-quality-baseline.md) —
  measured existing test/coverage evidence and unmeasured release gates
- [Side-quest operations review](operations/side-quest-operations-review.md) —
  monthly evidence review using the existing MBR, with data-quality and privacy rules
- [M04 exact-issue acceptance matrix](operations/m04-acceptance-matrix.md) and
  [turnkey operations readiness](operations/m04-turnkey-readiness.md) —
  repository preparation evidence, the `#193` human/professional blocker
  register, and dated vendor/runbook detail; not a provider selection,
  operational approval, or authority to activate live flows
- [Stripe hosted billing qualification and activation runbook](payments/stripe-hosted-billing-runbook.md) —
  issue #187's no-code Stripe-hosted configuration baseline, direct QuickBooks
  Connector transport boundary, disposable rehearsal, and zero-PAN reconciliation
  evidence gates; no live account or payment is authorized
- [Public claims register](content/public-claims-register.md) —
  distinguishes baseline factual, inquiry, and scoped privacy copy in `main`
  source from candidate claims still awaiting formal register verification and
  owner approval
- [License and provenance inventory](legal/license-inventory.md) and
  [repository license scope](../LICENSE_SCOPE.md)

## Historical evaluation and planning documents

<a id="pr-2-synthesis"></a>
<a id="child-research"></a>
<a id="proposed-adrs"></a>

The evaluation work package was merged in August 2026. Its exact source dates
and proposal statuses remain in each document. The prior Jamula.com-to-Jamula.net
redirect assumption is superseded by the direct-serving policy in
[Two Static Web Apps](architecture/two-free-static-apps.md). Do not use the
historical redirect as a current requirement.

| Area | Documents |
|---|---|
| Planning and requirements | [Evaluation plan](planning/evaluation-plan.md), [business and product requirements](requirements/business-product-requirements.md), [work ownership](planning/work-ownership.md), [phase gates](roadmap/phase-gates.md), [implementation backlog](roadmap/implementation-backlog.md), [ownership matrix](roadmap/ownership-matrix.md) |
| Architecture and decisions | [Customer platform](architecture/customer-platform.md), [decision framework](architecture/decision-framework.md), [recommendation](architecture/recommendation.md), [decision index](decisions/README.md), [ADR-001](decisions/adr-001-rendering-and-content.md), [ADR-002](decisions/adr-002-hosting-dns-email-cicd.md), [ADR-003](decisions/adr-003-customer-platform-phases.md), [ADR-004](decisions/adr-004-privacy-security-reliability.md), [ADR-005](decisions/adr-005-cost-portability-and-lock-in.md), [ADR-006](decisions/adr-006-repository-content-and-legal-gates.md), [approval register](decisions/approvals.md) |
| Content and company | [Operating principles](company/operating-principles.md), [public values draft](company/public-values-draft.md), [content strategy](content/content-strategy.md), [editorial workflow](content/editorial-workflow.md), [multimedia and social plan](content/multimedia-social-plan.md), [founder profile draft](content/founder-profile-draft.md), [founder source register](content/founder-source-register.md), [homepage copy draft](content/homepage-copy-draft.md) |
| Experience | [Experience requirements](experience/experience-requirements.md), [acceptance journeys](experience/acceptance-journeys.md), [accessibility, SEO, and performance](experience/accessibility-seo-performance.md) |
| Customer platform and privacy | [Customer-platform options](research/customer-platform-options.md), [customer-platform source register](research/customer-platform-source-register.md), [data inventory](privacy/data-inventory.md), [data lifecycle](privacy/data-lifecycle.md), [connector index](spikes/connectors/README.md), [OneDrive](spikes/connectors/onedrive.md), [Google Drive](spikes/connectors/google-drive.md), [Box](spikes/connectors/box.md), [payments evaluation](payments/phase-4-evaluation.md) |
| Security and recovery | [Threat model](security/threat-model.md), [control/test matrix](security/control-test-matrix.md), [incident detection and response](security/incident-detection-response.md), [backup and recovery](security/backup-recovery.md), [supply chain](security/supply-chain.md), [quality strategy](security/quality-strategy.md) |
| Platform and cost research | [Platform options](research/platform-options.md), [platform source register](research/platform-source-register.md), [cost model](cost/cost-model.md), [reference workloads](cost/reference-workloads.md), [portability](architecture/platform-portability.md) |
| Legal issue spotting | [Jurisdiction matrix](legal/jurisdiction-matrix.md), [compliance checklist](legal/compliance-checklist.md), [legal-page requirements](legal/legal-pages-requirements.md), [content/IP review](legal/content-ip-review.md), [phase review gates](legal/phase-review-gates.md), [professional review register](legal/professional-review-register.md), [license inventory](legal/license-inventory.md) |
<a id="shared-registers"></a>
<a id="independent-reviews"></a>

| Review and provenance | [Artifact manifest](artifacts-manifest.md), [Fact Checker report](reviews/fact-check-report.md), [Responsible AI review](reviews/rai-review.md), [adversarial review](reviews/adversarial-review.md) |

## Freshness and approval limits

<a id="core-governance"></a>

The historical evaluation research and source registers have evidence cut-offs
in August 2026; later operational documents state their own evidence dates.
Vendor prices, quotas, legal requirements, and public-source claims can change;
those records are not live quotes or current legal advice. Verify the primary
source again before relying on a time-sensitive claim. No source date, issue
closure, review verdict, or merged documentation PR by itself approves a public
claim, professional conclusion, migration, production action, or future
product phase.

`artifacts-manifest.md`, `planning/work-ownership.md`, and
`decisions/approvals.md` retain the August evaluation package's authorship,
review, and lifecycle history. Their historical status fields are not a live
work ledger. GitHub issues are the current durable follow-up ledger.
