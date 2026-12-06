# Production Readiness and Operational Acceptance Evidence

**Status:** Operational readiness framework and acceptance checklist for [#209](https://github.com/Jamula/Jamula-www-Website/issues/209) (related: [#180](https://github.com/Jamula/Jamula-www-Website/issues/180), [#183](https://github.com/Jamula/Jamula-www-Website/issues/183), [#204](https://github.com/Jamula/Jamula-www-Website/issues/204), [#94](https://github.com/Jamula/Jamula-www-Website/issues/94), [#95](https://github.com/Jamula/Jamula-www-Website/issues/95)).
**Authority boundary:** Passing CI does not establish live production availability, and Free-tier Azure Static Web Apps carry **no uptime SLA**. No production dispatch, spending, or analytics activation is authorized by this document.

## Operational targets and incident response contract

| Control | Target / definition | Measurement & limitation |
| --- | --- | --- |
| Monitor freshness | `uptime-apex-monitor.yml` runs every 15 minutes (`*/15 * * * *`) on `main`; runs are stale if no completed run occurs within 30 minutes. | GitHub Actions scheduled cron can experience platform jitter; treat >30 min gap as degraded visibility, not confirmed uptime. |
| Incident response owner | Cyrus Jamula (primary owner); designated alternate recorded in private operator notes. | Single-operator Phase 1 staffing; no 24x7 on-call SLA implied. |
| Escalation & acknowledgement target | Scheduled failure opens or reuses the single bot outage issue (`Scheduled hostname monitor failure`, marker `<!-- jamula-uptime-monitor-alert -->`). Target acknowledgement: <= 4 business hours (<= 24 hours outside business hours). | Verified offline via `.github/scripts/uptime-alert.test.mjs`; new alerts auto-assign to the active open `M01` operational milestone without breaking deduplication or adding workflow permissions. |
| Recovery objective | Aligns with `docs/security/backup-recovery.md` Phase 1 targets: RPO = zero committed source loss on protected `main`; RTO <= 4 hours via [dual-site release recovery](dual-site-release-recovery.md). | Free hosting platform outages are outside operator control and may exceed RTO. |
| Post-launch observation window | **24 consecutive hours** (~96 consecutive passing scheduled monitor runs) after authorized `v0.1.0` launch with zero unresolved outage alerts before closing `#209` and `#180` Checkpoint B. | Confirms steady-state DNS, TLS, and 4-host HTTP 200 stability; does not convert free hosting into an SLA. |

## Alert deduplication and recovery handling

- **Exact title preservation:** `.github/scripts/uptime-alert.mjs` preserves the exact issue title `Scheduled hostname monitor failure` (matching active alert `#204`), bot author `github-actions[bot]`, and HTML marker `<!-- jamula-uptime-monitor-alert -->`. `M01.09` is a roadmap identifier only and is never added to the alert title.
- **Milestone assignment without permission expansion:** When creating a new alert, `resolveOperationalMilestone` queries open repository milestones using existing `issues: write` permission and attaches the active open `M01` milestone if present; if unavailable or errored, alert creation still proceeds without a milestone.
- **Closure rule:** Never close `#204` (or a future alert) while the scheduled monitor still fails. After remediation, trigger `uptime-apex-monitor.yml` manually (or wait for the next scheduled run), confirm HTTP 200 and custom 404 checks pass across all four hosts, and only then close the alert issue.

## Release evidence checklist (attach dated results to `#180`)

Record exact UTC timestamp, commit SHA, release tag, and explicit limitations for every item after an owner-authorized production release:

- [ ] **Exact artifact & provenance:** GitHub Release tag (`v0.1.0`), exact 40-char `main` SHA, SLSA attestation URL (`attest` job), and `swa-site-<sha>` SHA-256 digest.
- [ ] **Four-host verification:** Live HTTP 200, `<link rel="canonical" href="https://jamula.net/">`, same-host HTTP->HTTPS upgrade, matching `/release.json`, CSP/security headers, `/robots.txt`, `/sitemap-index.xml`, and custom 404 (`Page not found — Jamula`) across:
  - `https://jamula.net`
  - `https://www.jamula.net`
  - `https://jamula.com`
  - `https://www.jamula.com`
- [ ] **Certificate & domain expiry check:** Record TLS certificate issuer/expiry dates for all four hosts and registrar renewal dates for `jamula.net` and `jamula.com`.
- [ ] **Owner-approved contact delivery test:** Send one owner-approved test inquiry to the published inquiry address and confirm inbox receipt (record date and delivery confirmation without committing personal email headers or PII).
- [ ] **Manual accessibility journeys:** Execute keyboard navigation, focus visibility, skip-link, screen-reader landmark/heading check, 200%/400% zoom reflow, and reduced-motion journeys from `docs/experience/acceptance-journeys.md`; record tested browser/AT versions, date, and limitations (automated `--network=none` Playwright/axe checks alone are not a conformance claim).
- [ ] **Route performance baseline:** Run `node www/scripts/measure-local-performance.mjs` against the exact release build and record baseline route metrics plus environment caveats (local synthetic measurements are not production CrUX/RUM data).
- [ ] **24-hour monitor observation window:** Record start UTC, end UTC, consecutive passing scheduled run count, and closure of `#204`.

## Free-tier quotas, security posture, and residual risks

- **Hosting quotas (Azure SWA Free, 2 apps):** 100 GB bandwidth per subscription (shared across both apps in the same subscription, not 100 GB/app), 500 MB total storage per app across all environments (250 MB maximum per single environment), 2 custom domains per app (all 4 slots used across `.net` and `.com`), 3 staging environments per app, and no SLA (official [Azure Static Web Apps pricing](https://azure.microsoft.com/en-us/pricing/details/app-service/static/) and [Azure Static Web Apps quotas](https://learn.microsoft.com/en-us/azure/static-web-apps/quotas), verified 2026-12-06). Exceeding bandwidth, storage, or staging-environment limits causes deployment or serving failures until mitigated (see [SWA preview cleanup](swa-preview-isolation-and-cleanup.md)).
- **Dependency & security status:** Track open Dependabot updates (e.g., PR `#211`), CodeQL alerts, and SLSA build provenance attestations prior to release sign-off.
- **Separate issue ownership:** Search Console indexing and SEO performance baselines remain owned by `#94`; GA4 account verification and post-launch live consent verification remain owned by `#95`.
- **Residual risks accepted only by owner in `#180`:** Free hosting carries no contractual uptime SLA; GitHub Actions scheduled monitor cadence is best-effort; single-operator incident response has no 24x7 paging coverage.
