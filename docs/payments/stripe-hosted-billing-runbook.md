# Stripe hosted billing qualification and activation runbook

**Issue:** [#187](https://github.com/Jamula/Jamula-www-Website/issues/187)
**Status:** Repository configuration baseline and qualification packet only.
Stripe is not selected, no external account is opened or connected, and no
invoice, payment link, customer portal, webhook, payment, refund, dispute, or
ledger entry is created or authorized by this document.
**Official-source verification date:** 2026-12-12 UTC; shutdown controls
rechecked 2026-12-13 UTC; payment-count limits and current public Stripe
pricing/DPA rechecked 2026-12-21 UTC.

This runbook applies the existing
[Phase 4 payments evaluation](phase-4-evaluation.md) to Stripe Hosted Invoicing,
Payment Links, and Customer Portal without introducing Jamula-owned payment
middleware. It is issue spotting and an operational design, not legal, tax,
accounting, PCI, insurance, or merchant-acquirer advice.

## 1. Qualification outcome

Stripe satisfies the documentation-level mechanism needed for #187:

- Hosted Invoicing and Payment Links keep payment-data entry on Stripe-hosted
  HTTPS pages.
- The Dashboard can configure a Stripe-hosted customer portal for invoices,
  payment methods, and approved subscription actions.
- Stripe supplies itemized payout reconciliation data, including fields used
  to connect payout batches to individual transactions.
- The Stripe Connector by QuickBooks can import Stripe sales, refunds,
  payouts, adjustments, and related transaction data into QuickBooks Online
  for operator and CPA review.

Those facts establish a candidate, not an approval. The live-account,
commercial-contract, accounting, privacy, accessibility, PCI, insurance, and
professional gates remain open. Stripe and QuickBooks must not be treated as
the production choice until the applicable M08 gates below and
[M04 turnkey operations readiness](../operations/m04-turnkey-readiness.md)
are recorded with exact-artifact evidence. The historical `M04-G04` through
`M04-G08` labels refer to hosted-payment controls retained in that packet;
`M08-G09` is the separately scoped owner/readiness gate (historical alias
`M04-G09`). The current M04 `M04-G09` is CRM/scheduling only and is not
payment-specific authority or a prerequisite to activate M08.
M04 and M01 milestone completion are not prerequisites for M08 qualification.

### 1.1 Current #187 acceptance checkpoint (2026-12-21 UTC)

The qualification checkpoint was reviewed at
`0bc71dbc17caf37c53f0ff1a645d8317dd56dfe0`, including merged PR
[#236](https://github.com/Jamula/Jamula-www-Website/pull/236) (head
`1910219a137addc6bce921a45e09d48ef06f73f0`, merge
`0f67b1bbf661fd553552be3c73e6f2fecdad26e0`).
Its final review raised [the invoice Payment Link reuse finding](https://github.com/Jamula/Jamula-www-Website/pull/236#discussion_r4906934395).
The original `#187` issue and the [current M08 milestone](https://github.com/Jamula/Jamula-www-Website/milestone/8)
remain open. No selected vendor/accounting/bank path, DPA disposition, dated
Jamula quote, professional approval, `#255` rehearsal result, owner-authorized
production-readiness result, or Cyrus activation approval was found in those
issue/PR records, the [approval register](../decisions/approvals.md), or the
[professional review register](../legal/professional-review-register.md).
This checkpoint is repository preparation only; it does not close `#187`.

| #187 requirement | Current evidence / disposition |
| --- | --- |
| Hosted provider and accounting/bank path | **Blocked:** Stripe + QBO Connector are candidates only. Cyrus must select the provider, exact QBO company/edition/seats and bank/settlement account path, and name the operator and independent reviewer. |
| Commercial terms and DPA/privacy | **Blocked:** public Stripe price and DPA observations are not a dated Jamula quote or approved contract. Record exact products/plan/region, fees, seat/add-on cost, spend ceiling, accounting/bank terms and applicable DPA/privacy dispositions in a restricted evidence record. |
| Professional gates | **Blocked:** active Washington/multistate CPA, qualified payments/consumer/privacy counsel, acquirer/payment brands or QSA, and Washington-licensed commercial broker when applicable have not recorded dispositions; scope and conditions must be exact. |
| `#255` synthetic rehearsal | **Separate issue; not duplicated here:** [#255](https://github.com/Jamula/Jamula-www-Website/issues/255) owns invoice/Payment Link -> processor -> ledger -> bank, refunds, disputes, cancellation, replay, and accessible fallback evidence. The assignment is not a pass; sanitized evidence and independent review must be attached to `#187`. |
| Non-customer production readiness and activation | **Blocked:** after applicable gates and `#255` evidence, Cyrus must separately authorize a non-customer check of the exact selected production configuration, with real customers and live funds still disabled. Cyrus then records exact-SHA and separately scoped activation approval before live client payments. |

Merged [PR #280](https://github.com/Jamula/Jamula-www-Website/pull/280) also added a deterministic [M08 offline payment rehearsal
fixture](../../scripts/mbr/README.md#m08-offline-hosted-payment-fixture---verify-payment-rehearsal).
It checks synthetic payment-link limit/configuration, delayed original-payment
settlement, repeated event and export behavior, a distinct unpaid cancellation,
and optional three-way refund/dispute data; it does not perform a provider
rehearsal or test accessibility. The fixture explicitly records accessibility
as `not_tested`; the following gates remain separate and open.

The independently assigned `#186` and `#193` work is not duplicated here.
PR [#266](https://github.com/Jamula/Jamula-www-Website/pull/266) is
visitor-inquiry and disposable `v0.1.0` recovery evidence, not the M08
hosted-payment rehearsal. No live funds, accounts, secrets, or customer data
are authorized by this checkpoint.

## 2. Trust boundary and systems of record

```text
Executed contract / CRM
          |
Approved invoice or billable event
          |
          v
Accounting system of record (QuickBooks candidate)
  - invoice / credit / accounts receivable / tax / general ledger
  - operator approves imported processor transactions before posting
          ^
          | Stripe Connector candidate: sales, refunds, payouts, adjustments
          |
Stripe-hosted processor boundary
  - hosted invoice page / fixed Payment Link / customer portal
  - payment-method token / authorization / transaction / dispute
          |
          v
Stripe payout -> Jamula bank -> restricted bank evidence
          |
          v
Local zero-PAN verifier: sanitized processor + accounting + bank extracts
```

The static `www/` site is outside the transaction path. It may later link to a
reviewed Stripe-hosted URL using an ordinary HTTPS redirect; it must not embed
a Buy Button, Stripe Elements, an iframe, a payment form, a custom webhook
listener, a secret, or a `PaymentFacade`.

| Record | Authority | Jamula repository or website may retain |
| --- | --- | --- |
| Contract, project, and billable-event approval | Executed contract repository / CRM | Nothing, or an approved opaque reference outside the browser |
| Invoice, credit, tax, accounts receivable, and general ledger | Approved accounting system | No ledger database, transaction export, or financial document in Git |
| Hosted URL, payment method, transaction, subscription, and dispute | Stripe | No payment token, secret, full payment-method detail, or raw event |
| Cash settlement | Bank, after processor/accounting tie-out | No bank credential or statement in Git |
| Reconciliation result | Restricted operations archive | Opaque IDs and a signed decision record; no customer or payment export in this repository |
| Audit | Restricted append-only operations record | Event type, opaque references, UTC timestamps, result, and reason only |

The Stripe Connector is a data-transport candidate, not a ledger rule. Its
imports must be reviewed against the CPA-approved chart of accounts. It must
not silently decide revenue recognition, taxability, gross-versus-net fee
posting, refund accounting, or dispute treatment.

## 3. Proposed no-code configuration baseline

The settings below are the configuration packet to implement after Cyrus
authorizes a disposable Stripe test account and QuickBooks test/company
connection. They are deliberately data-minimizing and conservative; any
deviation requires a recorded decision and renewed professional review where
the relevant gate changes.

### 3.1 Account and operator controls

- Start in an isolated Stripe sandbox/test mode. No live-mode secret, bank
  account, customer, invoice, Payment Link, or production settlement is
  permitted by this repository change.
- Use named operator accounts with phishing-resistant MFA. Never use a shared
  Jamula administrator login. Separate the payment operator from the
  independent reconciliation reviewer.
- Grant each Stripe and QuickBooks seat the least role needed. Do not copy
  restricted keys, Dashboard sessions, recovery codes, OAuth tokens, connector
  secrets, or customer exports into Git, chat, issue comments, tickets, logs,
  browser automation traces, or source control.
- Keep test and live mode, account IDs, bank accounts, products/prices, customer
  records, webhook endpoints, and reporting periods physically and
  administratively separate.
- Disable instant payouts. Use automatic, scheduled payouts so the itemized
  payout reconciliation report can attribute included transactions.
- Configure USD as the initial settlement currency. Any additional currency,
  international card acceptance, or FX exposure requires a new written cost
  and professional review.

### 3.2 Hosted Invoicing

- Create invoices from approved billable events in the authoritative
  accounting system, then reproduce only the approved amount, currency, due
  date, line description, and opaque contract/invoice references in Stripe.
- Keep each invoice customer-specific. Do not publish hosted invoice URLs to a
  public page, shared repository, analytics event, referrer-bearing URL, or
  another tenant.
- Stripe-hosted invoice URLs are expiring links, not authentication. Stripe
  currently documents a 30-day post-due-date/finalization expiry, with no
  expiry longer than 120 days and recovery behavior that asks a customer to
  receive a new email. Operators must still treat possession of the link as
  sensitive and use the shortest operationally suitable validity.
- Disable partial payments by default. An authorized milestone deposit is a
  separate line or separately approved invoice, not an open-ended customer
  amount or an unexpected partial settlement. Any partial payment quarantines
  under the existing M04 runbook.
- Use processor-hosted receipts and a separately approved accounting invoice
  as the customer evidence. The browser return state is never proof of
  payment.
- Do not store PAN, CVC, bank account details, bank-login credentials, ACH
  authorization material, or full billing contact data in invoice metadata.
  Use opaque internal references only.

### 3.3 Payment Links

- Use Dashboard-created Payment Links only for a fixed, owner-approved product
  or scope and fixed amount/currency. Do not expose a customer-chosen amount.
- Share the link as an ordinary full-page HTTPS link. Do not install the Stripe
  Buy Button, JavaScript, iframe, hosted-fields script, or any Stripe code on
  a Jamula domain.
- Prefer customer-specific hosted invoice URLs for approved one-time invoices.
  If recurring retainers are approved later, use a fixed Billing price and
  cadence with affirmative terms assent; do not infer consent from repeated
  Payment Link use.
- Prefer the customer-specific Stripe-hosted invoice URL for an invoice.
  Payment Links are reusable by anyone possessing the link; a one-time price
  only makes the price non-recurring, not the link single-use. If a Payment
  Link is selected to settle a specific invoice, create a separate link for
  that invoice and set Dashboard **Limit the number of payments** to `1` before
  sharing it; verify the configured limit before delivery and prove automatic
  deactivation after completion in an authorized rehearsal. Never treat an
  unrestricted link as an invoice-specific payment method.
- Stripe counts a completed Checkout Session for the limit, not necessarily
  final settlement of a delayed payment. Do not reuse the link or collect
  again while a payment is pending; reconcile the original transaction and
  use the approved fallback or a fresh replacement only after the original
  attempt is resolved and duplicate risk is independently reviewed. An
  invoice-specific hosted URL and the accounting invoice reference remain the
  primary controls, not link possession or a browser confirmation.
- The proposed invoice-specific link must not become a public, shared, or
  reusable invoice payment route. Keep its bearer URL and opaque invoice
  reference in approved private delivery; never put them in public `www/`
  links, analytics, referrers, or repository evidence.
- Deactivate or replace a Payment Link when its description, price, cadence,
  refund/cancellation terms, tax posture, or contract basis changes.
- Do not place sensitive payment, customer, contract, or identity data in link
  descriptions, metadata, redirect URLs, query parameters, analytics
  parameters, or CRM-visible notes.

### 3.4 Customer Portal

- Configure the portal only through Stripe and use the Stripe-provided hosted
  access path. No Jamula API should mint portal sessions in the proposed
  zero-middleware design.
- Initially enable invoice-history and payment-method-update functions needed
  for support. Disable plan switching, quantity changes, pause, shipping
  address changes, and arbitrary add-ons.
- Subscription cancellation, proration, renewal timing, effective dates, and
  retry/dunning remain disabled until payments counsel and the CPA approve the
  exact recurring-retainer terms and accounting treatment.
- Show the approved cancellation, refund, privacy, and support terms. Re-test
  the hosted portal for keyboard, screen reader, zoom/reflow, language, and
  equivalent non-card fallback before publication.

### 3.5 Stripe Connector by QuickBooks

The connector is a proposed direct processor-to-accounting transport boundary.
It is not a custom Jamula service and it is not proof that QuickBooks has
posted a correct journal entry.

1. Owner selects the exact QuickBooks Online company, edition, region, seats,
   and Stripe test account. The repository receives no IDs, credentials, or
   OAuth token.
2. In an approved disposable rehearsal, install the official **Stripe
   Connector by QuickBooks** and capture the full requested scope/permission
   list before consent. Pause if the requested access is broader than required
   for reading transaction, refund, payout, adjustment, and invoice data and
   for the documented QuickBooks import workflow.
3. Confirm that imported sales, refunds, payouts, and adjustments appear in
   QuickBooks for operator review. The operator or CPA must categorize and
   approve each imported item under the signed chart-of-accounts mapping.
4. Use automatic payout grouping and the Stripe payout reconciliation report
   for the batch boundary. A connector-generated bank match is supporting
   evidence, never the sole control.
5. Record connector owner, version/name, install date, Stripe and QBO account
   labels outside the repository, last successful sync, failure alerts,
   disconnect procedure, retention/deletion behavior, and the permission
   refresh/renewal cadence in restricted operations evidence.
6. On provider outage or connector mismatch, pause automatic categorization,
   preserve the authoritative Stripe and accounting exports, and use the
   restricted manual reconciliation procedure. Never build a repository
   webhook relay, key store, or ad hoc synchronization script as a workaround.

## 4. Accounting mapping and daily reconciliation

The CPA must approve the final chart of accounts before any live use. The
minimum expected mapping is:

| Processor condition | Accounting state | Reconciliation rule |
| --- | --- | --- |
| Payment authorized or submitted but not settled | Keep invoice open or in approved settlement suspense; no earned-cash assumption | Do not mark ACH or other pending payment as paid |
| Settled invoice charge | Apply gross payment to the invoice; record processor fee under the CPA-approved fee policy | Stripe transaction identifier must map to the exact accounting invoice/payment entry |
| Stripe payout sent | Move the net batch from Stripe clearing to the expected bank settlement | `sum(itemized signed net) == payout net`; payout ID, account, currency, amount, and settlement window must agree |
| Bank deposit received | Match the payout reference and clear the expected bank-receivable amount | Amount and date alone are insufficient |
| Refund | Issue and link an accounting credit memo, then refund the exact original processor charge | Do not repeat an original processing fee that Stripe retained |
| ACH return | Keep `Accounts Receivable` open if no receipt was posted, or reverse a settled receipt once if already applied | Pending or failed ACH must not create a false reversal |
| Card/ACH dispute | Quarantine in the approved dispute/chargeback clearing account | Do not rely on customer-facing status; preserve scoped evidence and deadline |
| Connector or report mismatch | Quarantine, age, assign, and review independently | No last-write-wins or silent balancing adjustment |

The authoritative operating procedure is
[daily processor-to-accounting-to-bank reconciliation](../operations/m04-turnkey-readiness.md#23-daily-processor-to-accounting-to-bank-reconciliation-checklist-and-exception-quarantine-matrix).
Run the local-only verifier against sanitized files kept outside Git:

```powershell
dotnet run --project scripts\mbr\JamulaMbr.csproj --configuration Release -- --verify-reconciliation .local\reconciliation-sample.json
```

The verifier is supporting control code, not proof of source-account or live
merchant provenance. The reconciler and independent reviewer must verify Stripe
account/mode, QBO company, bank account, contiguous prior cutoff, and carried
forward pending/in-transit/open exceptions against the authoritative exports.
Relative CLI paths are resolved from `scripts/mbr/`; use an absolute path for
an extract elsewhere.

## 5. Disposable rehearsal evidence required before activation

After, and only after, the applicable owner and legal/professional
pre-authorization is recorded, execute a test-mode rehearsal with synthetic,
non-personal data:

- [ ] Phishing-resistant operator MFA, least-privilege roles, and distinct
      independent-reviewer access.
- [ ] Stripe-hosted invoice URL and fixed Payment Link render on an HTTPS
      Stripe origin; no Stripe script, payment field, or embedded form exists
      on any Jamula origin.
- [ ] A distinct invoice-specific Payment Link has a completed-payment limit
      of `1`; a second visit after completion cannot collect again. Record
      its deactivated state and independently verify the corresponding
      invoice cannot be paid twice. A pending delayed payment must not trigger
      a replacement charge while its original transaction remains unresolved.
- [ ] Invoice URL expiry/recovery, customer scope, invoice/Payment Link
      deactivation, and payment-return state are verified.
- [ ] Supported test payment, pending ACH, refund, dispute, ACH return, and
      payout scenarios are created without production bank or customer data.
- [ ] A synthetic emergency shutdown proves previously sent open hosted
      invoices become non-payable, affected subscriptions stop generating and
      retrying invoices, and inactive Payment Links cannot start a new
      payment while the void/cancellation/accounting audit trail is retained.
      The offline fixture requires an explicit unpaid starting state and rejects
      current or prior settled processor charges for the cancellation invoice
      when supplied; absent reconciliation is not proof that an invoice is unpaid.
- [ ] Stripe Connector by QuickBooks imports each synthetic transaction
  exactly once; QuickBooks categorization, credit-memo pairing, retained-fee
  treatment, and bank-feed match are reviewed by the CPA.
- [ ] Stripe itemized payout report and QBO postings tie to synthetic bank
  settlement under the one-currency, contiguous-cutoff rules.
- [ ] `--verify-reconciliation` exits `0` for a clean sanitized extract and
      emits `SEV-1` without echoing input for a prohibited-data drill.
- [ ] `--verify-payment-rehearsal` validates the checked-in synthetic fixture;
      record that as offline control evidence only. Independently verify real
      provider delivery, the same-invoice original-payment tie, deactivation,
      second-visit rejection, delayed-payment behavior, and no duplicate export
      posting in the separately authorized disposable rehearsal. Do not report
      a passing offline fixture as hosted payment or accessibility evidence.
- [ ] Full hosted invoice, Payment Link, and portal journeys pass the approved
      keyboard, NVDA/VoiceOver/JAWS, forced-colors, 400% zoom, and 320 CSS
      pixel reflow matrix; a CPA-approved non-card fallback has equal service.
- [ ] Structured export contains the documented customer/invoice/payment/
      refund/dispute/payout/accounting mapping; connector revocation, Payment
      Link/portal disablement, and test-company teardown are verified.
- [ ] No PAN, CVC, bank credential, secret, email, customer export, financial
      statement, raw webhook, or connector token reaches Git, `www/`, logs,
      analytics, CRM notes, tickets, CI artifacts, backups, or the AI corpus.

Store the dated screenshots, exported records, permission captures, hashes,
review notes, and sign-offs in the restricted operator/governance store. Commit
only this public runbook and synthetic source code/test fixtures that contain no
customer, account, or payment data.

## 6. Production activation blockers

All rows below are blockers, even if the repository and sandbox checks pass.
Evidence must identify approver qualification, exact artifact/PR SHA,
prerequisites, outcome, conditions, date, expiry, and re-review trigger.

| Gate | Required human action | Current disposition |
| --- | --- | --- |
| Vendor and accounting selection | Cyrus approves Stripe as the processor, the exact QBO company/edition/seat plan, Stripe Connector permissions, test/live account ownership, spend ceiling, served markets, and named payment operator + independent reviewer | **Open — no selection or account approval** |
| M08 operational support (historical `M04-G00`) | Cyrus verifies a commercially permitted support/fallback path for payments; M01 milestone completion is not a dependency for M08 qualification | **Open — no payment support path verified** |
| `M04-G04` | Acquirer/payment brands or a qualified QSA records the PCI DSS v4.0.1 SAQ scope/AOC requirements for the exact redirect and connector architecture | **Open — exact merchant flow unreviewed** |
| `M04-G05` | Qualified payments/consumer/privacy counsel approves Stripe/QBO terms, DPA roles/transfers, recurring assent, cancellation/refund, bearer-link, sanctions/KYC, and privacy notices | **Open — counsel disposition absent** |
| `M04-G06` | Active Washington/multistate-qualified CPA signs the tax, gross-versus-net, fee, deposit/retainer, revenue-recognition, refund, dispute, and chart-of-accounts memorandum | **Open — CPA disposition and mapping absent** |
| `M04-G07` | Washington-licensed commercial insurance broker documents applicable cyber/E&O/crime/payment exclusions, limits, and quotes | **Open — broker disposition absent** |
| `M04-G08` / `#255` | Authorized payment operator and independent reviewer complete the disposable test, direct connector, payout, accessibility, export, zero-PAN, and CLI rehearsal; `#255` owns rehearsal delivery and `#187` records the evidence | **Open — offline verifier and synthetic fixture only; no external `#255` result or independent review recorded** |
| Funding and coverage | Cyrus funds the separated 24x7 payment/accounting/fraud response model and reconciliation labor; current workload cost sensitivities are not approval | **Open** |
| `M08-G09` readiness / activation (historical alias `M04-G09`) | Cyrus separately authorizes a non-customer production-configuration readiness check, then signs the exact final artifact SHA and records explicit live activation scope only after all prior evidence is complete; current M04 `M04-G09` is not an M08 gate | **Open — no production-readiness or activation approval; live client payments prohibited** |

No repository commit, public Stripe URL, Dashboard sandbox, or successful test
settlement can waive these gates. A live customer payment remains prohibited
until all applicable professional and owner approvals are recorded in
[approval register](../decisions/approvals.md) and
[professional review register](../legal/professional-review-register.md).

### 6.1 Owner-authorized non-customer production-readiness check

This is a separate M08 `#187` gate, not the `#255` sandbox rehearsal and not
authority to accept live funds. Once applicable professional gates and
`#255` independent evidence exist, Cyrus must separately authorize the exact
selected production configuration, account/plan scope, operator, independent
reviewer, UTC window, synthetic data and spend ceiling (zero live funds).
Record the approval and output in the restricted evidence store; never put
account identifiers, bank data, customer exports, or credentials in Git.

1. Verify the named production account/mode and ownership, least-privilege
   operator/reviewer separation, phishing-resistant MFA, support and 24x7
   coverage, exact accounting/bank path and connector permissions.
2. Confirm the static `www/` boundary, full-page Stripe HTTPS destinations
   only, fixed invoice-specific link controls, and the approved accessible
   non-card fallback; do not publish any live checkout or invoice URL from
   this repository change.
3. With synthetic, non-customer data only, verify processor/accounting/bank
   provenance and report access, reconciliation continuity, failure handling,
   and restricted retention/teardown evidence. Do not claim a production
   settlement from a sandbox report or from a passing offline CLI.
4. Record UTC time, exact artifact PR head and affected Git blob OIDs, evidence
   references/hashes, independent reviewer disposition, blockers and expiry.
   Cyrus must then separately approve exact-SHA live activation scope,
   conditions, and re-review triggers in the [approval register](../decisions/approvals.md);
   any new commit invalidates an exact-SHA approval.

## 7. Shutdown and exit

At first sign of credential compromise, unexpected account/mode use,
reconciliation break, connector drift, unsupported access scope, privacy/legal
change, or unstaffed incident coverage:

1. Start the incident record and suspend new billing: disable affected Payment
   Links and customer self-service actions, stop new invoice sends, and prevent
   creation of new subscriptions or replacement hosted links.
2. Under the pre-approved incident authority and CPA/counsel disposition,
   make previously sent unpaid hosted invoices non-payable in the Stripe
   Dashboard. Void affected `open` or `uncollectible` invoices rather than
   deleting their audit records; delete a never-finalized `draft` only when
   the approved procedure permits it. The hosted page then remains reachable
   but identifies a voided invoice and cannot collect payment. Never void a
   settled or paid invoice: use the approved accounting credit-memo and refund
   procedure for a completed payment.
3. Cancel every affected non-cancelled subscription immediately in the Stripe
   Dashboard with the CPA/counsel-approved proration and final-invoice choice.
   Cancellation stops future subscription invoice generation, but Stripe can
   still expose previously created unpaid invoices for manual collection.
   Therefore, cancel first, then void every remaining affected open/unpaid
   invoice. Pausing subscription payment collection alone is insufficient:
   invoices created before the pause can continue to be retried unless they
   are voided.
4. Independently verify in the Dashboard and exports that every affected
   subscription is `canceled` with no next invoice or retry scheduled, every
   affected unpaid hosted invoice is voided/deleted under the approved policy,
   every Payment Link is inactive, and no portal action can recreate a charge
   or subscription. A previous hosted URL, invoice number, subscription ID,
   or Dashboard screenshot is evidence only after the underlying payable state
   is checked.
5. Reconcile and preserve the restricted Stripe, accounting, and bank
   evidence. Record the void/cancellation IDs, operator, UTC time, reason,
   approver, customer notice, and Stripe-to-QBO disposition; update the
   authoritative accounting ledger under CPA instruction without deleting
   the original invoice/receipt audit trail. Do not copy raw payment
   credentials.
6. Quarantine open transactions, payouts, refunds, disputes, and sync
   failures; assign a reconciler and independent reviewer.
7. Suspend the connector rather than creating a replacement custom service.
8. Obtain counsel/CPA/acquirer disposition and Cyrus restart authorization.

For exit, export and reconcile all required records, complete outstanding
payouts/refunds/disputes, provide a supported customer payment-method re-entry
plan, revoke connector/OAuth access, deactivate links/portal, close the
processor configuration, and record provider deletion/closure evidence. Stored
payment credentials are not assumed portable; customer re-entry is handled on
the replacement provider, never in Jamula systems.

## 8. Dated official-source register

Dynamic Stripe commercial observations expire after 30 days. Legal/security
terms expire after 90 days or immediately on a vendor, plan, region, product,
or account change.

| ID | Official source | Verified claim and limitation (date in row where later) |
| --- | --- | --- |
| `STR-01` | [Stripe Invoicing](https://docs.stripe.com/invoicing) and [hosted invoice page](https://docs.stripe.com/invoicing/hosted-invoice-page) | Stripe can create and send a unique Stripe-hosted invoice URL without custom implementation. The URL is sensitive, expiring, and not an authenticated Jamula session. This does not prove accessibility, accounting, or approval. |
| `STR-02` | [Create a Payment Link](https://docs.stripe.com/payment-links/create), [compare Invoicing and Payment Links](https://docs.stripe.com/payment-links), and [limit payment-link use](https://docs.stripe.com/payment-links/customize#limit-the-number-of-times-a-payment-link-can-be-paid) | Rechecked 2026-12-21 UTC. A Dashboard-created link redirects to a Stripe-hosted page; one-time price is non-recurring, not single-use. Stripe distinguishes reusable links from customer-specific invoices and documents **Limit the number of payments**: set `1` for an invoice-specific link; deactivation is tied to a completed Checkout Session, not necessarily final delayed-method settlement. An embed/Buy Button is outside this baseline. |
| `STR-03` | [Configure the customer portal](https://docs.stripe.com/customer-management/configure-portal) | The Dashboard can configure invoice history and selected billing/payment/subscription actions; no Jamula-hosted implementation is required to configure them. Exact customer-access and accessibility behavior still require a sandbox test. |
| `STR-04` | [Stripe payout reconciliation report](https://docs.stripe.com/reports/payout-reconciliation) | The itemized CSV export includes payment, refund, dispute, fee, and other balance transactions and can include custom metadata to match accounting records. It supports, but does not replace, accounting and bank review. |
| `STR-05` | [Stripe US pricing](https://stripe.com/pricing) | US public observations checked 2026-12-12 and rechecked 2026-12-21 UTC include domestic cards `2.9% + $0.30`, ACH Direct Debit `0.8%` with a `$5.00` cap, Invoicing `0.4%` per paid invoice and recurring Billing `0.7%`; international/FX, dispute, and payout terms remain separately applicable. Public observations are not a dated Jamula quote; recheck at checkout and obtain written terms. |
| `STR-06` | [Stripe Data Processing Agreement](https://stripe.com/legal/dpa) | Rechecked 2026-12-21 UTC; the page still shows `Last updated: September 28, 2026`. It describes Stripe processing and independent-controller purposes, including fraud, security, legal/KYC, and product improvement uses, plus transfer/subprocessor obligations. Counsel must determine applicability and acceptability. |
| `STR-07` | [ACH Direct Debit payments](https://docs.stripe.com/payments/ach-direct-debit) | ACH disputes are final and generally can be raised for up to 60 calendar days on personal accounts or 2 business days on business accounts. Pending/returned ACH remains a reconciliation and accounting gate, not proof of final cash. |
| `STR-08` | [QuickBooks Online Stripe app](https://marketplace.stripe.com/apps/quickbooks-online) | The 2026-12-12 UTC prior observation recorded advertised import of Stripe sales, refunds, payouts, and adjustments plus payout linkage. The 2026-12-21 UTC recheck returned only a marketplace loading message, not product evidence; that is not a current verification or an availability claim. App availability, requested permissions, region/account fit, sync completeness, and accounting correctness remain unverified until owner-authorized sandbox execution. |
| `STR-09` | [How invoicing works](https://docs.stripe.com/invoicing/overview) | Rechecked 2026-12-13. A finalized open or uncollectible invoice can be voided instead of deleted; a void is terminal, remains available as an audit record, is treated as zero-value, and is not payable. The hosted page remains accessible and displays the voided state. |
| `STR-10` | [Cancel subscriptions](https://docs.stripe.com/billing/subscriptions/cancel) | Rechecked 2026-12-13. Dashboard cancellation takes effect immediately by default and stops new subscription invoices; cancellation sets existing open and draft subscription invoices to no automatic advance, but manual collection remains possible, so unpaid invoices require separate disposition. |
| `STR-11` | [Pause payment collection](https://docs.stripe.com/billing/subscriptions/pause-payment) | Rechecked 2026-12-13. Pausing collection is not a shutdown control: Stripe states that invoices created before the pause continue to be retried unless they are voided. |

See [M04 source and cost evidence](../operations/m04-turnkey-readiness.md) for
the existing detailed rate worksheet, professional requirements, exception
matrix, and cost/labor separation.
