# Visitor comprehension and inquiry evidence (#254)

**Issue:** [#254](https://github.com/Jamula/Jamula-www-Website/issues/254)

**Date:** `2026-12-21 UTC`

**Candidate:** Historical baseline `e017603569d738c48d4da210504c82b55c93ae15`; the updated implementation and fixture from [PR #278](https://github.com/Jamula/Jamula-www-Website/pull/278) merged to `main` at `16d031a53986748f32d9882c01e599c7ec8518e2`. This is not the deployed `v0.1.1` revision or an owner approval. Record the exact artifact used for manual checks.

**Scope:** Current owner-approved homepage and direct-email path; J-01 and the applicable current J-02 direct-email path in [acceptance journeys](acceptance-journeys.md). The historical contact-form/anti-spam fixture is out of scope.

## Repository-side evidence

The historical candidate homepage and publication manifest were byte-identical to live
[`v0.1.0`](https://github.com/Jamula/Jamula-www-Website/releases/tag/v0.1.0)
(`e753976bed605d3a59a1d971a57ff6f678e43a37`). The Git blobs are
`eb8d6b8ed64dd6e8e822d9c751f3d10999b3b861` (`www/src/pages/index.astro`) and
`7bf45adae310d4d6222edbd701b37ac81c3f1f51` (`www/src/content/publication-manifest.json`).
The [manifest](../../www/src/content/publication-manifest.json) binds the visible
link and fallback to `spam@jamula.net`; the link name is `Contact Jamula, Inc.`
This establishes the historical tested source and published wording, not mailbox
delivery or parity with the current PR. The [release gate](../operations/m01-release-gate-status.md)
records the current public release separately.

The opt-in [Chromium fixture](../../www/tests/visitor-journey.browser.mjs) ran
against a loopback static server with external browser requests blocked and
Chromium `160.0.4443.27` (installed Microsoft Edge executable; no manual
assistive technology). The current fixture passed `7/7` Node tests, including:

| Fixture | Observed result |
| --- | --- |
| `1280x720` and `320x640` CSS pixels, JavaScript enabled, reduced motion | From a fresh page, Tab focused `Skip to main content`, then `Jamula`, then `Contact Jamula, Inc.` in primary navigation. Enter on the shortcut targeted and visibly focused the existing inquiry link; Enter there activated `mailto:spam@jamula.net` only inside an intercepted click. The sequential homepage path still reaches the same link after the other header links and the re-read link. No mail was sent. |
| `1280x720` and `320x640` CSS pixels, JavaScript disabled | The `h1` exposed `AI strategy.`, `Custom software.`, and `Cloud consulting.`; the shortcut and inquiry use the same approved name, and the copyable fallback matched the manifest. The no-script analytics-off notice was visible, consent controls were hidden, and the keyboard shortcut focused the existing inquiry with its complete outline visible. No horizontal document overflow was observed. |
| `1280x720` and `320x640` CSS pixels, JavaScript both enabled and disabled | From `/tech/` in a fresh browser context, the header shortcut reached `/#contact` and focused the inquiry after the destination loaded. The `320` CSS-pixel viewport is 400%-equivalent reflow, not manual browser zoom; it checks link/fallback visibility, the complete focus outline and document overflow, not manual reflow or WCAG conformance. |

Run from the repository root after `npm --prefix www ci` and `npm --prefix www run build`:

```powershell
$env:JAMULA_BROWSER_EGRESS_ISOLATION_ACK = "1"
node --test www/tests/visitor-journey.browser.mjs
```

The acknowledgement is for independently enforced browser egress isolation; the
fixture itself restricts Chromium via a dead proxy, host resolver rules and
loopback-only Playwright request routing. The existing
[required PR workflow](../../.github/workflows/required-pr-validation.yml) also
runs it in its `--network=none` container alongside the existing automated
WCAG/CLS checks. The related static tests are
`node --test www/tests/homepage-contact.test.mjs www/tests/verify-wcag-cls.test.mjs`;
the historical baseline passed `10/10`; the current focused static suite is
recorded on the PR. No external email, live account,
analytics, or personal data was used.

## Outstanding issue gates

| Gate | Status / required action |
| --- | --- |
| Independent visitor comprehension | **Not executed.** Have a prospective visitor unfamiliar with the page identify the three offer categories and reach inquiry without instruction; record date, exact SHA, browser/OS, sanitized observations and tester. The automated heading assertion is not visitor comprehension evidence. |
| Manual screen reader | **Not executed.** Record NVDA/Firefox and VoiceOver/Safari, or explicitly owner-approved named equivalents with rationale. Capture heading/navigation/link name, focus behavior and visible/copyable fallback for each; do not treat Chromium automation as assistive-technology evidence. |
| Manual zoom/reflow | **Not executed.** Record 400% zoom and/or 320 CSS-pixel equivalent with actual browser/OS, focus/link name, fallback and any loss of content/function. The automated 320 CSS-pixel check alone does not close this gate. |
| Inquiry delivery | **Separate external gate.** The current inquiry address remains subject to `#181`/`#209`; do not mark delivery passed. The visible link and plain-text address match the publication manifest, but no email send was performed here. |
| Critical/high/task-blocking findings | **No automated defect found in this fixture; manual status unknown.** Record zero critical/high/task-blocking defects only after applicable manual checks, or link a focused remediation issue and keep `#254` open. No WCAG conformance or public wording change is claimed. |

The fixture and this packet do not replace the independently reviewed manual
evidence or Cyrus's phase disposition. The existing [production readiness
record](../operations/production-readiness.md) retains its separate automated
gate and limitations; do not duplicate it as manual evidence.

## Direct inquiry navigation gap and remediation

The primary navigation did not expose a direct inquiry route: a visitor had to
reach the end of the homepage or know the section order. The existing automated
fixture found the contact only after the header links and the lower-commitment
re-read link. The focused remediation reuses the already published visible
label `Contact Jamula, Inc.` as the first primary-navigation link and targets
the existing `mailto:` link through `/#contact`. The email, plain-text fallback
and analytics tracking are unchanged. The native fragment focuses the existing
link without JavaScript; scroll spacing keeps its outline clear of the viewport
edge at 320 CSS pixels. From another page the header still links to the home
inquiry target.

The browser fixture now checks the shortcut in Chromium at `1280x720` and
`320x640` CSS pixels, with JavaScript both enabled and disabled, and verifies
visible focus on the inquiry after Enter. It also starts directly at `/tech/`
in a fresh browser context and verifies that the same navigation link focuses
the inquiry after the destination document loads, without relying on prior
history restoration. The email activation remains intercepted in the fixture;
no email is sent. These checks are not independent visitor or manual
assistive-technology evidence and do not close `#254`.
