# URL routing inventory

**Observed 2026-12-21 UTC.** This is a point-in-time inventory, not an
authorization to change DNS, hosting, redirects, or publication.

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
| `/singapore` | `302` | `https://singapore-trip-december-2026.cyrusj.chatgpt.site/` |

Both redirects preserve query strings. The root index publicly lists only
`/spellbook`; `/singapore` leads to an invitation-only destination. The
Spellbook destination returned `200`; the private Singapore destination was
deliberately not opened. A link does not approve publication of private trip
content.

Unknown paths and trailing-slash variants such as `/spellbook/` and
`/singapore/` returned `200` with the branded index fallback, not a `404` or
redirect. This records observed behavior, not a routing change.

The [production cutover run](https://github.com/Jamula/Jamula-www-Website/actions/runs/50700630422)
succeeded from main revision `e017603569d738c48d4da210504c82b55c93ae15`.
The existing Spellbook Git integration remains attached, with automatic
production and preview deployments disabled; the Pages project and custom
domains are preserved. [#249](https://github.com/Jamula/Jamula-www-Website/issues/249)
remains open for live evidence and tracking. See the
[short-link deployment and rollback runbook](../../shortlinks/README.md).

## Proposed routes and app hostnames

`/games/`, `/games/stfc/`, `/games/spellbook/`, `/travel/`, and
`/travel/2026/singapore/` returned `404` on all four main-site hosts.
`spellbook.jamula.net` and `spellbook.jamula.com` did not resolve. These
are planned or example URLs, not deployed routes.

[ADR-007](../decisions/adr-007-independent-app-hostnames.md) proposes a
canonical `.net` hostname for independently deployed apps and a permanent
redirect from the matching `.com` hostname. It remains a proposal and does not
describe live app-domain routing.
