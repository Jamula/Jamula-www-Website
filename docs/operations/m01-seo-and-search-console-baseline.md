# Post-`v0.1.0` SEO, Canonical Discovery, and Google Search Console Baseline

**Current milestone:** `#94` is M09.01 (formerly M01.03), independent of M01 buyer-contact completion and M10 GA4. `#95` is M10.01 (formerly M01.02/M09.02); Google visibility and consent-safe measurement can close independently. See the [current milestone map](../roadmap/current-roadmap.md#independent-product-outcome-milestones-2026-12-19-utc).

**Status:** Post-`v0.1.0` technical SEO, authoritative DNS, 4-origin canonical/sitemap parity, and built-site performance baseline for [#94](https://github.com/Jamula/Jamula-www-Website/issues/94) (`M09.01 P2`, formerly `M01.03`), cross-referencing [#183](https://github.com/Jamula/Jamula-www-Website/issues/183) (`M01.01`), [#217](https://github.com/Jamula/Jamula-www-Website/pull/217) (`Jamula-Website` subscription cutover), [#180](https://github.com/Jamula/Jamula-www-Website/issues/180) (`M01.99`), [#209](https://github.com/Jamula/Jamula-www-Website/issues/209) (`M01.08`), [#95](https://github.com/Jamula/Jamula-www-Website/issues/95) (`M01.02`), and [#109](https://github.com/Jamula/Jamula-www-Website/issues/109) (`M02.03`). Repository-side evidence capture is reproducible; owner-only post-release sitemap confirmation and the Search Console Page Indexing and Search Performance snapshot remain pending as of `2026-12-18 UTC`.
**Verified live production release:** [v0.1.0](https://github.com/Jamula/Jamula-www-Website/releases/tag/v0.1.0) (`e753976bed605d3a59a1d971a57ff6f678e43a37`, GitHub Actions run `47732869212`, attempt `1`), verified `2026-12-07 UTC` and re-verified `2026-12-10` (`2026-12-11 UTC`) and `2026-12-12 UTC`.
**Evidence and secret-hygiene boundary:** Public HTTP, XML, and authoritative DNS checks verify technical crawlability, canonical signaling, and domain-verification record continuity only; they do **not** establish Google Search Console account ingestion, live indexing coverage, search clicks/impressions/CTR/position, or Chrome UX Report (CrUX) field Core Web Vitals. Raw `google-site-verification` token strings are intentionally omitted from tracked repository documentation, and zero/low-impression Search Console snapshots are classified as `insufficient-evidence` rather than failure or a ranking claim.

---

## 1. Authoritative DNS and Search Console Ownership Baseline

### 1.1 Authoritative DNS verification (`ns1.bdm.microsoftonline.com` / `13.107.236.208`)

Read-only DNS `TXT` queries against the authoritative Microsoft 365 nameserver `ns1.bdm.microsoftonline.com` (`13.107.236.208`) on `2026-12-07 UTC` ([#94 comment `7471192114`](https://github.com/Jamula/Jamula-www-Website/issues/94#issuecomment-7471192114)) and `2026-12-10` (`2026-12-11 UTC`) confirm that Google Search Console domain-ownership records remained intact across the `7faa7eb7-9d9c-4629-bda5-06116254506b` (`rg-jamula-web-prod`) Azure Static Web Apps cutover ([#217](https://github.com/Jamula/Jamula-www-Website/pull/217)):

| Domain       | Authoritative nameserver                         | Verified `google-site-verification` TXT count | Role in Jamula search architecture                                                       | Verification status                                |
| ------------ | ------------------------------------------------ | --------------------------------------------: | ---------------------------------------------------------------------------------------- | -------------------------------------------------- |
| `jamula.net` | `ns1.bdm.microsoftonline.com` (`13.107.236.208`) |   `2` (`google-site-verification=<redacted>`) | Canonical public indexing domain (`sc-domain:jamula.net`)                                | **Verified** (`2026-12-07 UTC` & `2026-12-11 UTC`) |
| `jamula.com` | `ns1.bdm.microsoftonline.com` (`13.107.236.208`) |   `1` (`google-site-verification=<redacted>`) | Secondary direct-served domain (`sc-domain:jamula.com`, host/canonical diagnostics only) | **Verified** (`2026-12-07 UTC` & `2026-12-11 UTC`) |

### 1.2 Owner-confirmed Search Console property and sitemap history

- **Domain property ownership (`2026-11-02`):** Cyrus confirmed verified Google Search Console domain ownership for both `jamula.net` (`sc-domain:jamula.net`) and `jamula.com` (`sc-domain:jamula.com`) ([#94 comment `6570900837`](https://github.com/Jamula/Jamula-www-Website/issues/94#issuecomment-6570900837)). Per `#94` and [`accessibility-seo-performance.md`](../experience/accessibility-seo-performance.md) §5.1, `sc-domain:jamula.net` is the canonical Search Console baseline property; `sc-domain:jamula.com` is inspected only for cross-domain canonicalization diagnostics.
- **Canonical sitemap submission (`2026-11-02`):** Cyrus previously confirmed `Success` for `https://jamula.net/sitemap-index.xml` in the verified `jamula.net` Sitemaps report prior to the `/tech/` collection launch ([#94 comment `6570987778`](https://github.com/Jamula/Jamula-www-Website/issues/94#issuecomment-6570987778)). Following the `v0.1.0` (`e753976`) deployment expanding `sitemap-0.xml` from `2` to `4` canonical URLs, post-release sitemap confirmation and Search Console Indexing/Pages and Search Performance exports remain owner-only actions (§4).

- **Official vendor documentation baseline:**
  - Google Search Central / Search Console Help, _Verify your site ownership_, <https://support.google.com/webmasters/answer/9008080?hl=en> (publisher: Google, verified `2026-11-01` and re-checked `2026-12-12`): DNS `TXT` verification covers domain properties (`sc-domain:`) across `http`/`https` and apex/`www` subdomains as long as the verification token remains published in authoritative DNS.
  - Google Search Central / Search Console Help, _Manage your sitemaps using the Sitemaps report_, <https://support.google.com/webmasters/answer/7451001?hl=en> (publisher: Google, verified `2026-11-01` and re-checked `2026-12-12`): Sitemap `Success` confirms fetch/parsing of the sitemap index and reports discovered URLs, not guaranteed indexing or ranking of listed URLs.
  - Google Search Central, _Page Indexing report_, <https://support.google.com/webmasters/answer/7440203?hl=en> (publisher: Google, verified `2026-12-12`): Distinguishes benign discovery/crawl queue states (`Discovered - currently not indexed`, `Crawled - currently not indexed`) and expected alternate-host canonicalization (`Alternate page with proper canonical tag`) from actionable crawl, `robots.txt`, `noindex`, `404`/`5xx`, or canonical-conflict defects.
  - Google Search Central, _URL Inspection tool_, <https://support.google.com/webmasters/answer/9012289?hl=en> (publisher: Google, verified `2026-12-12`): Page-specific indexed status and Google-selected canonical come from indexed data; a live test does not predict the selected canonical and does not guarantee a result will appear in Search.
  - Google Search Central / Search Console Help, _Performance report (Search results): Overview and basic setup_, <https://support.google.com/webmasters/answer/7576553?hl=en> (publisher: Google, verified `2026-12-12`): A Search Performance baseline requires the selected date range and `Web` search type plus `Clicks`, `Impressions`, `CTR`, and `Position`; query, page, and date table exports are supporting coverage evidence, not ranking evidence.

### 1.3 Acceptance-evidence checkpoint (`2026-12-18 UTC`)

| `#94` requirement | Recorded evidence | Current disposition |
| --- | --- | --- |
| Authorized verified property | Cyrus owner confirmation on `2026-11-02` for `sc-domain:jamula.net` and `sc-domain:jamula.com`; authoritative verification TXT records rechecked `2026-12-11 UTC`. | **Satisfied for the account-ownership gate.** This is owner-confirmed account evidence, not repository or public-DNS proof of ingestion. |
| Canonical sitemap reachable and recognized | Owner-confirmed `Success` for `https://jamula.net/sitemap-index.xml` on `2026-11-02`; public `v0.1.0` checks on `2026-12-07` and `2026-12-12 UTC` returned HTTP `200` and `4` canonical page URLs in `sitemap-0.xml`. | **Partial; post-release owner confirmation pending.** Public reachability alone does not prove Search Console recognition after the sitemap expansion. |
| Dated Page Indexing status | No owner-supplied export or snapshot contains the post-`v0.1.0` per-page status, Google-selected canonical, or capture date. | **Blocked on owner evidence.** No indexing result is inferred from ownership, sitemap `Success`, or public HTTP responses. |
| Initial Search results Performance baseline | No owner-supplied export or snapshot contains a post-`v0.1.0` date window, clicks, impressions, CTR, average position, and query/page coverage. | **Blocked on owner evidence.** Zero or low data must be recorded as `insufficient-evidence`, not as a failure or a traffic/ranking claim. |
| Concrete site defects and follow-up | The public/repository checks in §§2–3 found no sitemap, canonical, robots, route, or asset-budget defect. | **No defect issue required from current evidence.** Link a separate scoped implementation issue if a snapshot identifies a concrete technical defect; incomplete exports or insufficient data alone do not establish one. |

This checkpoint intentionally does not mark `#94` complete. Section 4 is the remaining owner action and repository-side validation path; only sanitized evidence should be posted to the issue, and raw account exports should remain untracked.

---

## 2. Live 4-Origin Canonical, Redirect, Robots, and Sitemap Parity (`v0.1.0`)

Live read-only HTTP/HTTPS verification on `2026-12-10` (`2026-12-11 UTC`) across all four approved production hostnames ([`two-free-static-apps.md`](../architecture/two-free-static-apps.md)) confirmed identical release provenance (`{"version":"0.1.0","revision":"e753976bed605d3a59a1d971a57ff6f678e43a37","run":"47732869212","attempt":"1"}` at `/release.json`) and zero canonical, redirect, or crawl-directive drift:

| Hostname         | Same-host HTTP upgrade (`http://<host>/privacy/?probe=1`) | Indexable routes (`/`, `/privacy/`, `/tech/`, `/tech/evidence-gated-static-delivery/`) | Unmatched route probe (`/__nonexistent_seo_probe__`)                                            | `/robots.txt`                                                                            | `/sitemap-index.xml` -> `/sitemap-0.xml`                                                     |
| ---------------- | --------------------------------------------------------- | -------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------- |
| `jamula.net`     | `301` -> `https://jamula.net/privacy/?probe=1`            | HTTP `200`; `<link rel="canonical" href="https://jamula.net/...">`                     | HTTP `404` (`Page not found — Jamula`, `<link rel="canonical" href="https://jamula.net/404/">`) | HTTP `200`; `User-agent: *`, `Allow: /`, `Sitemap: https://jamula.net/sitemap-index.xml` | HTTP `200` (`text/xml` / `application/xml`); `4` canonical `https://jamula.net` `<loc>` URLs |
| `www.jamula.net` | `301` -> `https://www.jamula.net/privacy/?probe=1`        | HTTP `200`; `<link rel="canonical" href="https://jamula.net/...">`                     | HTTP `404` (`Page not found — Jamula`, `<link rel="canonical" href="https://jamula.net/404/">`) | HTTP `200`; `User-agent: *`, `Allow: /`, `Sitemap: https://jamula.net/sitemap-index.xml` | HTTP `200`; references `https://jamula.net/sitemap-0.xml`                                    |
| `jamula.com`     | `301` -> `https://jamula.com/privacy/?probe=1`            | HTTP `200`; `<link rel="canonical" href="https://jamula.net/...">`                     | HTTP `404` (`Page not found — Jamula`, `<link rel="canonical" href="https://jamula.net/404/">`) | HTTP `200`; `User-agent: *`, `Allow: /`, `Sitemap: https://jamula.net/sitemap-index.xml` | HTTP `200`; references `https://jamula.net/sitemap-0.xml`                                    |
| `www.jamula.com` | `301` -> `https://www.jamula.com/privacy/?probe=1`        | HTTP `200`; `<link rel="canonical" href="https://jamula.net/...">`                     | HTTP `404` (`Page not found — Jamula`, `<link rel="canonical" href="https://jamula.net/404/">`) | HTTP `200`; `User-agent: *`, `Allow: /`, `Sitemap: https://jamula.net/sitemap-index.xml` | HTTP `200`; references `https://jamula.net/sitemap-0.xml`                                    |

Canonical `<loc>` inventory served by `https://jamula.net/sitemap-0.xml` (`547 B`, referenced by `https://jamula.net/sitemap-index.xml` `181 B`):

1. `https://jamula.net/`
2. `https://jamula.net/privacy/`
3. `https://jamula.net/tech/`
4. `https://jamula.net/tech/evidence-gated-static-delivery/`

Independent read-only public verification on `2026-12-12 UTC` repeated the endpoint contract: `/robots.txt`, `/sitemap-index.xml`, and `/sitemap-0.xml` returned HTTP `200`; the child sitemap still contained exactly the four canonical `<loc>` values above; homepage and privacy-page HTML retained their Jamula.net self-canonicals; and HTTP probes on all four approved hostnames upgraded to HTTPS on the same hostname with `301` while preserving path and query. This public evidence does not substitute for authenticated Search Console observations.

---

## 3. Built-Site SEO Asset Inventory, Lab CWV Baseline, and Field Data Status

### 3.1 Offline built-site SEO & asset byte audit (`auditBuiltSeoBaseline`)

Running `node www/scripts/measure-local-performance.mjs --audit-seo-dist www/dist` (`PUBLIC_RELEASE_VERSION=0.1.0`, implemented in [`www/scripts/measure-local-performance.mjs`](../../www/scripts/measure-local-performance.mjs) and tested in [`www/tests/measure-local-performance.test.mjs`](../../www/tests/measure-local-performance.test.mjs)) verifies `robots.txt` (`74 B`), `sitemap-index.xml` (`181 B`), `sitemap-0.xml` (`547 B`), homepage `Organization` JSON-LD (`@id: "https://jamula.net/#organization"`, `url: "https://jamula.net/"`, `logo: "https://jamula.net/apple-touch-icon.png"`), `404.html` sitemap exclusion, and static asset transfer budgets ([`accessibility-seo-performance.md`](../experience/accessibility-seo-performance.md) §6.2):

| Built route (`www/dist`)                                                                   | Canonical `<link rel="canonical">`                        | In `sitemap-0.xml` | `Organization` JSON-LD |  HTML bytes (`<=75 KiB`) |  CSS bytes (`<=100 KiB`) | First-party JS bytes (`<=225 KiB`) | Initial image/font bytes (`<=450 KiB` / `<=120 KiB`) | Pre-consent 3P JS (`<=75 KiB`) | Initial static resource sum (`<=900 KiB`) |
| ------------------------------------------------------------------------------------------ | --------------------------------------------------------- | ------------------ | ---------------------- | -----------------------: | -----------------------: | ---------------------------------: | ---------------------------------------------------: | -----------------------------: | ----------------------------------------: |
| `/` (`index.html`)                                                                         | `https://jamula.net/`                                     | Yes                | Yes (`valid`)          | `15,021 B` (`14.67 KiB`) | `15,709 B` (`15.34 KiB`) |             `9,185 B` (`8.97 KiB`) |                       `1,131 B` (`1.10 KiB`) / `0 B` |                          `0 B` |                  `41,046 B` (`40.08 KiB`) |
| `/privacy/` (`privacy/index.html`)                                                         | `https://jamula.net/privacy/`                             | Yes                | No                     |   `8,907 B` (`8.70 KiB`) |   `7,555 B` (`7.38 KiB`) |             `9,185 B` (`8.97 KiB`) |                       `1,131 B` (`1.10 KiB`) / `0 B` |                          `0 B` |                  `26,778 B` (`26.15 KiB`) |
| `/tech/` (`tech/index.html`)                                                               | `https://jamula.net/tech/`                                | Yes                | No                     |   `8,649 B` (`8.45 KiB`) |   `7,555 B` (`7.38 KiB`) |             `9,185 B` (`8.97 KiB`) |                       `1,131 B` (`1.10 KiB`) / `0 B` |                          `0 B` |                  `26,520 B` (`25.90 KiB`) |
| `/tech/evidence-gated-static-delivery/` (`tech/evidence-gated-static-delivery/index.html`) | `https://jamula.net/tech/evidence-gated-static-delivery/` | Yes                | No                     | `10,365 B` (`10.12 KiB`) |   `7,555 B` (`7.38 KiB`) |             `9,185 B` (`8.97 KiB`) |                       `1,131 B` (`1.10 KiB`) / `0 B` |                          `0 B` |                  `28,236 B` (`27.57 KiB`) |
| `/404.html` (`404.html`)                                                                   | `https://jamula.net/404/`                                 | **No** (excluded)  | No                     |   `5,327 B` (`5.20 KiB`) |   `7,555 B` (`7.38 KiB`) |             `9,185 B` (`8.97 KiB`) |                       `1,131 B` (`1.10 KiB`) / `0 B` |                          `0 B` |                  `23,198 B` (`22.65 KiB`) |

### 3.2 Cross-reference: 50-sample `--network=none` lab CWV vs. live CrUX / Search Console field data

Per [`side-quests-quality-baseline.md`](../security/side-quests-quality-baseline.md) §§5.2–5.4, synthetic container lab metrics and real-user field telemetry remain strictly separated:

| Evidence layer                                                                                                                                 | Scope & method                                                                                                                                                                                    | Current recorded baseline                                                                                                                                                                                                                                                                                                                                                                                                            | Status & permitted claim boundary                                                                                                                                                                                                           |
| ---------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Containerized `--network=none` lab Core Web Vitals** ([`side-quests-quality-baseline.md`](../security/side-quests-quality-baseline.md) §5.3) | `5` routes × `2` viewports (`desktop` `1365×768`, `mobile` `390×844`) × `5` cold-cache Playwright Chromium runs = **`50` samples** (`0` external requests)                                        | Loopback transfer sum `24,398 B`–`42,546 B` (`<=900 KiB` budget; includes HTTP headers + favicon fetch); median `LCP` `40.0`–`60.0 ms` (lab `<=2,500 ms`); median `FCP` `40.0`–`60.0 ms` (lab `<=1,800 ms`); median `TTFB` `6.4`–`11.6 ms` (lab `<=800 ms`); `CLS` `0` across all 4 indexable routes and `0.001769` desktop median on `/404.html` (`verify-wcag-cls.mjs` interactive dismissal `maxObservedCls: 0`, budget `<=0.1`). | **Lab diagnostic pass only.** Unthrottled loopback container runs omit WAN TLS/CDN latency, mobile CPU throttling, and real-user interaction (`INP` is not measured in passive loads). Never cite as public speed or field CWV conformance. |
| **Live CrUX / Search Console Core Web Vitals field data** (`p75 LCP <= 2.5 s`, `INP <= 200 ms`, `CLS <= 0.1`)                                  | Public Chrome UX Report (CrUX) 28-day rolling p75 field dataset surfaced in Search Console Core Web Vitals report                                                                                 | **`unavailable` / `provisional`** — newly cut-over low-traffic consulting domain has not accumulated a public CrUX route/device cohort, and consent-gated GA4 (`#95`) remains default-off pending owner disposition ([`m01-preflight-and-buyer-trust.md`](m01-preflight-and-buyer-trust.md)).                                                                                                                                        | **Unavailable (`provisional`).** No p75 field Core Web Vitals claim is permitted until sufficient real-user sample volume exists per route and device class.                                                                                |
| **Google Search Console Search Performance & Page Indexing snapshot** (`sc-domain:jamula.net`)                                                 | Owner-exported Search results (`Clicks,Impressions,CTR,Position`), `Queries.csv` / `Pages.csv` coverage, sitemap discovered count, and Page Indexing status validated via `--validate-gsc-export` | **Pending owner export (`insufficient-evidence` expected on initial low/zero-impression window).** The offline validator now requires a capture date, `Web` search type, sitemap discovered count, and query/page row counts while emitting no raw query values in its summary.                                                                                                                                                      | **Pending owner action (§4).** Snapshots with `< 30` impressions validate with `status: "insufficient-evidence"` (`ok: true`, exit code `0`, `rankingClaimPermitted: false`).                                                               |

---

## 4. 3-Step Operator Runbook to Capture and Validate the `#94` Search Console Baseline

To close the final owner-only checkbox on [#94](https://github.com/Jamula/Jamula-www-Website/issues/94) without granting OAuth credentials, third-party access, or committing raw account exports:

1. **Export Search Performance CSVs from `sc-domain:jamula.net`:**
   - Sign in to Google Search Console and select the verified **`jamula.net` Domain property** (`sc-domain:jamula.net`).
   - Open **Performance -> Search results**, confirm `Search type: Web` and a post-`v0.1.0` date range (for example, `2026-12-07` through the export date), click **Export -> Download CSV**, and extract `Dates.csv`, `Queries.csv`, and `Pages.csv` into an untracked scratch directory (`artifacts/gsc-baseline/`). A header-only `Queries.csv` or `Pages.csv` is a valid zero-row capture. If Search Console omits an empty query/page table entirely, omit that CSV and record the exact zero row count in `metadata.json` as described below. If no `Dates.csv` / `Performance.csv` is produced, copy the displayed aggregate `clicks`, `impressions`, `ctr`, and `position` values exactly into `metadata.json.performance` and include `startDate` / `endDate`.

2. **Export Page Indexing status and record Sitemap metadata in `artifacts/gsc-baseline/`:**
   - In `sc-domain:jamula.net`, open **Indexing -> Sitemaps** and confirm `https://jamula.net/sitemap-index.xml` shows status `Success` (`4` discovered URLs).
   - Inspect the canonical homepage using **URL Inspection** and record the inspection date, indexed status, and Google-selected canonical in sanitized evidence for `#94`. This owner observation is separate from the offline validator.
   - Open **Indexing -> Pages** (and, as needed, URL Inspection for the `4` canonical routes) and save `artifacts/gsc-baseline/Indexing.csv` plus `artifacts/gsc-baseline/metadata.json`:

   ```csv
   URL,Status,GoogleCanonical
   https://jamula.net/,Submitted and indexed,https://jamula.net/
   https://jamula.net/privacy/,Discovered - currently not indexed,
   https://jamula.net/tech/,Discovered - currently not indexed,
   https://jamula.net/tech/evidence-gated-static-delivery/,Discovered - currently not indexed,
   ```

   ```json
   {
     "property": "sc-domain:jamula.net",
     "capturedOn": "YYYY-MM-DD",
     "searchType": "Web",
     "sitemapUrl": "https://jamula.net/sitemap-index.xml",
     "sitemapStatus": "Success",
     "sitemapDiscoveredPages": 4
   }
   ```

   Replace each indexing row's `Status` and `GoogleCanonical` with the exact values shown in Search Console and replace `YYYY-MM-DD` with the capture date. Never edit clicks, impressions, CTR, position, or the exported query/page rows. If Search Console omits an empty zero-data table, add only its missing count to `metadata.json`, for example `"performanceCoverage": {"queryRowCount": 0, "pageRowCount": 0}`. When a corresponding CSV is present, its count is authoritative and any supplied metadata count must agree. The validator emits counts, not raw query/page values, in its JSON summary.

3. **Run the offline validator, post the JSON output to `#94`, and remove scratch files:**
   - From the repository root, run:

   ```powershell
   node www/scripts/measure-local-performance.mjs --validate-gsc-export artifacts/gsc-baseline
   ```

   - **Expected outcome:**
     - Exit code `0` with `"status": "insufficient-evidence"` when `impressions < 30` and zero technical crawl/canonical defects exist (or `"status": "baseline-recorded"` once `impressions >= 30`), with `"rankingClaimPermitted": false`.
     - The JSON summary records `capturedOn`, `searchType`, `sitemap.discoveredPages`, and `performanceCoverage.queries` / `.pages` row counts. Query/page export rows are raw owner data and remain untracked.
     - Exit code `1` with `"status": "failed"` if evidence metadata, coverage, property, date window, sitemap discovery/status, or any canonical URL is incomplete or exhibits a concrete crawl/canonical error (`404`, `5xx`, `robots.txt` block, `noindex`, or canonical mismatch) — file a separate scoped fix issue for any reported `technicalDefects` entry.
   - Paste the validator's JSON summary and the sanitized homepage URL Inspection evidence into [#94](https://github.com/Jamula/Jamula-www-Website/issues/94) to record the dated post-`v0.1.0` baseline, then delete `artifacts/gsc-baseline` before running `git status`.
