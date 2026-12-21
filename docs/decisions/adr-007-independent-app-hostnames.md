# ADR-007: Independent App Hostnames and Domain Aliases

**Status:** Proposed; pending Cyrus exact-SHA approval

## Context

Jamula plans public directory pages on the existing site and may host individual
apps independently in Azure subscriptions or Cloudflare projects. Some apps may
be PWAs with their own authentication and MCP endpoints. The app should have
one browser origin regardless of whether a visitor starts from a `.net` or
`.com` app hostname. The four existing root and `www` hostnames have a separate
approved direct-serving policy.

## Customer impact and owner

- **Impact:** A visitor can use either app-domain spelling and arrive at the
  same app, canonical URL, sign-in session, and PWA installation.
- **Decision owner:** Cyrus.
- **Operational owners:** The named app owner maintains that app's cloud
  project, DNS, authentication registration, MCP endpoint, monitoring, and
  rollback procedure.

## Options

1. Put every app under paths on the main website origin.
2. Give each independently deployed app a `.net` subdomain and serve both its
   `.net` and `.com` app hostnames independently.
3. Give each independently deployed app one canonical `.net` subdomain and
   permanently redirect its matching `.com` subdomain to it.

## Proposed decision

Choose option 3 for independently deployed apps. For example,
`spellbook.jamula.com/path?query` permanently redirects to
`https://spellbook.jamula.net/path?query`. HTTP and HTTPS requests to the
`.com` app alias redirect to the HTTPS `.net` canonical host, preserving the
path and approved query parameters, preferably in one hop. The redirect is
host-specific and does not accept a user-controlled destination. The `.net`
hostname is the app's sole canonical origin and the only origin used for its
sign-in callback, host-only session cookies, PWA manifest/service worker, and
MCP endpoint/authorization metadata.

The public directory remains on the existing website, for example
`jamula.net/games/spellbook/`, and links to the app's canonical `.net`
hostname. The four existing root/`www` hostnames continue to serve the same
main-site content directly; this ADR does not change their approved behavior.

The existing `s.jamula.net` and `s.jamula.com` short-link hosts remain
consistent with one another by using the same redirect table. They are not app
hostname aliases and must not be changed into cross-host redirects by this ADR.

Create only explicitly approved, per-host DNS records for each app and alias.
Do not use wildcard DNS or delegate a subdomain zone by implication. Keep
Microsoft 365 authoritative DNS and preserve existing mail/service records.
Choose the provider-specific redirect mechanism during each app's deployment;
do not assume that attaching both hostnames to an app automatically redirects
one hostname to the other.

## Consequences

- **Security and privacy:** Separate app hostnames retain browser-origin
  isolation. A `.com` alias redirect avoids a second app origin, separate PWA
  installation, and duplicate sign-in state. Each app still enforces its own
  authorization; identity-provider SSO does not imply shared app cookies or
  MCP permissions.
- **Accessibility and SEO:** Links, structured data, and any indexable app
  content use the canonical `.net` hostname. Public app pages, if indexable,
  own and validate their canonical metadata and sitemap. Redirects preserve
  usable paths and do not send missing routes to the homepage.
- **Operations and reliability:** Each hostname, certificate, redirect,
  identity callback, MCP discovery endpoint, and rollback is verified per app.
  A failing DNS or TLS setup blocks that app's launch; it does not change the
  main site's domain behavior.
- **Cost:** Per-host DNS and certificate support are expected from the selected
  hosting provider, but provider limits, redirect implementation, monitoring,
  and operator time must be confirmed for each app. No cost or free-tier
  guarantee is established by this ADR.
- **Environmental and social impact:** Prefer static hosting and managed
  services when they meet the app's security, accessibility, and reliability
  requirements; assess actual service use and accessibility rather than
  assuming provider marketing establishes those outcomes.

## Reversibility

Change a specific alias or canonical hostname only through a reviewed,
versioned app deployment with DNS and redirect verification. Retain the old
deployment and a tested rollback path through the observation period. Never
change the four root/`www` hostname policy as an implicit consequence.

## Portability and exit

Keep the hostname-to-app mapping, redirect rules, canonical URL, OAuth
redirect/callback configuration, and MCP endpoint metadata in versioned,
exportable configuration. Document how to move the app and restore its
hostname without relying on an undocumented dashboard-only mapping.

## Data export

Export the app source, static assets, route and redirect tables, deployment
configuration, identity-provider client settings (excluding secrets),
authorization policy, MCP metadata, operational evidence, and DNS record
inventory in usable formats. Never export credentials or customer data as
part of a domain migration.

## Evidence

Verified 2026-12-19:

- The [approved two-static-app policy](../architecture/two-free-static-apps.md)
  directly serves the four root/`www` hostnames and preserves Microsoft 365 DNS.
- The [SEO requirements](../experience/accessibility-seo-performance.md)
  currently reserve `jamula.net` as the canonical public origin and the
  existing `.com` direct-serving behavior for those four hostnames.
- [Azure Static Web Apps external custom-domain guidance](https://learn.microsoft.com/en-us/azure/static-web-apps/custom-domain-external)
  describes adding a custom hostname with a DNS CNAME and validating the
  hostname in the Static Web Apps resource. It does not establish that
  `.com`-to-`.net` redirect behavior is automatic.
- [Cloudflare Pages custom-domain guidance](https://developers.cloudflare.com/pages/configuration/custom-domains/)
  describes attaching custom subdomains through CNAME records and associating
  the custom hostname with the Pages project. It does not establish that
  `.com`-to-`.net` redirect behavior is automatic.
- The [MCP authorization specification](https://modelcontextprotocol.io/specification/2025-11-25/basic/authorization)
  describes protected-resource metadata and authorization-server discovery for
  HTTP transports. Each app's final canonical hostname must be validated
  against its actual MCP client compatibility requirements.

These sources establish configuration mechanisms, not production operation,
pricing, security certification, or app-specific compatibility.

## Confidence and measurable outcome

Confidence is medium: the desired URL behavior is clear, and provider guidance
supports custom hostnames, but no app, redirect implementation, DNS change, or
end-to-end flow has been tested. The outcome is met only when both app-domain
spellings for each deployed app reach the same `.net` canonical URL with the
same path/query, valid HTTPS, no redirect loops, one PWA install origin, and
passing sign-in and MCP discovery/authorization tests.

## Dissent and tradeoffs

Independent hosting makes app-specific subdomains appropriate, but adds DNS,
certificate, deployment, and identity configuration per app. Serving `.com`
independently would preserve direct service but create a second browser origin
and duplicate PWA and session state. Path-only hosting is simpler, but does not
provide an independently hosted app with its own hostname.

## Reconsideration trigger

Reconsider if a provider cannot safely and reliably perform the host-specific
redirect, a browser/PWA or identity requirement needs both origins, DNS control
or certificate costs become material, a public app requires a separate
canonical/indexing policy, or security review finds cross-origin risks that
change the design.
