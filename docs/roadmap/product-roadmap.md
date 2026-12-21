# Product Roadmap

**Status:** Current product-outcome roadmap; not a delivery commitment, public
claim, vendor selection or production authorization. The [delivery roadmap](current-roadmap.md)
tracks executable GitHub issues and exact-artifact gates. GitHub is the live
issue state; dates and staffing are not promised here.

## Product purpose

Jamula helps organizations understand whether AI, custom software and cloud
consulting fit their needs, and reach an inquiry path. The confirmed public-site
audiences are organizations exploring AI and visitors learning about Jamula.
Success means task completion and qualified contact—not traffic, a click, or
an unsupported performance claim. See [PRODUCT.md](../../PRODUCT.md).

## Delivered baseline

| Outcome | Current boundary |
| --- | --- |
| Public website | The Astro static site is live at `v0.1.1` across all four approved HTTPS hostnames; `jamula.net` is canonical. The homepage explains the three disciplines and has a direct email path. The newer navigation fix on `main` and evidence of actual inquiry delivery are separate from that release. |
| Reliable delivery | M02 closed: `.NET 11`, enforced `95%` line / `90%` branch coverage, offline accessibility checks, provenance and governance. |
| Client-owned AI accelerator | M05 closed: reusable `.NET 11` Aspire reference with cited read-only RAG and connector adapters. It is a repository deliverable, not a deployed Jamula-hosted customer portal or live client rollout. |
| Branded short links | M07 implementation and cutover issues are closed. Website-owned rules publish manually to Cloudflare Pages; branded redirects were verified. |

## Active product outcomes

| Milestone | Value to deliver | Exit boundary |
| --- | --- | --- |
| [M01](https://github.com/Jamula/Jamula-www-Website/milestone/1) | Visitors understand Jamula and can reach us | Verified inquiry delivery/DMARC, owner-approved buyer-trust copy and manual visitor/accessibility evidence. |
| [M03](https://github.com/Jamula/Jamula-www-Website/milestone/3) | AI clients can use approved Jamula knowledge safely | Independently accepted loopback MCP plus public static LLM discovery. Public `/mcp` hosting is a separate future decision. |
| [M04](https://github.com/Jamula/Jamula-www-Website/milestone/4) | Prospects can book and Jamula can follow up | Selected commercial CRM/scheduler, synthetic end-to-end rehearsal, independently verified equal-service fallback and owner/professional gates. |
| [M06](https://github.com/Jamula/Jamula-www-Website/milestone/6) | Reliable releases and component maintenance | Permanent rollback assets and connector pagination fixes are delivered; compatible dependency remediation and ongoing short-link verification remain. |
| [M08](https://github.com/Jamula/Jamula-www-Website/milestone/8) | Clients can receive and pay hosted invoices | Qualified hosted processor, synthetic payment-to-ledger-to-bank rehearsal and separate professional/owner gates; no raw card custody. |
| [M09](https://github.com/Jamula/Jamula-www-Website/milestone/9) | Visitors can discover Jamula through Google | Original baseline issue closed; dated post-release account verification remains a separate follow-up. No ranking claim from insufficient data. |
| [M10](https://github.com/Jamula/Jamula-www-Website/milestone/10) | Inquiry intent is measurable with consent | Administrator/privacy disposition, manual accessibility, separate activation approval and account reception evidence. A click is intent, not a sent or qualified inquiry. |

M01, M03, M04, M06 and M08–M10 are independently deliverable outcomes. Shared
evidence does not create a milestone dependency. M04 may use an independently
verified commercial email fallback; M08 does not wait for M04, and M10 does not
depend on Search Console.

## Future, owner-gated product scope

- **Secure customer portal:** dedicated identity/tenant authorization, OneDrive,
  Google Drive and Box, and cited read-only customer AI. Preview may expose only
  passing connectors; GA requires all three. This is a separate deployment and
  codebase, not the public website or the client-owned M05 accelerator.
- **Optional public AI:** separate public-only corpus, controls and approvals;
  evaluated only after customer AI has approved production evidence for safety,
  utility, isolation and cost control. No customer/private data, action tools or
  arbitrary egress.
- **Public MCP hosting:** remains blocked until separately owner-authorized and
  a host proves an account-enforced `$0` paid-overflow cap. It is not an M03
  exit requirement.

## Not doing

- No bespoke CMS, multi-process private portal, or Jamula-hosted SaaS rewrite.
- No custom CRM middleware, checkout, raw card custody, or public contact backend.
- No public claim, analytics activation, cloud spend, DNS/account change or
  production deployment is authorized by this roadmap.

For evidence and boundary details, see [current architecture](../architecture/current-architecture.md),
[business requirements](../requirements/business-product-requirements.md),
and [phase gates](phase-gates.md). Historical proposals remain archived, not
active assignments.
