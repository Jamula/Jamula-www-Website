# M04 turnkey operations readiness

**Status:** Unapproved, non-production qualification packet, illustrative cost
worksheet, and proposed operational runbooks for
[#186](https://github.com/Jamula/Jamula-www-Website/issues/186) (`M04.01`),
[#187](https://github.com/Jamula/Jamula-www-Website/issues/187) (`M04.02`), and
[#193](https://github.com/Jamula/Jamula-www-Website/issues/193) (`M04.99`). No
provider, commercial contract, spend, live or disposable account, third-party
script, custom middleware, or production operation is approved or configured
here. No live tenant, payment, export, deletion, accessibility, or
reconciliation test was executed. This document is operational and compliance
issue spotting, not legal, accounting, tax, insurance, or PCI advice.

## Authority, evidence dates, and classification rules

- **Frozen baseline preservation:** The August 2026 evaluation baselines in
  [customer-platform options](../research/customer-platform-options.md),
  [customer-platform source register](../research/customer-platform-source-register.md),
  [Phase 4 payments evaluation](../payments/phase-4-evaluation.md), and
  [artifact manifest](../artifacts-manifest.md) remain unmodified and retain
  their historical lockout and review provenance. Attio and Cal.com are
  evaluated here solely because `#186` names them alongside the existing
  candidates; no candidate is ranked, preferred, or selected.
- **Architecture boundary:** `www/` remains a zero-backend static Astro build.
  Zero custom `CrmPort`, scheduling middleware, `PaymentFacade` service,
  credential store, or third-party booking/CRM/payment `<script>` or `<iframe>`
  is added to `www/`.
- **Source verification window:** Official vendor pages cited below were read on
  **2026-11-28 UTC** and rechecked/expanded on **2026-12-06 UTC**. All numeric
  rates are public US USD list-price observations, not binding Jamula quotes;
  dynamic commercial pages expire after **30 days** and legal/security terms
  expire after **90 days** or immediately on vendor/plan/region change.
- **Mandatory gate-cell classifications (never mark an untested vendor claim as
  passed):**
  - `vendor-documented` — supported by a dated reading of an official vendor
    publication; proves only what the cited page states, not live configuration
    or control effectiveness.
  - `unverified — requires disposable account test` — requires hands-on
    execution with synthetic data in an owner-authorized disposable account or
    sandbox before the gate can be evaluated.
  - `counsel-disposition required` — requires a written determination by
    qualified legal counsel (or, where explicitly noted in Phase 4 professional
    gates, an active CPA, acquiring bank/QSA, or Washington-licensed insurance
    broker) bound to the exact artifact SHA; AI review never satisfies a
    licensed-professional gate.
  - `owner-entitlement check required` — requires Cyrus to verify existing
    tenant licenses/SKUs, mailbox provisioning, commercial risk tolerance, or a
    dated US checkout quote before any commitment.

---

## 1. `#186` (`[M04.01 P2]`) Symmetric CRM and scheduling qualification packet

Every CRM and scheduling candidate remains **blocked on incomplete live,
contractual, and accessibility evidence**. Evaluating a candidate requires
clearing all gates in
[customer-platform options](../research/customer-platform-options.md),
[customer-platform data lifecycle](../privacy/data-lifecycle.md), and
[accessibility, SEO, and performance gates](../experience/accessibility-seo-performance.md)
against the Phase 2 dimensions of
[`RWL-2026-08-25.3`](../cost/reference-workloads.md#phase-2-crm-and-scheduling-dimensions)
(`R0`: 2 seats / 250 contacts / 10 bookings; `L1`: 3 seats / 2,500 contacts /
50 bookings; `A1`: 5 seats / 5,000 contacts / 100 bookings; `G1`: 15 seats /
50,000 contacts / 1,000 bookings).

### 1.1 Symmetric CRM and scheduling gate-by-gate matrix

| Gate (`customer-platform-options.md` & `data-lifecycle.md`) | HubSpot Free (CRM) | Zoho CRM Free (CRM) | Attio Free (CRM) | Microsoft 365 Bookings + Teams (Scheduling) | Cal.com Individuals (Scheduling) |
| --- | --- | --- | --- | --- | --- |
| **1. US list pricing, seat/record limits & `RWL-2026-08-25.3` fit** | `vendor-documented` — [HubSpot Free CRM](https://www.hubspot.com/products/crm) (2026-11-28 UTC) lists `$0` for up to **2 users** and **1,000 contacts**. Fits `R0` (2 / 250) only; **exceeded at `L1` (3 / 2,500)**, `A1`, and `G1`. Paid hub checkout pricing and overage behavior remain unquoted. | `vendor-documented` — [Zoho Free Edition guide](https://www.zoho.com/crm/what-is-zoho-crm-free-edition.html) and [US pricing](https://www.zoho.com/en-us/crm/zohocrm-pricing.html) (2026-11-28 UTC) list `$0` for up to **3 users** and **5,000 contacts/records** (1 pipeline, 1 workflow rule). Fits `R0` and `L1` seat/contact counts; **exceeded on seats at `A1` (5)** and both at `G1` (15 / 50k). | `vendor-documented` — [Attio pricing](https://attio.com/pricing) and [plans guide](https://attio.com/help/reference/workspace-settings-billing/attio-plans-and-features) (2026-11-28 UTC) list `$0` for up to **3 users**, **50,000 records**, and **3 objects** after an automatic 14-day Pro trial. Fits `R0`/`L1` counts; **exceeded on seats at `A1` (5) and `G1` (15)**. | `owner-entitlement check required` — [US Business Basic](https://www.microsoft.com/en-us/microsoft-365/business/microsoft-365-business-basic) (2026-11-28 UTC) lists `$7.00/user/mo` annual (`$8.40/user/mo` monthly) including Bookings, and [Bookings admin docs](https://learn.microsoft.com/en-us/microsoftteams/bookings-app-admin) require Exchange Online + Teams meeting licenses per staff seat. Jamula's actual M365 SKU, available seats across `R0`–`G1`, and incremental cost are unverified. | `vendor-documented` — [Cal.com pricing](https://cal.com/pricing) (2026-11-28 UTC) lists `$0` for **1 user** on Individuals. Single-organizer limit falls short of multi-seat `R0` (2), `L1` (3), `A1` (5), and `G1` (15) unless routed to one principal calendar or upgraded to a paid Team plan (unquoted). |
| **2. Commercial-use terms, renewal/cancellation & admin MFA / least-privilege** | `unverified — requires disposable account test` — Commercial internal CRM use is marketed; [cancellation guide](https://knowledge.hubspot.com/account/how-do-i-cancel-my-hubspot-account) (2026-11-28 UTC) allows free-account deletion while paid tiers cancel only at commitment end. Free-tier granular role/field least-privilege and phishing-resistant passkey/FIDO2 admin enforcement must be tested before adoption. | `unverified — requires disposable account test` — Commercial use is supported under Zoho terms, and Free has no billing commitment, but exact Free role-hierarchy isolation, audit-log retention, passkey/FIDO2 MFA enforcement, and account-closure steps require disposable-tenant verification. | `unverified — requires disposable account test` — [Services Agreement](https://attio.com/legal/services-agreement) (2026-11-28 UTC) permits internal business use and states paid renewal notice windows, **but** the [plans guide](https://attio.com/help/reference/workspace-settings-billing/attio-plans-and-features) states **Free workspace data is visible and editable by all users** (blocks multi-user least-privilege gate without upgrade) and starts in a 14-day Pro trial whose downgrade behavior must be verified. | `owner-entitlement check required` — Governed by Microsoft Online Services commercial terms ([S32](../research/customer-platform-source-register.md)); Entra passkeys/FIDO2 are documented ([S07]/[S08](../research/customer-platform-source-register.md)), while Conditional Access requires Entra ID P1. Cyrus must confirm tenant license commitment (annual vs monthly cancellation lock-in), P1 availability, and staff mailbox role boundaries. | `unverified — requires disposable account test` — [Cal.com terms](https://cal.com/terms) (2026-11-28 UTC) permit internal business use, end paid renewals at billing-period end, and separate subscription cancellation from account closure. Passkey/2FA enforcement, calendar-token scope minimization, and clean closure behavior require disposable testing. |
| **3. DPA availability, controller vs processor roles, residency/regions & transfers** | `counsel-disposition required` — [September 2026 DPA](https://legal.hubspot.com/dpa) separates processor Customer Data from **controller-to-controller** processing for enrichment and intent-data sharing. [Hosting FAQ](https://knowledge.hubspot.com/account-security/hubspot-cloud-infrastructure-and-data-hosting-frequently-asked-questions) assigns free-account region by signup geolocation, requires a paid upgrade to move regions, and notes cross-border subprocessing. Counsel must review DPA applicability to Free, controller carve-outs, and transfers. | `counsel-disposition required` — [Zoho Privacy Policy](https://www.zoho.com/privacy.html) (updated Dec 2025; read 2026-11-28 UTC) states customers must **request** a DPA rather than auto-incorporating US Free terms on signup, and data-center pinning/subprocessor transfer terms depend on signup domain (`.com` vs regional). Counsel must obtain and review the executed DPA, US residency guarantee, and transfer mechanism. | `counsel-disposition required` — [September 2026 DPA](https://attio.com/legal/attio-data-processing-addendum) covers customer personal data as processor, **but** carves out account data and operational/metadata telemetry under **Attio's independent controller role**; primary hosting/subprocessor geography (UK/EU/US) and SCC/UK Addendum applicability require counsel review. | `counsel-disposition required` — Microsoft publishes the [November 2026 Products and Services DPA](https://www.microsoft.com/licensing/docs/view/Microsoft-Products-and-Services-Data-Protection-Addendum-DPA) ([S41](../research/customer-platform-source-register.md)), including processor commitments and diagnostic/service-operations controller boundaries, but Jamula's exact governing tenant agreement, Exchange/Bookings data-at-rest region, and subprocessor transfer posture require tenant capture and counsel disposition. | `counsel-disposition required` — [Cal.com DPA v2.3](https://cal.com/dpa) and [Privacy Policy](https://cal.com/privacy) (effective Nov 2026; read 2026-11-28 UTC) describe US processing with global subprocessors and separate controller data; [pricing](https://cal.com/pricing) does not establish US vs EU residency pinning on Free Individuals. Counsel must review DPA incorporation, controller carve-outs, and transfers. |
| **4. Structured CSV/JSON/API export completeness (CRM entities, comms, consent, suppression & bookings)** | `unverified — requires disposable account test` — [Export guide](https://knowledge.hubspot.com/account-management/export-your-content-and-data) (2026-11-28 UTC) documents CSV/XLSX/API exports across contacts, companies, deals, notes, and calls/emails, while warning accounts cannot be merged completely. Full relational fidelity, append-only consent-receipt fields, suppression history, and audit-log export on Free are unverified without a synthetic export/re-import test. | `unverified — requires disposable account test` — [US pricing](https://www.zoho.com/en-us/crm/zohocrm-pricing.html) (2026-11-28 UTC) caps Free **data export at "up to 10 times"** (reset window, API quota on Free, notes/activities/email history, consent receipts, and suppression export completeness are undocumented on the pricing summary). Must prove complete exit export without hitting the 10-export ceiling. | `unverified — requires disposable account test` — [Workspace backup guide](https://attio.com/help/reference/imports-exports/back-up-your-workspace-data) (2026-11-28 UTC) explicitly **excludes synced emails** from workspace CSV exports and states **meetings require separate API export**. Complete communication-history, note, consent-receipt, and suppression export via CSV + REST API is unproven until exercised. | `unverified — requires disposable account test` — [Shared Bookings reporting](https://learn.microsoft.com/en-us/microsoft-365/bookings/reporting-info) (2026-11-28 UTC) exports only a **120-day (4-month) TSV window**, which fails complete multi-month exit history unless supplemented by Microsoft Graph `bookingBusiness` API / Exchange mailbox export. Full field/consent export and Graph permission scope require disposable testing. | `unverified — requires disposable account test` — Event-type/booking CSV download and v2 API availability on Free Individuals, including custom consent-version fields, reschedule/cancellation history, and attendee suppression records, are not established from public marketing pages and require a disposable round-trip export test. |
| **5. Subject-specific deletion & recycle-bin/backup purge vs 30-day processor target** | `counsel-disposition required` — [GDPR permanent delete guide](https://knowledge.hubspot.com/privacy-and-consent/how-do-i-perform-a-gdpr-delete-in-hubspot) (2026-11-28 UTC) states individual contact purge takes **up to 30 days** (aligned with the proposed 30-day processor target in [data lifecycle](../privacy/data-lifecycle.md#retention-and-deletion)), **but** associated deals, notes, emails, or tickets can retain residual text unless separately scrubbed, and vendor backup-expiry SLA requires written confirmation + counsel review. | `counsel-disposition required` — [Free Edition guide](https://www.zoho.com/crm/what-is-zoho-crm-free-edition.html) retains deleted records in the **recycle bin for 60 days** and **API-retrievable for up to 120 days**; [Privacy Policy](https://www.zoho.com/privacy.html) states post-termination deletion takes up to **6 months active + 3 months backup (9 months total)** — **exceeding** the proposed 30-day processor target unless manual recycle-bin purge + DSAR purge SLA are verified and counsel dispositions backup lag. | `counsel-disposition required` — [September 2026 DPA](https://attio.com/legal/attio-data-processing-addendum) commits to 30-day post-termination export and **deletion on request within 30 days** for processor customer personal data, **but** excludes data held under Attio's controller role and requires verification of workspace trash/backup expiry and individual-subject (non-termination) purge mechanics. | `counsel-disposition required` — [November 2026 DPA](https://www.microsoft.com/licensing/docs/view/Microsoft-Products-and-Services-Data-Protection-Addendum-DPA) post-termination retention is **90 days limited-function + up to 90 days deletion (180 days)**, which is not an individual DSAR SLA; [deleting a shared Bookings page](https://learn.microsoft.com/en-us/microsoft-365/bookings/delete-calendar) destroys the **entire booking mailbox and all customers' bookings** rather than one data subject. Single-subject appointment/Exchange/substrate purge and backup window require disposable test + counsel disposition. | `counsel-disposition required` — [Cal.com DPA v2.3](https://cal.com/dpa) (Nov 2026) provides >=30 days post-termination export then deletion **normally within 90 days** (exceeding the 30-day processor target), with separate backup and controller-data carve-outs; individual DSAR purge SLA is unstated, and [manage-a-booking docs](https://cal.com/help/bookings/manage-a-booking) warn deleting a booking does **not** notify attendees. |
| **6. Recording, transcription, SMS & AI-enrichment default-off + consent separation** | `unverified — requires disposable account test` — [Data enrichment settings](https://knowledge.hubspot.com/records/manage-data-enrichment-settings) (updated Oct 2026; verified 2026-12-06 UTC) expose toggles for automatic engagement enrichment and **free company-name enrichment** that must be explicitly opted out so CRM intake does not trigger controller-shared enrichment; call recording, Breeze AI, marketing email, and SMS must be verified disabled by default, with distinct purpose vs marketing consent properties. | `unverified — requires disposable account test` — [Zoho edition comparison](https://www.zoho.com/crm/help/complete-feature-list.html) (verified 2026-12-06 UTC) excludes Zia AI email enrichment and call transcription from Free (requiring Paid/Enterprise 10+ seats), and telephony/SMS require add-on integrations, **but** disposable testing must confirm zero default third-party enrichment, tracking pixel, or automated outreach on Free. | `unverified — requires disposable account test` — [Plans guide](https://attio.com/help/reference/workspace-settings-billing/attio-plans-and-features) states **automatic enrichment is included on Free**, and [Call Recorder docs](https://attio.com/help/reference/productivity-collaborating/call-intelligence/set-up-and-manage-call-recording) (verified 2026-12-06 UTC) require an admin to disable `Enable call recorder` in Workspace Settings to block meeting recording/AI transcripts. Must prove automatic enrichment can be fully disabled on Free. | `unverified — requires disposable account test` — [Teams recording/transcription overview](https://learn.microsoft.com/en-us/microsoftteams/recording-transcription-overview) (updated 2026-11-16; verified 2026-12-06 UTC) states that in the **global Teams policy for meetings and events, manual recording and transcription are ON by default** (while per-meeting auto-record is Off, and events auto-record is On), and [Bookings admin docs](https://learn.microsoft.com/en-us/microsoftteams/bookings-app-admin) state Teams Premium SMS notifications default On where licensed. Must enforce a dedicated Teams meeting/events/calling policy turning recording, transcription, Copilot/AI recap, and SMS **Off** before use. | `unverified — requires disposable account test` — [Cal Video automatic recording docs](https://cal.com/docs/features/cal-video-automatic-recording) (updated 2026-11-12; verified 2026-12-06 UTC) state Cal Video recording/transcription require a **Team plan** and are greyed out on Free Individuals, **but** any connected Zoom/Teams/Google Meet host account can still record under its own defaults, and SMS workflows/apps must be verified disabled in a disposable workspace. |
| **7. WCAG 2.2 AA accessibility posture, zero-embed boundary & equal-service fallback** | `unverified — requires disposable account test` — [HubSpot accessibility docs](https://developers.hubspot.com/docs/cms/best-practices/improve-existing-sites/accessibility) (verified 2026-12-06 UTC) provide author guidance, not a WCAG 2.2 AA conformance guarantee for HubSpot forms/scheduler. Zero HubSpot scripts/forms may be embedded in `www/`; operator UI and any future external surface remain untested against Jamula's [WCAG 2.2 AA test matrix](../experience/accessibility-seo-performance.md). | `unverified — requires disposable account test` — [Zoho CRM accessibility help](https://help.zoho.com/portal/en/kb/crm/organization-settings/personal-settings/articles/enabling-accessibility-controls) (verified 2026-12-06 UTC) claims WCAG 2.2 Level AA compliance for Zoho CRM UI controls, **but** under [Section 2 of the accessibility gate](../experience/accessibility-seo-performance.md) a vendor statement is never conformance proof. Zero Zoho web-form embeds in `www/`. | `unverified — requires disposable account test` — No current public Attio WCAG 2.2 AA ACR/VPAT was verified in official documentation. Zero Attio widgets/scripts touch `www/`; internal operator accessibility and keyboard/screen-reader usability remain untested. | `unverified — requires disposable account test` — Microsoft publishes product ACRs and [Teams accessibility admin guidance](https://learn.microsoft.com/en-us/microsoftteams/accessibility-guide-admin) (verified 2026-12-06 UTC), **but** customer-facing Shared Bookings pages and Teams browser-join flows require Jamula's full hands-on WCAG 2.2 AA verification plus the mandatory direct-email fallback in Section 1.2 before any booking URL is shared. | `unverified — requires disposable account test` — Public Cal.com booking pages have no Jamula-verified WCAG 2.2 AA audit across calendar grid keyboard navigation, screen readers, 400% zoom reflow, or forced colors. Zero Cal.com embed scripts may be added to `www/`; full Section 1.2 pre-share testing and direct-email fallback are mandatory before sharing any link. |

**Cross-cutting operational & labor constraint (`RWL-2026-08-25.3` / `F-04`):**
Activating Phase 2 CRM and scheduling increases the recurring active-control
labor floor from `14 h/month` (Phase 1) to **`24 h/month` cumulative
(`+10 h/month`, or `+$1,000–$2,000/month` at `$100–$200/h` sensitivity)** plus
documented 12-hour weekend/holiday checks
([incident detection and response](../security/incident-detection-response.md)).
Rate-limiting, calendar-enumeration defense, conflict protection across primary
calendars, and prohibited-data rules (never store OAuth connector tokens,
customer files, AI prompts, or PAN/CVC in CRM or booking notes) remain mandatory
hard gates for every candidate.

### 1.2 WCAG 2.2 AA pre-share acceptance checks and accessible direct-email fallback contract

To satisfy `#186` and [Section 4 of the accessibility gate](../experience/accessibility-seo-performance.md#4-third-party-barrier-and-fallback-gate)
without coupling `www/` to third-party scripts:

1. **Zero third-party widget scripts in `www/`:**
   - `www/` MUST NOT load any `<script>`, `<iframe>`, stylesheet, font, or
     tracking pixel from HubSpot, Zoho, Attio, Microsoft Bookings, or Cal.com.
     This preserves the strict static Content Security Policy, the `<= 900 KiB`
     initial transfer budget, consent-first analytics isolation, and the
     zero-middleware static architecture.
   - If a scheduling candidate later clears every `#186` and `#193` gate, `www/`
     (or outbound sales correspondence) may use **only** a plain HTML external
     HTTPS link (`<a href="https://...">`) that explicitly names the external
     provider, announces the cross-origin transition and applicable privacy
     notice, and presents the direct-email fallback **at or before** the link.
2. **Mandatory pre-share WCAG 2.2 AA hands-on acceptance checks (block sharing
   any external booking URL if any check fails):**
   - **Keyboard-only end-to-end operability:** Complete service selection,
     time-zone selection, month/day/slot calendar navigation, form entry,
     submission, reschedule, and cancellation using keyboard alone (`Tab`,
     `Shift+Tab`, arrow keys, `Enter`, `Space`, `Escape`) with zero keyboard
     traps, logical reading/focus order, visible unobscured focus indicators at
     `>= 3:1` non-text contrast, and pointer targets `>= 24x24 CSS px` (`44x44`
     target for primary actions).
   - **Screen-reader verification matrix:** Execute the complete booking,
     error-validation, confirmation, and cancellation journey on Windows
     (current NVDA with Firefox and Chromium), iOS (VoiceOver with Safari), and
     macOS (VoiceOver with Safari), recording exact OS, browser, and AT
     versions. Verify persistent visible labels preceding inputs, valid
     `autocomplete` tokens, programmatic roles/names/states on date/time slots,
     announced selected time zone, and text error summaries that retain valid
     user input without unexpected focus jumps.
   - **Reflow, zoom, contrast, motion, and anti-abuse checks:** Verify `200%`
     text resize and `400%` browser zoom at a **`320 CSS px` wide** viewport
     with zero horizontal/two-dimensional scrolling, clipped labels, or
     overlapping buttons; verify `>= 4.5:1` normal-text contrast and `>= 3:1`
     large-text/UI-component contrast, Windows `forced-colors` high-contrast
     legibility, `prefers-reduced-motion: reduce` behavior, and absence of any
     visual, audio-transcription, memory, or puzzle-only CAPTCHA barrier.
3. **Equal-service direct-email fallback contract (`spam@jamula.net` vs
   `hello@jamula.net` gate):**
   - **Current approved production address:** `mailto:spam@jamula.net` paired
     with visible plain-text `spam@jamula.net`, as recorded in the
     [public claims register](../content/public-claims-register.md) (`#86` / PR
     `#98`).
   - **`hello@jamula.net` cutover gate (`#181` / `M01.05`):** `#186` references
     `hello@jamula.net` as the target executive inquiry/fallback alias, **but**
     `hello@jamula.net` MUST NOT be published in `www/` or external templates
     until Cyrus provisions the Microsoft 365 alias/mailbox with anti-spam
     filtering, confirms live inbound/outbound delivery in `#181`, and approves
     the exact updated claims-register and `www/src/pages/index.astro` copy.
     Until `#181` closes, `mailto:spam@jamula.net` (with visible plain-text
     `spam@jamula.net`) is the sole authorized fallback address.
   - **Equal-service operational contract:** Presented immediately alongside any
     booking link without requiring the visitor to attempt or fail the external
     scheduler first; requests only minimum scheduling fields (**name, business
     email, company, time zone, 2–3 preferred windows, and general inquiry
     topic**, with an explicit warning **not** to email confidential files,
     credentials, sensitive personal data, or payment card/bank numbers); holds
     identical calendar slot priority, pricing/commercial terms, Teams/meeting
     accommodations (e.g., live captions on request, recording/transcription
     disabled), and manual `.ics` confirmation/reschedule/cancellation support
     within the staffed Phase 1/2 operating window (`08:00–18:00 Pacific`
     Monday–Friday, plus Phase 2 12-hour weekend/holiday checks once P2 is
     live). Emailing to book never implies marketing opt-in.

### 1.3 Proposed CRM and scheduling operating, export, deletion, and exit runbook

This is a future procedure for an approved provider after `#193` sign-off, not
an instruction to open or close live accounts now:

1. **Pre-configuration authorization:** Cyrus approves the exact provider, plan,
   permissible use, spend ceiling (`$0` or quoted tier), disposable test scope,
   data categories, served markets, privacy notice, named data owner, and
   recording/transcription/enrichment default-off policy. Qualified counsel
   completes privacy, DPA/transfer, messaging, vendor-term, and retention review
   bound to the exact artifact SHA.
2. **Disposable synthetic verification:** Using synthetic non-personal records
   in an isolated disposable workspace, verify phishing-resistant admin MFA,
   least-privilege roles, distinct purpose vs channel consent receipts,
   suppression/withdrawal enforcement, complete structured CSV/JSON/API export
   (re-imported into an isolated verification table to confirm zero dropped
   notes, emails, meetings, or consent fields), calendar-conflict protection,
   equalized availability responses, and single-subject deletion.
3. **Individual DSAR deletion and purge execution:** Log the verified request in
   the restricted privacy register ([data lifecycle](../privacy/data-lifecycle.md#data-subjectcustomer-requests)),
   screen for any counsel-scoped `C5` legal hold, freeze active processing, and
   purge the individual's records across CRM, connected calendars, exports, and
   per-record recycle bins. **Never empty a shared recycle bin wholesale, and
   never delete a shared Microsoft Bookings mailbox to satisfy a single-subject
   request.** Where Cal.com booking deletion is used, cancel or notify attendees
   first if appropriate because deletion sends no attendee notice. Track vendor
   active/backup purge windows, preserve only segregated suppression or
   financial/audit tombstones, and enforce Jamula's **35-day `C2` backup cap**
   with quarantine tombstone replay ([backup and recovery](../security/backup-recovery.md#authoritative-classification-specific-backup-schedule)).
   Escalate any vendor purge window exceeding 30 days to the data owner and
   counsel rather than marking deletion closed prematurely.
4. **Full provider exit:** Reconcile final structured exports and open
   appointments, notify attendees of rescheduled/moved links, revoke OAuth/API
   integrations, execute plan cancellation and full account closure, confirm
   billing renewal stops, and archive written deletion/closure evidence in the
   restricted governance store (never in this repository).

---

## 2. `#187` (`[M04.02 P2]`) Hosted invoicing, `RWL-2026-08-25.3` cost worksheet, and reconciliation packet

Stripe Hosted Invoicing / Payment Links / Customer Portal and accounting-system
hosted invoicing (**QuickBooks Online** and **Xero US**) remain **unranked,
unapproved candidates**. If later authorized after M01 readiness and `#193`
sign-off, Phase 4 billing MUST use a **full-page provider-hosted HTTPS
redirect** — never custom checkout forms, embedded Stripe Elements/iframes on a
Jamula domain, raw PAN/CVC/bank-credential handling, or premature `PaymentFacade`
microservices.

### 2.1 Symmetric 8-gate hosted invoicing qualification matrix

Every cell is evaluated against the eight symmetric gates in
[Phase 4 payments evaluation](../payments/phase-4-evaluation.md):

| Symmetric Gate (`phase-4-evaluation.md`) | Stripe Hosted Invoicing + Payment Links + Customer Portal | QuickBooks Online (QBO) Hosted Invoicing + QuickBooks Payments | Xero US Hosted Invoicing + Connected Online Payments |
| --- | --- | --- | --- |
| **1. Fees & commercial terms** | `vendor-documented` — [Stripe US pricing](https://stripe.com/pricing), [Invoicing pricing](https://stripe.com/invoicing/pricing), and [Billing pricing](https://stripe.com/billing/pricing) (verified 2026-12-06 UTC) list `$0` monthly base; domestic cards `2.9% + $0.30`; international cards `+1.5%`; FX conversion `+1.0%`; ACH Direct Debit `0.8%` (`$5.00` cap); Payment Links `$0` (`0.4%` up to `$2.00` if post-payment invoice enabled); Hosted Invoicing Starter `0.4%` per paid invoice; Billing pay-as-you-go `0.7%` of recurring volume; dispute received `$15.00` + manual counter `$15.00` (returned on win); card/ACH refund issuance `$0.00` (original processing fees non-refundable); standard payouts `$0.00`. Exact stacking and written US checkout terms remain uncaptured. | `owner-entitlement check required` — [QBO US pricing](https://quickbooks.intuit.com/pricing/) and [QuickBooks Payments rates](https://quickbooks.intuit.com/payments/payment-rates/) (verified 2026-12-06 UTC) require a paid QBO ledger subscription (`$38/mo` Simple Start, `$85/mo` Essentials, `$140/mo` Plus, `$340/mo` Advanced undiscounted US list; promotional 3-month discounts excluded as non-permanent) plus per-invoice QuickBooks Payments processing rates (e.g., invoiced cards `2.99%` or `2.9%–3.3% + $0.30` by plan/schedule, ACH `1.0%` uncapped or plan-allotted `$0.50` standard ACH). Exact Jamula accounting edition, ACH cap, international/FX support, and dispute fees require a dated US quote. | `owner-entitlement check required` — [Xero US pricing](https://www.xero.com/us/pricing-plans/) (verified 2026-12-06 UTC) lists `$27/mo` Early (**capped at 20 invoices and 5 bills/month** — fails `A1` 50 and `G1` 200 monthly payment bands), `$59/mo` Growing, and `$97/mo` Established undiscounted US list. Online card/debit invoice collection delegates to external processors (such as Stripe or GoCardless/Melio under [Xero US legal/payment terms](https://www.xero.com/us/legal/)), meaning processor fees stack on top of the Xero subscription. Complete combined fee schedule requires a dated US quote. |
| **2. DPA, controller/processor roles, residency & data handling** | `counsel-disposition required` — [Stripe September 2026 DPA](https://stripe.com/legal/dpa) (read 2026-11-28 UTC) assigns dual **processor** (merchant transaction processing) and **independent controller** (fraud/Radar, AML/KYC/sanctions, network compliance, and analytics/model improvement) roles, with cross-border transfer terms. Counsel must review Stripe Services Agreement + DPA, controller data-use scope, retention, and breach notification SLAs. | `counsel-disposition required` — [Intuit QBO US Terms of Service](https://www.intuit.com/legal/terms/en-us/quickbooks/online/) and [Intuit Legal Terms / QBO US DPA](https://www.intuit.com/legal/terms/) (verified 2026-12-06 UTC) combine processor handling of customer accounting content with Intuit controller rights for account/fraud/tax/AI ("Intuit Intelligence") operations. Counsel must review the applicable US QBO + QuickBooks Payments merchant agreement, DPA, AI/model opt-outs, subprocessors, and breach SLAs. | `counsel-disposition required` — [Xero US Data Processing Terms](https://www.xero.com/us/legal/terms/data-processing/) (updated Feb 2025; verified 2026-12-06 UTC) govern personal data processing, **and** explicitly state Xero retains a copy of data for **7 years** after termination unless otherwise instructed by the customer, alongside separate Stripe/payment-partner controller/processor terms. Counsel must reconcile Xero's 7-year default retention with Jamula's `C4` financial-record schedule vs `C2` deletion duties. |
| **3. Payout timing, reserves, ACH returns & dispute behavior** | `vendor-documented` — [Stripe payouts](https://docs.stripe.com/payouts) and [ACH Direct Debit docs](https://docs.stripe.com/payments/ach-direct-debit) (verified 2026-12-06 UTC) document US standard `T+2` card settlement and `T+4` business-day ACH settlement, non-guaranteed ACH bank returns (`2` business days business / `60` calendar days consumer + late returns) with immediate negative-balance clawback and failure fees, final uncontestable ACH disputes (`$15` non-refundable), and Stripe contractual discretion to impose rolling reserves or payout holds on new/high-ticket consulting accounts. Reserve exposure requires owner working-capital review. | `unverified — requires disposable account test` — QuickBooks Payments deposit speed, new-merchant review holds, rolling-reserve triggers on high-ticket consulting invoices (`$2,500–$3,000+` average in `L1`/`A1`/`G1`), ACH return clawback fees, and paid Dispute Protection terms (`$10k/dispute` cap subject to program fees and exclusions on [payment-rates](https://quickbooks.intuit.com/payments/payment-rates/)) are not fully established from public summaries and require merchant-agreement capture + sandbox verification. | `unverified — requires disposable account test` — Because Xero delegates card and bank-debit settlement to connected processors (Stripe, GoCardless, or Xero bill/ACH rails), payout timing, reserve holds, ACH return debits, and chargeback evidence workflows are governed by the underlying processor account and must be verified across the Xero-to-processor sync boundary so failed/returned ACH payments never remain marked paid in Xero. |
| **4. Portability, structured export, vault limits & exit** | `unverified — requires disposable account test` — Stripe exports CSV/JSON via Dashboard and REST APIs for customers, invoices, charges, balance transactions, payouts, and disputes, **but** [Payment Links](https://docs.stripe.com/payment-links) are reusable bearer links unless constrained, [hosted invoice URLs](https://docs.stripe.com/invoicing/hosted-invoice-page) act as expiring bearer links, and vaulted card/ACH mandates have strict PCI/Nacha export restrictions on exit. Test-mode export completeness, customer re-entry on exit, and account teardown remain untested. | `unverified — requires disposable account test` — [QBO data export docs](https://quickbooks.intuit.com/learn-support/en-global/help-article/list-management/export-data-reports-lists-quickbooks-online/L1xleDrLp_ROW_en) (updated Nov 2026; verified 2026-12-06 UTC) export reports and lists as Excel `.zip` files and expose Accounting REST APIs, **but** stored QuickBooks Payments tokens/mandates, invoice PDF attachments, audit logs, and recurring template portability on exit require disposable verification. | `unverified — requires disposable account test` — Xero supports CSV/XLSX report/ledger exports and REST API extraction, while payment-method tokens reside in the connected Stripe/GoCardless vault rather than Xero. Clean dual-system exit export, attachment extraction, and verification of post-exit deletion override (against the 7-year default retention clause) require disposable testing. |
| **5. Accounting ledger authority & reconciliation boundary** | `counsel-disposition required` (**plus CPA-disposition required**) — Stripe is **only** the payment processor and hosted invoice/portal surface, **never** the general ledger. Requires an authoritative accounting ledger (e.g., QBO or Xero) with daily 3-way reconciliation (Stripe <-> Accounting <-> Bank) and CPA sign-off on gross-vs-net revenue, processing fee expense, WA B&O / retail sales tax, deposits/unearned revenue, credits, and chargebacks. | `counsel-disposition required` (**plus CPA-disposition required**) — Keeps invoice issuance, credit memos, accounts receivable, and general-ledger posting inside one system of record (`QBO`), reducing processor-to-ledger sync drift, **but** automatic QuickBooks Payments fee-netting and bank-feed auto-matching rules still require CPA review and independent daily reconciliation against actual bank settlement and ACH reversals. | `counsel-disposition required` (**plus CPA-disposition required**) — Keeps invoice and GL authority in Xero while auto-importing Stripe/payment-feed lines; CPA must review multi-party fee splitting, deferred/milestone consulting revenue accounts, WA B&O / 2025 WA IT/software retail sales tax mapping, and suspense-account quarantine for unmatched payouts or returns. |
| **6. WCAG 2.2 AA accessibility & equivalent non-card fallback** | `unverified — requires disposable account test` — Stripe Checkout, Hosted Invoice Page, and Customer Portal are Stripe-hosted full-page redirects, **but** Stripe does not grant Jamula a blanket WCAG 2.2 AA conformance pass without hands-on testing across Jamula's NVDA/VoiceOver/JAWS/400%-reflow test matrix ([accessibility gate §3.6](../experience/accessibility-seo-performance.md#36-minimum-future-test-matrix)). Requires tested accessible PDF/HTML invoice + CPA-approved standard ACH/wire bank-transfer fallback (never email/phone card capture). | `unverified — requires disposable account test` — Intuit customer-facing hosted invoice payment emails/portals have not been hands-on tested by Jamula across NVDA, VoiceOver, JAWS, 400% zoom (`320 CSS px`), and `forced-colors`. Requires full pre-launch assistive-technology testing plus an equal-service non-card ACH/wire invoice settlement path. | `unverified — requires disposable account test` — Xero online invoice pages plus the secondary redirect to Stripe/GoCardless introduce a two-surface customer journey that has not been tested against WCAG 2.2 AA focus, screen-reader, zoom/reflow, or error-announcement rules. Requires hands-on end-to-end evaluation plus an equal-service non-card fallback. |
| **7. PCI SAQ, counsel, CPA & broker professional gates** | `counsel-disposition required` — Full-page HTTPS redirect avoids raw PAN/CVC on Jamula infrastructure, **but** does **not** make Jamula "PCI exempt" ([S34]/[S42](../research/customer-platform-source-register.md)). Blocked on: (a) **acquirer/payment-brand or QSA** written PCI SAQ A / scope confirmation and Stripe AOC; (b) **payments/consumer counsel** review of ROSCA auto-renewal/assent, refund/cancellation, DPA, and OFAC/KYC; (c) **active WA/multistate CPA** tax/GL sign-off; and (d) **WA-licensed insurance broker** cyber/tech E&O/crime policy review ([phase review gates](../legal/phase-review-gates.md)). | `counsel-disposition required` — Identical four-party professional gate applies: Intuit/acquirer + QSA written PCI scope/SAQ determination for QBO emailed/linked hosted invoices, payments/consumer counsel review of recurring retainer assent and refund terms, CPA WA B&O / IT sales-tax / GL sign-off, and independent WA-licensed commercial insurance broker review (broker review never substitutes for acquirer/QSA PCI validation). | `counsel-disposition required` — Identical four-party professional gate applies across **both** Xero and its underlying payment processor (e.g., Stripe): acquirer/QSA written PCI SAQ scope confirmation covering Xero's hosted invoice redirect chain, payments/consumer counsel review, CPA multistate/WA tax & GL sign-off, and independent WA-licensed insurance broker review. |
| **8. Test-mode / sandbox verification plan** | `unverified — requires disposable account test` — Stripe provides isolated Test Mode (`sk_test_` / Dashboard sandbox) to exercise hosted invoice expiry, bearer-URL handling, partial-payment blocks, simulated ACH `T+4` delays/returns, disputes, refunds, `automatic_payout_id` reconciliation, zero-PAN log scans, and teardown — **none executed yet**. Sandbox never proves production contract rates. | `unverified — requires disposable account test` — Intuit Developer QBO + Payments sandbox exists for synthetic invoice/ACH/refund/reconciliation drills, **but** no sandbox account has been authorized or exercised, and UI parity between QBO sandbox and production merchant-center payout reports must be verified. | `unverified — requires disposable account test` — Xero Demo Company + Stripe Test Mode can exercise synthetic invoice creation, payment sync, ACH failure/chargeback accounting, and CSV export, **but** no test tenant or connected sandbox has been authorized or executed. |

### 2.2 Unapproved public list-price cost worksheet (`RWL-2026-08-25.3` Phase 4)

> **Important disclosure (`FCR-002` / `F-04` compliance):** The worksheet below
> is **unapproved, illustrative arithmetic** applying public US Stripe list
> rates read on **2026-12-06 UTC** to the exact Phase 4 reference workload
> dimensions of
> [`RWL-2026-08-25.3`](../cost/reference-workloads.md#phase-4-hosted-payment-dimensions).
> It is **not** a vendor quote, a comparative rank, a TCO score, a Phase 1
> public-site cost input, or spending authorization. Per
> [Phase 4 evaluation](../payments/phase-4-evaluation.md#reference-workloads-and-cost-method)
> and [platform cost model](../cost/cost-model.md), accounting software seats,
> Phase 4 incremental active-control labor (`+12 h/month`), funded `24x7`
> coverage, and professional/QSA reviews are **strictly separated** below as
> unpriced or sensitivity-bounded reserves rather than folded into `$0` or
> workload demand assumptions.

#### Controlling formula and explicit rate/modeling assumptions

`monthly processor cost = Σ(method percentage × method volume) + Σ(method fixed fee × transaction count) + billing/invoice/platform fees + FX/international + disputes/refunds + payout + tax/accounting integration`

1. **Workload inputs (`RWL-2026-08-25.3` Phase 4):**
   - `R0`: `0` payments / `$0` gross volume / `0` retainers / `0%` ACH / `0%`
     FX / `0` refunds / `0` disputes.
   - `L1`: `20` payments / `$50,000` gross volume (uniform illustrative average
     ticket `$2,500.00`) / `5` active recurring retainers (`$12,500` at uniform
     ticket; `$37,500` across `15` one-time invoices) / ACH mix `20%, 50%, 80%`
     / International+FX `0%, 5%, 20%` / Refunds `0–2` / Disputes `0, 1`.
   - `A1`: `50` payments / `$150,000` gross volume (uniform illustrative average
     ticket `$3,000.00`) / `15` active recurring retainers (`$45,000` at uniform
     ticket; `$105,000` across `35` one-time invoices) / ACH mix `20%, 50%, 80%`
     / International+FX `0%, 5%, 20%` / Refunds `0–5` / Disputes `0, 1, 3`.
   - `G1`: `200` payments / `$500,000` gross volume (uniform illustrative
     average ticket `$2,500.00`) / `50` active recurring retainers (`$125,000`
     at uniform ticket; `$375,000` across `150` one-time invoices) / ACH mix
     `20%, 50%, 80%` / International+FX `0%, 5%, 20%` / Refunds `0–20` /
     Disputes `0, 2, 10`.
2. **Public US Stripe list rates (`https://stripe.com/pricing`, verified
   2026-12-06 UTC):**
   - **Domestic cards (`1 - ACH%` share):** `2.9%` of card volume + `$0.30` per
     card payment.
   - **ACH Direct Debit (`ACH%` share):** `0.8%` per payment, **capped at
     `$5.00` per payment**. Because every uniform ticket (`$2,500` in `L1`/`G1`,
     `$3,000` in `A1`) exceeds `$625.00` (`$5.00 / 0.008`), each ACH payment
     hits the `$5.00` cap (`$5.00 × N_ach`). Mathematically, `$5.00 × N_ach` is
     also the strict upper bound for `N_ach` successful ACH Direct Debit
     payments under any positive invoice-size distribution (smaller `< $625`
     invoices can only lower ACH fees; optional `$1.50` Financial Connections
     instant verification per newly linked bank account vs `$0` micro-deposits
     is noted separately).
   - **Billing / Invoicing / Platform add-on band:**
     - *Low bound (`$0.00`):* one-time Stripe Payment Links / Checkout without
       post-payment invoice generation or Stripe Billing.
     - *Baseline hosted invoicing + retainers (`Split`):* `0.4%` Hosted
       Invoicing Starter on one-time invoice volume + `0.7%` Billing
       pay-as-you-go on active recurring retainer volume (`L1`: `$150.00 +
       $87.50 = $237.50`; `A1`: `$420.00 + $315.00 = $735.00`; `G1`:
       `$1,500.00 + $875.00 = $2,375.00`).
     - *Upper stacking stress (`Stacked`):* if `0.4%` Invoicing Starter also
       applied across the recurring retainer invoices (`+0.4%` on retainer
       volume: `+$50.00` in `L1`, `+$180.00` in `A1`, `+$500.00` in `G1`),
       pending written Stripe checkout confirmation.
   - **International / FX sensitivity (`0%`, `5%`, `20%` of gross volume):**
     `+1.5%` international card surcharge alone (USD-settled) vs **`+2.5%`
     combined** (`+1.5%` international card + `+1.0%` currency conversion). Note
     that at `80%` US ACH + `20%` Card, the `20%` International/FX case means
     100% of card volume is cross-border.
   - **Disputes & refunds:** Dispute fee = **`$15.00` received** (uncontested or
     won manual counter) up to **`$30.00` retained** (`$15.00` received +
     `$15.00` manual counter fee lost; principal loss excluded from fee row and
     tracked as working-capital risk). Direct Stripe refund-issuance fee on
     cards/ACH = **`$0.00`**, **but** Stripe retains original processing fees on
     refunded charges (if `RWL` refund counts occur *above* net retained
     successful volume rather than within it, each refunded uniform-ticket
     domestic card invoice forfeits `$72.80` in `L1`/`G1` or `$87.30` in `A1` of
     sunk processing fees, or `$5.00` on ACH).
   - **Payout & Stripe Tax:** Standard scheduled `T+2`/`T+4` US payouts =
     **`$0.00`** (Instant Payouts remain disabled). Tax integration = **`$0.00`**
     when tax calculation stays in the CPA-governed accounting ledger (`QBO` /
     `Xero`), with optional Stripe Tax Basic (`$0.50/tx` API or `0.5%` no-code
     on taxable registered transactions) shown only in the upper stress note.

#### Component-by-component monthly Stripe list-price arithmetic (`USD`)

| Formula component | `R0` (`0 / $0`) | `L1` (`20 / $50,000`, `5` retainers) | `A1` (`50 / $150,000`, `15` retainers) | `G1` (`200 / $500,000`, `50` retainers) |
| --- | ---: | ---: | ---: | ---: |
| **Base method fees @ `80%` ACH / `20%` Card** (`Card 2.9%+$0.30` + `ACH $5.00 cap`) | `$0.00` | `$291.20 + $80.00 = $371.20` (`4` Card / `$10k`; `16` ACH / `$40k`) | `$873.00 + $200.00 = $1,073.00` (`10` Card / `$30k`; `40` ACH / `$120k`) | `$2,912.00 + $800.00 = $3,712.00` (`40` Card / `$100k`; `160` ACH / `$400k`) |
| **Base method fees @ `50%` ACH / `50%` Card** (`Card 2.9%+$0.30` + `ACH $5.00 cap`) | `$0.00` | `$728.00 + $50.00 = $778.00` (`10` Card / `$25k`; `10` ACH / `$25k`) | `$2,182.50 + $125.00 = $2,307.50` (`25` Card / `$75k`; `25` ACH / `$75k`) | `$7,280.00 + $500.00 = $7,780.00` (`100` Card / `$250k`; `100` ACH / `$250k`) |
| **Base method fees @ `20%` ACH / `80%` Card** (`Card 2.9%+$0.30` + `ACH $5.00 cap`) | `$0.00` | `$1,164.80 + $20.00 = $1,184.80` (`16` Card / `$40k`; `4` ACH / `$10k`) | `$3,492.00 + $50.00 = $3,542.00` (`40` Card / `$120k`; `10` ACH / `$30k`) | `$11,648.00 + $200.00 = $11,848.00` (`160` Card / `$400k`; `40` ACH / `$100k`) |
| **Billing / Invoicing add-ons** (`Payment Links $0` -> `Split 0.4% one-time + 0.7% retainers` [-> `Stacked`]) | `$0.00` | `$0.00` -> `$237.50` [`$287.50`] | `$0.00` -> `$735.00` [`$915.00`] | `$0.00` -> `$2,375.00` [`$2,875.00`] |
| **International / FX surcharge** (`0%` / `5%` / `20%` gross @ `+1.5%` USD intl -> `+2.5%` intl+FX) | `$0.00` | `$0.00` / `$37.50–$62.50` / `$150.00–$250.00` | `$0.00` / `$112.50–$187.50` / `$450.00–$750.00` | `$0.00` / `$375.00–$625.00` / `$1,500.00–$2,500.00` |
| **Disputes & direct refund fees** (`$15` received -> `$30` lost manual counter; `$0` direct refund issuance) | `$0.00` | `$0.00` (`0`) or `$15.00–$30.00` (`1` dispute); `$0.00` direct refund fee (`0–2` refunds) | `$0.00` (`0`), `$15.00–$30.00` (`1`), or `$45.00–$90.00` (`3` disputes); `$0.00` direct refund fee (`0–5` refunds) | `$0.00` (`0`), `$30.00–$60.00` (`2`), or `$150.00–$300.00` (`10` disputes); `$0.00` direct refund fee (`0–20` refunds) |
| **Standard payout + accounting-led tax** (optional Stripe Tax Basic API `$0.50/tx` -> no-code `0.5%` in brackets) | `$0.00` | `$0.00` [`+$10.00` -> `+$250.00`] | `$0.00` [`+$25.00` -> `+$750.00`] | `$0.00` [`+$100.00` -> `+$2,500.00`] |
| **Illustrative monthly processor fee range** (*Low: 80% ACH, $0 add-on, 0% FX, 0 disputes* -> *Invoiced Low* -> *High: 20% ACH, Split Invoicing+Billing, 20% Intl+FX `+2.5%`, max lost-counter disputes*) | **`$0.00`** | **`$371.20` -> `$608.70` -> `$1,702.30`** (stress w/ stacked + 0.5% Stripe Tax: `$2,002.30`) | **`$1,073.00` -> `$1,808.00` -> `$5,117.00`** (stress w/ stacked + 0.5% Stripe Tax: `$6,047.00`) | **`$3,712.00` -> `$6,087.00` -> `$17,023.00`** (stress w/ stacked + 0.5% Stripe Tax: `$20,023.00`) |
| **Illustrative 1-year processor fee range (`12 × monthly`, excluding non-processor items below)** | **`$0.00`** | **`$4,454.40` -> `$7,304.40` -> `$20,427.60`** (stress: `$24,027.60`) | **`$12,876.00` -> `$21,696.00` -> `$61,404.00`** (stress: `$72,564.00`) | **`$44,544.00` -> `$73,044.00` -> `$204,276.00`** (stress: `$240,276.00`) |
| **Illustrative 3-year processor fee range (`36 × monthly`, excluding non-processor items below)** | **`$0.00`** | **`$13,363.20` -> `$21,913.20` -> `$61,282.80`** (stress: `$72,082.80`) | **`$38,628.00` -> `$65,088.00` -> `$184,212.00`** (stress: `$217,692.00`) | **`$133,632.00` -> `$219,132.00` -> `$612,828.00`** (stress: `$720,828.00`) |

#### Separated non-workload quote inputs, labor floors, and unpriced reserves (`FCR-002` / `F-04`)

None of the items below may be assumed `$0` or added to a comparative TCO score
without dated US written quotes and Cyrus approval:

| Separated cost category | Public US observation or authoritative planning rule (`2026-12-06 UTC`) | Status & blocking input |
| --- | --- | --- |
| **Accounting software seats & editions** (not a workload dimension) | **QuickBooks Online US** undiscounted list: Simple Start `$38/mo` (1 user + 2 accountants), Essentials `$85/mo` (3 users + 2 accountants), Plus `$140/mo` (5 users + 2 accountants), Advanced `$340/mo` (25 users + 3 accountants). **Xero US** undiscounted list: Early `$27/mo` (20-invoice cap — insufficient above `L1`), Growing `$59/mo`, Established `$97/mo`. | **Unpriced / unapproved quote input** — capture exact selected product, edition, operator + CPA seat count, sync connector app (if any), annual/monthly contract, and applicable sales tax before cost comparison. |
| **Phase 4 incremental active-control labor** ([cost model](../cost/cost-model.md) / [incident response](../security/incident-detection-response.md)) | **`+12 h/month`** above Phase 3 (`52 h/month` cumulative active floor when P1–P4 are live: `5 h` daily reconciliation/exception review, `4 h` weekly fraud/webhook/access review, `3 h` monthly exercise/key review) = **`+$1,200–$2,400/month`** (`$14.4k–$28.8k/yr`, `$43.2k–$86.4k/3yr`) at the unapproved `$100–$200/h` labor-rate sensitivity. | **Unapproved planning sensitivity** — requires Cyrus approval of staffing model, independent reconciliation reviewer coverage, and labor rate. |
| **Funded `24x7` coverage & on-call rota** (`F-04`) | Required for full Phase 3/4 portal operations under `incident-detection-response.md`; if turnkey M04 manual invoicing is proposed before Phase 3 portal launch, Cyrus and counsel/insurer must explicitly approve the operating coverage window and disable-switch posture. | **Unpriced blocker** — missing internal rota compensation or contracted SOC/MSP quote is never `$0`. |
| **Professional, QSA, setup & exit reserves** | Payments/privacy counsel, Washington/multistate CPA, acquiring-bank/PCI QSA scope & SAQ review, Washington commercial insurance broker re-underwriting, sandbox/reconciliation dry-run setup, and dual-run exit reserve. | **Unpriced blocker** — obtain scoped engagement quotes prior to `#193` approval. |
| **Working-capital & clawback exposure** | `T+2` card / `T+4` ACH payout lag, potential Stripe/Intuit new-merchant rolling reserves, `$2–$25` bank/processor ACH return fees, unrecovered original processing fees on refunds, and full principal exposure on lost card/ACH disputes. | **Cash-flow reserve** — model against invoice size (`$2,500–$3,000+` mean) before accepting high-value milestones via card or ACH debit. |

### 2.3 Daily processor-to-accounting-to-bank reconciliation checklist and exception-quarantine matrix

Before testing or accepting value, assign a **reconciler**, an **independent
reviewer** (segregation of duties; escalate rather than self-signing if only one
operator is available), and restricted non-repository archive storage, and
obtain the required [professional gates](../legal/phase-review-gates.md).

#### Business-day reconciliation checklist

- [ ] **1. Scoped extract:** Pull processor activity, accounting ledger
  postings, and available bank settlement lines for the exact matching merchant
  account, live/test mode, and currency (`USD`) across the contiguous UTC
  interval from the last successfully reconciled cutoff through the current
  cutoff `(last_reconciled_cutoff_utc, current_cutoff_utc]`, including all
  intervening weekend and holiday non-business-day activity (or from the
  account-activation baseline on the initial run), using opaque invoice/customer
  IDs — **never commit financial exports or PII to Git**.
- [ ] **2. Invoice & event match:** Match each processor payment, credit/refund,
  and dispute by immutable processor transaction ID and internal invoice/credit
  reference to the accounting ledger. Confirm currency, gross amount, processor
  fee, net amount, and settled vs pending status; never mark `pending` ACH (`T+4`)
  or failed charges as paid.
- [ ] **3. Automatic payout tie-out (`Stripe`):** Group itemized rows in Stripe's
  [payout reconciliation report](https://docs.stripe.com/reports/payout-reconciliation)
  by `automatic_payout_id` (keyed to Stripe balance-effect timestamp, not bank
  posting date). Verify `Σ(signed itemized net) == payout total`, then match the
  payout to the bank deposit by payout reference, account, currency, exact
  amount, and settlement window (never amount or date alone).
  - *Verified synthetic USD check:* `$100.00` charge (`$3.20` fee -> `+$96.80`
    net) + `$20.00` refund (`-$20.00` net) + `$0.80` adjustment (`-$0.80` net) =
    **`$76.00`** signed itemized net == `$76.00` bank deposit (never subtract
    `$3.20` twice).
- [ ] **4. Manual / instant / accounting-hosted balance tie-out:** Where
  per-payout itemization is unavailable, reconcile via the
  [balance summary report](https://docs.stripe.com/reports/balance) by currency:
  `opening balance + signed non-payout activity - net outbound payouts == closing balance`,
  counting payout returns/reversals once, and tie each outbound payout to the
  bank statement.
- [ ] **5. Quarantine & independent sign-off:** Route any unmatched, duplicate,
  wrong-mode, wrong-currency, or amount-mismatched item to the **Exception
  Quarantine Register** with owner, UTC timestamp, evidence pointer, and SLA
  age. Period sign-off requires independent reviewer verification after all
  quarantined items are resolved or formally dispositioned under CPA policy.

#### Exception-quarantine and edge-case handling matrix

| Edge case / exception | Quarantine trigger | Processor, accounting & bank action | Resolution & sign-off authority |
| --- | --- | --- | --- |
| **1. Partial payments** | Processor payment `amount_received < invoice.amount_due`, or unauthorized partial payment arrives. | Disable partial payments on hosted invoices by default unless SOW explicitly authorizes milestone/deposit splits. If authorized, post exact gross cash received and processor fee against the open invoice in accounting, leaving the exact residual `Accounts Receivable` balance open; keep contract/deliverable milestone status **unfulfilled** until full required milestone amount settles. Quarantine any unexpected partial amount without auto-closing the invoice. | Reconciler logs exception; **CPA policy + Cyrus** approve partial acceptance or refund. |
| **2. ACH Direct Debit returns & late returns** | Bank returns ACH debit (`R01` insufficient funds, `R02` closed account, `R10`/`R29` unauthorized within 2 business days commercial / 60 calendar days consumer, or late return) before or after payout. | Keep invoice status `pending_settlement` during the `T+4` window. On return/failure webhook or report row, immediately quarantine the invoice, **reopen Accounts Receivable via a linked reversing payment entry** (never delete the original invoice or initial receipt audit trail), record any bank/Stripe return fee (`$2–$25`) in a dedicated payment-return-fee expense account, track any negative Stripe balance clawback against the next payout, pause automatic retries after failure until client confirms valid instructions, and notify the client to settle via verified replacement method. | Reconciler posts reversal within **1 business day**; **CPA** defines return-fee GL mapping; **Cyrus** approves retry or service hold. |
| **3. Disputes & chargebacks** | Card chargeback or ACH Direct Debit dispute received (`charge.dispute.created`). | Immediately quarantine the disputed amount in a **Disputed Funds / Chargeback Clearing** account matching Stripe's balance debit; record the `$15.00` received fee (and `$15.00` manual counter fee if contested) as dispute fee expense. Note that **ACH Direct Debit disputes are final and uncontestable** (`$15` non-refundable). For contestable card disputes, assemble strictly **tenant-scoped** contract/SOW/delivery evidence before the network deadline — **zero cross-tenant names, files, or unrelated PII**. If won, clear clearing account and reverse refunded `$15` counter fee; if lost, write off/reopen AR per CPA direction. | **Cyrus + Payments Counsel** approve dispute response packet prior to submission; **CPA** approves final GL write-off/recovery entry. |
| **4. Credit memos, voids & refunds** | Client overcharge, scope reduction, billing error, or approved cancellation refund. | Require documented reason and step-up/dual approval above the owner-set threshold before initiating a refund. Issue a numbered **Credit Memo** (or void only if unpaid and uncollected) in the authoritative accounting ledger first, linked to the original invoice ID; execute the refund in the processor against the exact original charge ID. Book the full gross refund to the customer credit memo and keep **non-returned original Stripe processing fees** in merchant fee expense (never short-refund the customer unless contractually agreed and lawful). For asynchronous `3-day` ACH refunds that fail (`refund.failed`), quarantine the returned Stripe balance and coordinate alternate CPA-approved settlement. | **Cyrus** authorizes credit/refund; **CPA** reviews tax/B&O adjustment on refunded WA/multistate taxable services; independent reviewer verifies payout deduction. |
| **5. Zero-PAN / CVC / bank-credential accidental receipt** | A prospect or client sends raw card numbers (PAN), CVC/CVV, card photos, or bank login/routing+account credentials via email (`spam@jamula.net` / `hello@jamula.net`), booking notes, CRM fields, or attachments. | **Hard stop (`SEV-1` / `SEV-2` per [incident response](../security/incident-detection-response.md)):** (1) Do **not** process the payment, reply quoting the message, forward, screenshot, copy raw credentials to clipboard/tickets/logs, or commit anything to Git. (2) Open an incident record and immediately **quarantine and restrict access** to the M365 message, booking note, CRM record/field, or attachment while pausing downstream sync, export, and indexing — **never destroy source evidence before scoping**. (3) **Scope, check legal hold & preserve sanitized evidence:** assess access and propagation across Jamula systems and `C2` backups (`35-day` window), notify **Privacy/Payments Counsel** (and the **acquirer / PCI QSA** if PCI DSS scope was touched), determine whether an approved legal owner opens a documented, segregated [`C5` legal hold](../privacy/data-lifecycle.md#legal-holds), and capture a minimal **sanitized evidence record** in the isolated evidence store (incident ID, UTC, channel, transport/header/access-log metadata, hashes, and custodian — **zero raw PAN, CVC, or bank credentials copied or retained**). (4) **Authorized permanent purge:** once Incident Commander and Privacy/Payments Counsel confirm scoping/preservation is complete and no active legal hold pauses deletion (or immediately upon hold release under counsel direction), permanently purge the quarantined message/field/attachment from the M365 mailbox (including Recoverable Items), CRM/booking record, per-record recycle bin, and any transient export, and record a **redacted tombstone** (incident ID, UTC, channel, purge confirmation — zero digits retained). (5) Reply in a fresh clean thread instructing the client never to send payment credentials and to pay solely via the provider-hosted HTTPS invoice link (or CPA-approved bank-initiated ACH push/wire). | **Incident Commander (Cyrus) + Privacy/Payments Counsel** authorize post-assessment purge (or scoped `C5` legal-hold disposition); **Incident Commander + Privacy/Payments Counsel + Acquirer/QSA** confirm containment, sanitized evidence, purge/tombstone completion, and any card-brand/breach notice duty before closing the incident. |

---

## 3. `#193` (`[M04.99]`) Operational readiness sign-off checklist

`#193` is blocked by `#186` and `#187` and MUST NOT activate live customer
business flows before **M01 public website operational readiness**
([`production-readiness.md`](production-readiness.md), `#180` / `#209`). Every
row below requires a named human or licensed professional record bound to an
exact commit SHA, artifact digest, date, conditions, expiry, and re-review
trigger in [`docs/decisions/approvals.md`](../decisions/approvals.md) and
[`docs/legal/professional-review-register.md`](../legal/professional-review-register.md):

| Gate ID | Issue scope | Sign-off authority & required qualification | Exact deliverable & verification evidence required | Expiry & mandatory re-review trigger | Current status |
| --- | --- | --- | --- | --- | --- |
| **M04-G00** | Prerequisite (`#180`, `#209`, optional `#181`) | **Cyrus Jamula** (Owner) | Confirmed M01 production launch readiness (`production-readiness.md` 24-hour 4-host monitor pass). If `hello@jamula.net` is used instead of `spam@jamula.net`, `#181` live M365 delivery test + approved `public-claims-register.md` entry. | Immediate re-check on domain, TLS, or mailbox routing change. | `Open — blocked on M01 (#180/#209) and #181 for hello@jamula.net` |
| **M04-G01** | `#186` (`M04.01`) | **Cyrus Jamula** (Owner) | Exact-SHA approval of `RWL-2026-08-25.3`, selected CRM and scheduling candidate(s), existing M365 SKU/seat entitlement check, US dated checkout/plan quote (`$0` or approved spend), named data owner, Phase 2 `24 h/month` (`+10 h/month`) active-control staffing commitment, and recording/transcription/enrichment default-off policy. | **30 days** for dynamic pricing/plan limits; immediate on seat/contact/plan upgrade or vendor change. | `Open — owner-entitlement check required` |
| **M04-G02** | `#186` (`M04.01`) | **Qualified Privacy, Commercial & Marketing Counsel** (admitted in WA/US and covered markets) | Written legal disposition bound to exact SHA covering: Phase 2 privacy notice updates, CRM/scheduler DPA incorporation, controller-carve-out acceptability (e.g., HubSpot/Attio/Microsoft/Cal.com), US/cross-border transfer mechanism, CAN-SPAM/TCPA/SMS & recording rules, and formal disposition of vendor recycle-bin/backup purge windows vs the 30-day processor target and 35-day `C2` backup schedule. | **90 days** for vendor legal/DPA terms or counsel-set expiry; immediate on new market, channel (SMS/recording), AI/enrichment toggle, or DPA change. | `Open — counsel-disposition required` |
| **M04-G03** | `#186` (`M04.01`) | **Designated Data/Experience Operator + Cyrus Jamula** | Sanitized disposable-account test packet proving: phishing-resistant admin MFA, least-privilege seat isolation, recording/transcription/SMS/enrichment disabled by default, complete CSV/JSON/API export + isolated sample re-import, single-subject permanent purge without shared-mailbox destruction, Section 1.2 WCAG 2.2 AA hands-on check (NVDA, iOS/macOS VoiceOver, keyboard, 400% `320 CSS px` reflow), zero `www/` third-party scripts, and live test of the equal-service direct-email fallback. | Annual exit/restore drill + immediate re-test on booking template, provider UI, or mailbox change. | `Open — unverified (requires disposable account test)` |
| **M04-G04** | `#187` (`M04.02`) | **Acquiring Bank / Payment Brands + PCI SSC QSA** (or acquirer-accepted ISA) | Written merchant-validation and PCI DSS v4.0.1 SAQ scope determination (confirming SAQ A or required questionnaire for the exact full-page HTTPS redirect architecture), verified payment-page/DNS/script inventory showing zero PAN/CVC or payment scripts on Jamula origins, and current processor Attestation of Compliance (AOC). | Annual PCI validation cycle (or acquirer cadence) + immediate re-review on processor, redirect flow, DNS, CSP, or PCI DSS version change. | `Open — acquirer/QSA-disposition required` |
| **M04-G05** | `#187` (`M04.02`) | **Qualified Payments, Consumer-Protection & Sanctions Counsel** | Written legal approval bound to exact SHA covering: processor + accounting terms and DPAs, ROSCA/state recurring-retainer auto-renewal disclosures and affirmative assent, cancellation/refund/dispute terms, bearer-link handling, and OFAC/sanctions/KYC obligations. | **90 days** on processor terms or counsel-set expiry; immediate on recurring billing model, refund term, or jurisdiction expansion. | `Open — counsel-disposition required` |
| **M04-G06** | `#187` (`M04.02`) | **Active CPA** (Washington & multistate technology-services tax/accounting qualification) | Signed tax and accounting memorandum + verified chart-of-accounts mapping covering: authoritative general ledger selection (`QBO` / `Xero`), Washington B&O and 2025 WA IT/software retail sales-tax treatment, multistate nexus/sourcing, deposits/retainers revenue recognition, gross-vs-net fee booking, partial payments, ACH returns, credit memos, chargebacks, and daily 3-way reconciliation sign-off rules. | CPA-specified filing/review cadence + immediate re-review on new state nexus, service taxability change, or fee/processor change. | `Open — CPA-disposition required` |
| **M04-G07** | `#187` (`M04.02`) | **Washington-Licensed Commercial Insurance Broker** | Written coverage gap memo, quotes, and bound policy evidence (or Cyrus's documented risk-acceptance decline) covering tech E&O, cyber/privacy, social-engineering/crime, and payment/PCI exclusions for Phase 2–4 operations (independent of `M04-G04` QSA review). | Policy renewal and every phase, contract-limit, or payment-volume band (`L1` -> `A1` -> `G1`) expansion. | `Open — broker-disposition required` |
| **M04-G08** | `#187` (`M04.02`) | **Designated Payment Operator + Independent Reconciliation Reviewer + Cyrus Jamula** | Sanitized test-mode / sandbox execution log verifying: bearer/hosted invoice expiry, partial-payment quarantine, simulated `T+4` ACH return reversal, refund + credit-memo pairing, dispute quarantine, `automatic_payout_id` and balance-summary tie-out to synthetic bank lines, automated zero-PAN/CVC log/repo scan, WCAG 2.2 AA hosted-page + non-card ACH/wire fallback check, dated US fee/accounting seat quotes, and funded Phase 4 labor/coverage model. | **30 days** for commercial fee/seat quotes; monthly reconciliation/webhook exercise once live. | `Open — unverified (requires disposable sandbox test & quotes)` |
| **M04-G09** | `#193` (`M04.99` Milestone Closure) | **Cyrus Jamula** (Owner, after `M04-G00` through `M04-G08` are recorded) | Final exact-SHA owner sign-off in `docs/decisions/approvals.md` approving the completed DPA register, published privacy notice, CRM/scheduling export & deletion runbook, processor-to-accounting-to-bank reconciliation runbook, named operator + independent reviewer roster, and production go-live authorization closing `#186`, `#187`, and `#193`. | Any new commit to governing runbooks/notices, vendor/plan switch, or `>25%` 2-month workload band shift per `RWL-2026-08-25.3`. | `Open — blocked on M04-G00 through M04-G08` |
