# URL routing inventory

**Observed 2026-12-21 UTC.** This is a point-in-time inventory, not an
authorization to change DNS, hosting, redirects, or publication.
Accountable owner: Cyrus Jamula. Recheck and date this inventory after changes
to redirects, DNS, hosting, or destination access; if it has not been refreshed,
mark it stale rather than treating it as current. Record corrections or removal
requests in [#249](https://github.com/Jamula/Jamula-www-Website/issues/249).

## Main website

`jamula.net`, `www.jamula.net`, `jamula.com`, and `www.jamula.com` serve
the main website directly over HTTPS. On all four hosts, these routes returned
`200`:

| Route | Content |
| --- | --- |
| `/` | Home |
| `/privacy/` | Privacy notice |
| `/tech/` | Technology index |
| `/tech/evidence-gated-static-delivery/` | Technology article |
| `/llms.txt`, `/llms-full.txt` | LLM discovery |
| `/robots.txt`, `/sitemap-index.xml`, `/sitemap-0.xml` | Search discovery |
| `/release.json` | Release metadata |

For each of the four HTML page routes above, the canonical URL on every host
points to the matching `https://jamula.net/` URL and path. The live sitemap
includes the home page, privacy notice, technology index, and article. HTTP
requests to `/tech/?routing-check=1` returned `301` to HTTPS on the same
hostname, preserving the path and query. An unknown main-site route returned
`404`.

## Branded short links

`s.jamula.net`, `s.jamula.com`, and the fallback `jamula-links.pages.dev`
share the Cloudflare `jamula-links` Pages project. Each returned `200` at `/`.
HTTP on the two branded hosts returned `301` to HTTPS on the same hostname.

| Route | Observed response | Destination |
| --- | --- | --- |
| `/spellbook` | `302` | `https://spellbook-ag4.pages.dev/` |
| `/singapore` | `302` | Invitation-only; exact destination omitted from this inventory |

Both redirects preserve query strings. The root index publicly lists only
`/spellbook`; `/singapore` leads to an invitation-only destination. The
Spellbook destination returned `200`; the private Singapore destination was
deliberately not opened. The exact private destination is in the reviewed
redirect table; it is not reproduced here. A link does not approve publication
of private trip content.

Unknown paths and trailing-slash variants such as `/spellbook/` and
`/singapore/` returned `200` with the branded index fallback, not a `404` or
redirect. This records observed behavior, not a routing change.

The [production cutover run](https://github.com/Jamula/Jamula-www-Website/actions/runs/50700630422)
succeeded from protected `main` revision
`e017603569d738c48d4da210504c82b55c93ae15`; GitHub records
`cyrusjamula` as the manual dispatch actor. The run recorded prior production
deployment `1347c145-4277-4115-bb45-f89724319f87` before deploying and
reported new deployment `https://04065f4c.jamula-links.pages.dev`.
Its live verification passed for the root and both `302` destinations on all
three hosts without following redirect destinations. The rollback step was
not run; rollback is a separately authorized recovery action, not a cutover
prerequisite.

The existing Spellbook Git integration remains attached, with automatic
production and preview deployments disabled; the Pages project and custom
domains are preserved. [#249](https://github.com/Jamula/Jamula-www-Website/issues/249)
is closed after the owner's [separate recorded confirmation](https://github.com/Jamula/Jamula-www-Website/issues/249#issuecomment-7904582084)
for the reviewed delivery head below. The cutover run is deployment evidence,
not an approval record. [#281](https://github.com/Jamula/Jamula-www-Website/issues/281)
tracks ongoing verification independent of deployments. The source/workflow delivery
was [#259](https://github.com/Jamula/Jamula-www-Website/pull/259), whose final
reviewed head `80f0a3705aea53999a8ad7e3904a4704523778a1` merged as
`c5d5007cb024b69171bb04e8ec4f75f978896db5`. It closed implementation
issue [#253](https://github.com/Jamula/Jamula-www-Website/issues/253);
source-only [#250](https://github.com/Jamula/Jamula-www-Website/pull/250)
was closed as superseded (last head
`0cdf86af2e761793bbb18542474b4ba860719178`). The independent reviewer
commented on the final #259 head with no open findings; the PR's approval
field still says pending. The route-inventory PR
[#264](https://github.com/Jamula/Jamula-www-Website/pull/264) was separate
documentation, not a second cutover. See the
[short-link deployment and rollback runbook](../../shortlinks/README.md).

Ongoing drift detection is tracked in
[#281](https://github.com/Jamula/Jamula-www-Website/issues/281). The read-only
monitor is configured to run twice an hour on `main`, independently of
production deploys and the website uptime monitor. See the
[monitor triage and recovery runbook](../../shortlinks/README.md#drift-monitoring-and-triage).

## Proposed routes and app hostnames

`/games/`, `/games/stfc/`, `/games/spellbook/`, `/travel/`, and
`/travel/2026/singapore/` returned `404` on all four main-site hosts.
`spellbook.jamula.net` and `spellbook.jamula.com` did not resolve. These
are planned or example URLs, not deployed routes.

[ADR-007](../decisions/adr-007-independent-app-hostnames.md) proposes a
canonical `.net` hostname for independently deployed apps and a permanent
redirect from the matching `.com` hostname. It remains a proposal and does not
describe live app-domain routing.
