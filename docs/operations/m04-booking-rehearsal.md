# M04 offline booking and CRM rehearsal

**Issues:** [#186](https://github.com/Jamula/Jamula-www-Website/issues/186) qualification,
[#256](https://github.com/Jamula/Jamula-www-Website/issues/256) synthetic rehearsal, and
[#193](https://github.com/Jamula/Jamula-www-Website/issues/193) parent gate.
**Status:** Repository fixture and offline verifier only; no vendor is selected, no live
account or mailbox delivery is verified, and no production activation is authorized.
See the [M04 acceptance matrix](m04-acceptance-matrix.md) for the owner and professional
gates and the [turnkey configuration and operating runbook](m04-turnkey-readiness.md).

## Executable offline evidence

From the repository root, run:

```sh
node www/scripts/booking-rehearsal.mjs --fixture
node www/scripts/booking-rehearsal.mjs --verify www/tests/fixtures/m04-booking-rehearsal.json
node --test www/tests/booking-rehearsal.test.mjs
```

The test also runs from `www/` as `node --test tests/booking-rehearsal.test.mjs`,
matching the website CI working directory.

The first two commands return `status: "valid"` and `liveVerification: "not-performed"`.
The input is local JSON only; the verifier makes no HTTP calls, connects no provider,
does not send email, and does not change `www/` runtime or static routes. The checked-in
fixture uses opaque IDs and `fallback@example.test`; it contains no real mailbox, credential,
vendor account, or personal data. The domain is reserved for testing and must not be
published as an operational fallback. Keep vendor snapshots and real evidence outside
the repository; if supplying a local live-sandbox packet, reference sanitized opaque
evidence IDs instead of raw provider data, tokens, names or real addresses.

The verifier rejects unknown fields without echoing their names, non-UTC or invalid timestamps, non-FIFO event order,
duplicate event IDs, booking lead times under 24 hours, overlapping confirmed slots,
conflicts without an earlier confirmed booking, mismatched cancellations, missing
booking/reschedule/cancel/conflict scenarios, follow-up predating confirmation, incomplete or changed CRM export/reimport
rows, marketing consent conflated with follow-up, subject deletion affecting the control
subject or shared mailbox, and a backup beyond 35 days. It also fails closed when live
evidence is claimed by an offline fixture or a live-sandbox packet leaves required
controls (including subject/backup purge and provider exit) unpassed. It does not verify the truth of external evidence references, an
operator's assertion, vendor capability, accessibility conformance, mailbox delivery,
or provider purge. Live-sandbox mode requires named **candidates**, not a final selection.

The fixture demonstrates an earlier email winning a shared slot over a later web
request, a different confirmed slot, email rescheduling, and cancellation shortly before
the meeting. A reschedule may overlap the subject's own active slot, but not another
subject's slot; a conflict leaves the old reservation active. The cancellation does not
require a new 24-hour lead time. The fixture
also verifies that a second subject survives single-subject deletion and that a
shared mailbox is preserved. The existing [homepage contact fixture](../../www/tests/homepage-contact.test.mjs)
is separate: it tests the approved static email link/copyable fallback, not live delivery.
The existing [visitor browser fixture](../../www/tests/visitor-journey.browser.mjs) is
also separate: it intercepts inquiry activation; it does not send email or test a
scheduler or CRM. Neither substitutes for this rehearsal's external evidence.

## Safe public candidate evidence

Read-only official-source checkpoint: **2026-12-21 UTC**. No account was opened and
no candidate was selected; all commercial terms, controls and live behavior remain
subject to authorization and proof. The public pages below supplement the prior
[December 20 checkpoint](m04-acceptance-matrix.md#41-dated-official-source-checkpoint-2026-12-20-utc).

| Official source | Verified narrow claim | Action / boundary |
| --- | --- | --- |
| Cal.com, [pricing](https://cal.com/pricing), live; US public USD page | `Individuals` is free for one user; conflict checking, cancellation, rescheduling and `Requires confirmation` are listed as available on that plan. | Materially actionable scheduler candidate, not selected: owner-approved disposable testing could exercise confirmation-mode FIFO, calendar conflicts and fallback. The scheduler fee is separate from required commercial mailbox entitlement. Recheck by `2027-01-20 UTC` or on change. |
| Cal.com, [Get all bookings](https://cal.com/docs/api-reference/v2/bookings/get-all-bookings.md), API `2026-05-01` | `GET /v2/bookings` uses cursor pagination; caller must pass `cal-api-version: 2026-05-01`; `BOOKING_READ` OAuth scope is required when using OAuth. The `status` filter accepts a single status; separate calls must be merged when multiple specific statuses are needed. | Candidate-specific offline preparation can define export completeness and pagination tests; API access, exact Free entitlement, full field/consent/cancellation history, re-import and exit still require a disposable account. Recheck by `2027-01-20 UTC` or on API/plan change. |
| Cal.com, [Manage a booking](https://cal.com/help/bookings/manage-a-booking), live help | `Delete booking` permanently removes a booking without notifying attendees; cancel or request reschedule first if notification is required. `Unconfirmed` bookings have a confirm/reject action. | Documented candidate-specific deletion risk; never use provider deletion as attendee notification. Verify subject-specific purge and retained-data behavior in an authorized disposable tenant. Recheck by `2027-03-21 UTC` or on change. |
| Cal.com, [Terms v2.0](https://cal.com/terms) and [DPA v2.3](https://cal.com/dpa), effective `2026-11-01` | Terms permit internal business use; DPA applies to every account/plan and separates customer-data processing from Cal.com's controller purposes. | Counsel must disposition the exact plan and terms, region/transfer and 90-day normal processor-data deletion versus Jamula's 30-day target; existing candidate research remains unranked. Recheck by `2027-03-21 UTC` or on terms/region/plan change. |

## Remaining evidence and owners

| Issue | Independent work available now | Owner / external action still required |
| --- | --- | --- |
| [#186](https://github.com/Jamula/Jamula-www-Website/issues/186) | Offline fixture and dated public candidate evidence above; no duplicate qualification packet. | **Cyrus:** approve bounded candidate scope, dated US quote/plan and commercial entitlement (M365 Business Basic/Standard or written Microsoft commercial-use confirmation; existing faculty/nonprofit SKUs do not authorize commercial use), named data owner, staffing and default-off policy; select only after evidence review. **Qualified counsel:** exact DPA, controller carve-outs, region/transfer and purge disposition. |
| [#256](https://github.com/Jamula/Jamula-www-Website/issues/256) | Offline booking/CRM validation; not a live synthetic rehearsal. | **Cyrus:** authorize disposable candidates/accounts and name the operator. **Operator:** run the real scheduler/CRM journeys, sanitized MFA/least-privilege/default-off evidence, complete export and reimport, subject purge/retained-record/backup/provider-exit proof, manual keyboard/NVDA/VoiceOver/reflow and fallback. **Cyrus/operator:** independently verify a commercially permitted equal-service mailbox and round-trip delivery; M01 milestone completion is not required. |
| [#193](https://github.com/Jamula/Jamula-www-Website/issues/193) | Parent remains open; offline validation is not approval. | **Cyrus:** approve final vendors/accounts, DPA/privacy/export-deletion artifacts and named operators, exact final PR head/affected Git blob OIDs and explicit activation scope after #186/#256 evidence and applicable professional disposition. Separately authorize a non-customer production-readiness check. No live customers, DNS/account mutation, spend or public booking URL are authorized here. |

[#187](https://github.com/Jamula/Jamula-www-Website/issues/187) and
[#255](https://github.com/Jamula/Jamula-www-Website/issues/255) are separate M08
payment work, not a dependency or part of this fixture.
