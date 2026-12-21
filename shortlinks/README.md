# Jamula branded short links

This repository owns the redirect table for `s.jamula.net` and `s.jamula.com`.
It is independent of the Azure `www/` artifact. The existing `jamula-links`
Cloudflare Pages project is preserved; no DNS migration or project recreation is
needed. See the [URL routing inventory](../docs/operations/url-routing.md) for
dated live cutover evidence, host behavior, and observed fallback routes.

| Path         | Status | Destination                                  |
| ------------ | ------ | -------------------------------------------- |
| `/spellbook` | `302`  | Existing Spellbook Pages app                 |
| `/singapore` | `302`  | Existing invitation-only Singapore trip site |

The root index lists only `/spellbook`. The private trip is not advertised and
its destination remains responsible for sign-in and invitations. Do not add
personal data, secrets or signed URLs to this component.

## Repository validation

```sh
node --test shortlinks/shortlinks.test.mjs .github/scripts/shortlinks.test.mjs
```

The static output is `shortlinks/public`; it has no dependency installation or
build step. The redirect table is the source of truth for live verification.

## Drift monitoring and triage

**Short-link drift monitor** runs at `:17` and `:47` UTC on `main` and can
also be dispatched from `main` without deploying. GitHub may delay scheduled
runs. The same check can be run from a reviewed checkout with
`node .github/scripts/shortlinks.mjs monitor`. It needs no Cloudflare account,
token, or deployment environment.

The monitor checks the branded index, both `302` destinations, and preservation
of a synthetic query on `s.jamula.net`, `s.jamula.com`, and the Pages fallback.
It never follows redirects. A failure marks the Actions check red and identifies
the affected host and route without including destination URLs or query values.

The release/monitor maintainer owns triage: rerun the read-only check, compare
the failing host with the Pages fallback, and compare the reviewed redirect
table with the recorded production deployment. Record the failing host/route
and Actions run link, not the raw `Location` header. If a known bad Pages
deployment caused drift, escalate to Cyrus for separately authorized rollback
or redeploy via the workflow below, then rerun the monitor. If only a custom
hostname fails, check domain and TLS status read-only before escalating to
Cyrus; do not change DNS, Cloudflare settings, or trip access as part of triage.
An intentional rollback to older routes may still fail the monitor against
`main`; document the expected drift until the intended routes are restored.

## Manual production and rollback

The `Jamula short links` workflow is manual-only on protected `main`. It checks
the exact current main SHA, the existing Pages project, both custom domains and
disabled automatic Git deployments before publishing. The Git integration may
remain connected to Spellbook, but automatic production and preview deployments
must be disabled; Wrangler uploads the reviewed website-repository source.

Cyrus must separately configure the GitHub environment `shortlinks-deployment`
with the intended approval protection and:

- `CLOUDFLARE_API_TOKEN`: a Cloudflare token with Pages Write permission for
  the existing project/account; never commit it.
- `CLOUDFLARE_ACCOUNT_ID`: an environment variable or secret containing the
  account ID for `jamula-links`.

In Cloudflare, preserve the project ID and custom domains. Under **Settings >
Build > Branch control**, disable automatic production deployments and set
preview branches to **None**. If the project cannot meet this contract, stop
for an owner decision; do not reconnect Git directly, recreate the project or
change DNS to bypass it.

Dispatch `deploy` from `main` only after separate Cyrus authorization. The
workflow records the prior production deployment UUID, deploys the exact SHA
with pinned Wrangler `4.173.1`, and verifies HTTP `302` without following
destinations on `jamula-links.pages.dev`, `s.jamula.net` and `s.jamula.com`.
For rollback, dispatch `rollback` with a retained successful production UUID.
An optional expected-current UUID prevents concurrent rollback drift. Rollback
verification captures `/spellbook` from the selected deployment before rollback
and compares its SHA-256 digest on live hosts, not the current checkout; `/singapore`
is not required on an older deployment that predates that route.

Cloudflare retains production deployments for rollback subject to its retention
rules (older than 30 days except the 100 most recent and current production
deployment). The workflow persists the SHA, project, environment and prior ID
in the GitHub run summary before cutover. No live
Cloudflare mutation is authorized by repository changes, CI or PR merge.
