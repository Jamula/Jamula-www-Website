# Current Architecture and Trust Boundaries

**Status:** Repository and trust-boundary snapshot for `2026-12-22 UTC`. Protected `main` was at `bb0a039de75f91811604845ca74d71d35a658196`; the four production origins reported [v0.1.1](https://github.com/Jamula/JamulaWebsites/releases/tag/v0.1.1) at `45d9c74d206d79a1256998d2b90e7745d3b36c73`, [run 50703568222](https://github.com/Jamula/JamulaWebsites/actions/runs/50703568222), attempt `1`. Solid edges describe implemented paths; dashed edges and status notes identify undeployed, client-hosted or human-gated boundaries. This document does not authorize cloud spend, vendor selection, analytics activation or production deployment. See the [delivery ledger](../roadmap/current-roadmap.md) for remaining outcomes and [Two Free Static Web Apps](two-free-static-apps.md) for the approved hosting contract.

## 1. Repository components, quality gate, and live hosting topology

The [coverage inventory](../../scripts/coverage/inventory.json) covers all `14` first-party executable components. The required `publish-code-coverage` check enforces `98%` aggregate line coverage on same-repository PRs; the read-only fork path retains `>=95%` line and `>=90%` branch coverage per component and overall. See the [coverage guide](../../scripts/coverage/README.md).

```mermaid
flowchart LR
  subgraph MAIN["Protected GitHub main (repository implementation)"]
    MAN["www/src/content/publication-manifest.json<br/>Owner-Approved Public Corpus (#207 Closed)"]
    WWW["www/ — Astro 7 Static Site<br/>Woven Plane · /tech/ · /llms.txt · analytics-consent.js"]
    GHA[".github/workflows + .github/scripts/*.mjs<br/>Release, .westus2.3 Preview, CSP, Exact Rollback & Alert Verifiers"]
    VAL["scripts/validation/ (.NET 11)<br/>Governance, Markdown Links, Gitignore & ZIP/CRC32"]
    COV["scripts/coverage/ (Node MJS)<br/>98% Aggregate Line on Same-Repository PRs<br/>95% Line / 90% Branch on Fork PRs"]
    MON["scripts/monitor/ (.NET 11)<br/>15-min 4-Host Monitor + --audit-readiness CLI (#209)"]
    MBR["scripts/mbr/ (.NET 11 + Vanilla JS)<br/>127.0.0.1 MBR + OperationsEvidence (#119 Closed)"]
    MCP["scripts/mcp/ (.NET 11)<br/>127.0.0.1 Read-Only MCP + Guardrails + Probe + OTel (#115/#116/#108 Closed)"]
    ACC["accelerator/ (7 .NET 11 Aspire Projects + Bicep)<br/>Offline-Verified Single-Tenant RAG Kit (#189/#188/#194 Closed)"]

    MAN --> WWW
    MAN --> MCP
    VAL --> GHA
    COV --> WWW & GHA & VAL & MON & MBR & MCP & ACC
    MCP -.->|"Optional public-only ops JSON"| MBR
  end

  subgraph LIVE["Live Production & External Boundaries"]
    SWA1["swa-jamula-web-prod (Free, West US 2)<br/>LIVE v0.1.1: jamula.net (canonical) · www.jamula.net"]
    SWA2["swa-jamula-com-prod (Free, West US 2)<br/>LIVE v0.1.1: jamula.com · www.jamula.com"]
    LINKS["Cloudflare Pages jamula-links<br/>s.jamula.net · s.jamula.com"]
    GA4["USA-Only GA4<br/>Consent Controls Implemented; Activation Not Established (#95)"]
    MCPLIVE["Caller-Funded Loopback MCP Client<br/>Exact Artifact Accepted (#120); No Public Hosting"]
    CLIENT["Client-Owned Azure Subscription & Entra Tenant<br/>(Zero Jamula Custody — External Client Handoff)"]
  end

  WWW --> GHA
  GHA -->|"Authorized workflow_dispatch (material | fix | rollback)"| SWA1 & SWA2
  GHA -->|"Separate manual short-link workflow"| LINKS
  MON -->|"Scheduled probes + --audit-readiness"| SWA1 & SWA2
  WWW -.->|"Opt-in consent + GPC check + #95 disposition"| GA4
  MCP -->|"127.0.0.1 HTTP /mcp"| MCPLIVE
  ACC -.->|"Client-side deployment per DEPLOYMENT_PLAYBOOK.md"| CLIENT
```

- **Implemented vs. live status:** No server-side CMS, public contact-form backend or Jamula-hosted customer portal exists. Both Free Azure Static Web Apps remain in `rg-jamula-web-prod` (West US 2). The direct inquiry navigation fix in [#278](https://github.com/Jamula/Jamula-www-Website/pull/278) is on `main`, not in the live `v0.1.1` artifact. Visitor and assisted-use evidence remains in [#254](https://github.com/Jamula/Jamula-www-Website/issues/254); mailbox delivery and public `_dmarc` evidence remain with [#180](https://github.com/Jamula/Jamula-www-Website/issues/180) after repository issues `#181` and `#209` closed. `JamulaMbr` and `JamulaMcp` bind to `127.0.0.1`. The independent Cloudflare Pages short-link cutover is documented in the [URL routing inventory](../operations/url-routing.md).

## 2. Publication-manifest and zero-inference-cost MCP boundary (`#207`, `#115`, `#116`)

Implemented in PR [#214](https://github.com/Jamula/Jamula-www-Website/pull/214), Astro routes, static LLM discovery files, and `JamulaMcp` share one fail-closed publication boundary ([`www/src/content/publication-manifest.json`](../../www/src/content/publication-manifest.json)) so unapproved, draft, withdrawn, or digest-mismatched files can never leak into public pages or MCP responses.

```mermaid
flowchart TD
  DRAFT["Private Drafts & Working Notes<br/>(Kept Outside Public Repository)"] --> REVIEW["Fact / Claims / Owner Review<br/>(public-claims-register.md + approvals.md)"]
  REVIEW --> MANIFEST["www/src/content/publication-manifest.json<br/>ownerApproval · per-entry approval · LF SHA-256 · status"]
  REVOKE["Withdrawal (status: withdrawn / revoked)<br/>or Unapproved File / Digest Mismatch"] --> MANIFEST

  MANIFEST --> TS["www/src/lib/publication-manifest.ts<br/>Fail-Closed Node/Astro Loader"]
  MANIFEST --> CS["scripts/mcp/PublicCorpus.cs<br/>Fail-Closed .NET 11 Loader (No Symlinks/Traversal)"]

  TS --> PAGES["Astro Manifest-Bound Build<br/>/ · /tech/ · /tech/[slug]/ · sitemap"]
  TS --> LLMS["Static AI Discovery<br/>/llms.txt & /llms-full.txt"]
  GA4COPY["Separate #95 Privacy & Exact-Copy Gate"] -.-> PRIV["/privacy/ Notice (www/src/pages/privacy.astro)<br/>Hardcoded Notice Copy (URL/Summary Listed in Manifest)"]

  CS --> GUARD["scripts/mcp/McpGuardrails.cs<br/>120 req/min · 20k tok/window · Service/Model/Tool Kill Switches"]
  GUARD --> TOOLS["JamulaMcpTools & GroundedAdvisor (127.0.0.1)<br/>Read-Only Corpus Search + Optional Caller IChatClient"]
  GUARD --> OTEL["scripts/mcp/McpTelemetry.cs<br/>Content-Suppressed ActivitySource & Meter (Zero Prompts/PII)"]
  OTEL -.->|"Public-only UTC import (unknown when absent)"| MBREV["scripts/mbr/OperationsEvidence.cs (#119)"]
```

- **Enforced invariants:** Missing `ownerApproval`, non-`approved` status on a published entry, `draft: true` frontmatter mismatch, normalized LF UTF-8 SHA-256 mismatch, or directory reparse points fail closed in both TypeScript and C#. `www/src/pages/privacy.astro` renders hardcoded notice copy governed separately under [#95](https://github.com/Jamula/Jamula-www-Website/issues/95) (the manifest records only `/privacy/` core-page URL and summary metadata, not a source digest).
- **Hosting boundary:** `JamulaMcp` incurs `$0` server inference spend (caller supplies any `IChatClient` locally), includes `--probe-hosting-boundary` and configures no remote telemetry exporter. [#120](https://github.com/Jamula/JamulaWebsites/issues/120) records independent review and Cyrus's acceptance of the exact loopback artifact and live static discovery at `c92f4d979cf810b85c73a128b8c4cb5564ea1bbb`. Neither a public `/mcp` endpoint nor the unmounted advisor seam is in that scope. Public non-loopback hosting is a separate decision and still requires proof of an account-enforced `$0` paid-overflow cap. See the [acceptance matrix](../operations/m03-acceptance-matrix.md) and [telemetry runbook](../operations/mcp-telemetry-runbook.md).

## 3. Isolated PR preview vs. dual-SWA production release and exact-artifact rollback (`#183`, `#205`, `#206`, `#209`)

Pull-request builds never access `swa-deployment` secrets, previews are never promoted to production, and partial failure or rollback across the two independent Azure Static Web Apps is governed by `planDualSiteRecovery` and `change_type=rollback` (`.github/scripts/production-deployment.mjs` and `.github/scripts/release.mjs`, PRs [#212](https://github.com/Jamula/Jamula-www-Website/pull/212), [#215](https://github.com/Jamula/Jamula-www-Website/pull/215), [#224](https://github.com/Jamula/Jamula-www-Website/pull/224), and [#225](https://github.com/Jamula/Jamula-www-Website/pull/225)).

```mermaid
flowchart TD
  subgraph PREVIEW["Isolated Pull-Request Preview Flow (.net App Only, West US 2)"]
    PRB["PR Build (azure-static-web-apps.yml)<br/>Secretless · Emits swa-site-&lt;sha&gt;"]
    WFR["Trusted main workflow_run (azure-static-web-apps-preview.yml)<br/>swa-preview.mjs + JamulaValidation ZIP/CRC32/Config Check"]
    ACT{"Selection Action"}
    UP["Upload Numeric Named Preview<br/>victorious-ocean-0d4abea1e-&lt;pr&gt;.westus2.3.azurestaticapps.net<br/>verify-preview.mjs (noindex, CSP, 404 — #206 Closed)"]
    MANCLEAN["Block Broken workflow_run action: close<br/>Emit Manual Cleanup Summary (<=3 Free Staging Slots)"]
    PRB --> WFR --> ACT
    ACT -->|"upload (open PR touching www/)"| UP
    ACT -->|"close (PR closed / www/ reverted)"| MANCLEAN
  end

  subgraph PROD["Authorized Production Release & Rollback Flow (main Only)"]
    PREFLIGHT["Owner Exact-SHA Authorization (#180)<br/>Free SKUs · Ready TLS · swa-deployment Secrets"]
    DISPATCH["Manual workflow_dispatch on refs/heads/main<br/>(change_type: material | fix | rollback) + SLSA attest"]
    BUILD["Build & Bundle Release Asset (material/fix)<br/>or Verify SLSA + SHA-256 Exact Archive (rollback)"]
    DEPNET["deploy -> swa-jamula-web-prod<br/>jamula.net · www.jamula.net + verifyProductionSite"]
    DEPCOM["deploy-com -> swa-jamula-com-prod<br/>jamula.com · www.jamula.com + verifyProductionSite"]
    BOTH{"Both Apps Verified?"}
    PUBLISH["publish Job (verify-hosts across 6 URLs)<br/>Create Immutable vX.Y.Z + .zip/.sha256 Assets (material)<br/>or Preserve Locked Release (fix / rollback)"]
    OBS["Scheduled Monitor + JamulaMonitor --audit-readiness<br/>Operational evidence for #180"]
    RECOVER["No Tag Created on App Failure<br/>planDualSiteRecovery Classification:<br/>partial-drift | unverified-live-state"]
    PUBREC["Inspect Tags & Releases Before Any Retry<br/>planDualSiteRecovery Classification:<br/>publish-state-unknown | published-with-post-check-failure |<br/>orphan-tag-conflict | publish-interrupted"]

    PREFLIGHT -.-> DISPATCH --> BUILD
    BUILD --> DEPNET & DEPCOM --> BOTH
    BOTH -->|"Yes"| PUBLISH
    BOTH -->|"No (1 or 2 apps failed)"| RECOVER
    PUBLISH -->|"Succeeded; v0.1.1 converged and assets published"| OBS
    PUBLISH -.->|"Failed / Interrupted"| PUBREC
  end
```

- **Exact-artifact rollback vs. source recovery (`#205` closed, PRs [#224](https://github.com/Jamula/Jamula-www-Website/pull/224)/[#225](https://github.com/Jamula/Jamula-www-Website/pull/225)):** `change_type=rollback` (`rollback_tag=vX.Y.Z`, optional `rollback_sha`, optional `rollback_run_id`) restores either permanent `swa-site-vX.Y.Z-<sha>.zip` GitHub Release assets attached at `gh release create` time (`v0.1.1+`) or an unexpired SLSA-attested Actions workflow artifact (subject to the repository's 5-day Actions retention cap) byte-for-byte without rebuilding or mutating immutable GitHub Releases; once a pre-bundle `v0.1.0` or `fix` Actions artifact expires, operators use reviewed `main` revert + `change_type=fix` source recovery per [`dual-site-release-recovery.md`](../operations/dual-site-release-recovery.md).
- **West US 2 preview verification & cleanup (`#206` closed, PR [#224](https://github.com/Jamula/Jamula-www-Website/pull/224)):** `swa-jamula-web-prod` emits regional preview hostnames `https://victorious-ocean-0d4abea1e-<pr>.westus2.3.azurestaticapps.net` (`verify-preview.mjs` strictly enforces numeric PR environments and rejects production origins). Because Azure `StaticSitesClient` rejects `action: close` under `workflow_run`, automated `close` stays blocked and operators clear closed PR slots via Azure CLI/Portal per [`swa-preview-isolation-and-cleanup.md`](../operations/swa-preview-isolation-and-cleanup.md).

## 4. Client-owned M05 `.NET 11` Aspire RAG trust boundary (`#189`, `#188`, `#194` — Closed)

Completed and closed in PRs [#201](https://github.com/Jamula/Jamula-www-Website/pull/201), [#213](https://github.com/Jamula/Jamula-www-Website/pull/213), and [#219](https://github.com/Jamula/Jamula-www-Website/pull/219), `accelerator/` packages Phase 3 capabilities as repeatable single-tenant intellectual property deployed strictly inside each client's own Azure subscription and Microsoft Entra ID tenant—eliminating Jamula multi-tenant hosting spend, 24x7 SaaS custody, and cross-customer blast radius.

```mermaid
flowchart LR
  subgraph JAMULA["Jamula Repository Boundary ($0 Custody — M05 Closed via #219)"]
    SRC["accelerator/ (.NET 11 Aspire AppHost + 6 Libraries/API)<br/>+ accelerator/infra/main.bicep + RELEASE_READINESS.md<br/>(Ships with InMemory Stores & FailClosed AI Defaults)"]
  end

  subgraph CLIENT["Client-Owned Azure Subscription & Single-Tenant Entra ID (Deployed Only Per Client Engagement)"]
    ENTRA["Client Single-Tenant Microsoft Entra ID<br/>JWT Audience/Tenant Validation + App Roles<br/>(customer_viewer · customer_member · customer_admin)"]

    subgraph VNET["Dedicated VNet 10.10.0.0/22 (main.bicep)"]
      subgraph CAE["Delegated Container Apps Subnet 10.10.0.0/23"]
        API["ca-jamula-rag (JamulaAccelerator.Api, maxReplicas=1)<br/>Deny-by-Default Fallback · CustomerContextResolver<br/>LiveResourceAuthorizer (MaxAclStaleness) · /api/rag/query · /mcp"]
        RAG["CitedRagService (Microsoft.Extensions.AI)<br/>PromptInjectionGuard · Nonce Envelopes<br/>GroundedCitationVerifier · DeploymentQuotaGuard"]
        CONN["GET-Only IConnectorPort + OAuthPkceGuard (S256)<br/>Graph (Sites.Selected) · Google Drive (drive.file GET-only) · Box (readonly)"]
        API --> RAG --> CONN
      end

      subgraph PESUB["Private Endpoint Subnet 10.10.2.0/27"]
        KV["Private RBAC Azure Key Vault<br/>(publicNetworkAccess: Disabled · privatelink.vaultcore.azure.net)"]
      end

      UAMI["User-Assigned Managed Identity<br/>(Key Vault Secrets User + AcrPull)"]
      UAMI --> API
      API -->|"Private Link"| KV
    end

    STORES["Client-Wired Durable Stores & AI Model<br/>(Membership, Resource ACL, Shared Quota Store,<br/>Approved IChatClient & IEmbeddingGenerator)"]
    PROVIDERS["Client M365 SharePoint/OneDrive · Google Drive · Box"]
    OTELC["Content-Suppressed OTel<br/>(ContentSuppressingActivityProcessor -> Client Log Analytics / HTTPS OTLP)"]

    ENTRA --> API
    RAG -.->|"Pre-build client DI wiring"| STORES
    CONN -.->|"Live ACL recheck + HTTP GET only"| PROVIDERS
    API --> OTELC
  end

  USER["Authenticated Client User"] --> ENTRA
  SRC -.->|"Client engagement handoff (DEPLOYMENT_PLAYBOOK.md)"| API
```

- **Implemented offline vs. client-deployment boundary:** All `7` `.NET 11` `accelerator/` projects (`Authorization`, `Telemetry`, `ServiceDefaults`, `Connectors`, `Rag`, `Api`, `AppHost`), their `7` offline test suites, offline `bicep build` -> ARM JSON security-invariant checks (`AppHost.Tests`), and the `RAI-CARD-M05-CUSTOMER-AI-V1` evaluation card pass `>=95%` line / `>=90%` branch gates offline with zero network egress (closing `#189`, `#188`, and `#194` via [`accelerator/RELEASE_READINESS.md`](../../accelerator/RELEASE_READINESS.md) in PR [#219](https://github.com/Jamula/Jamula-www-Website/pull/219)). Before building a production container image in a client engagement, the client engineering team wires persistent `ICustomerMembershipStore`, `IResourceAclStore`, `IDeploymentQuotaStore` (required before raising `maxReplicas` above `1`), Key Vault connector secrets, and approved `IChatClient` / `IEmbeddingGenerator` implementations inside the client's subscription per [`accelerator/DEPLOYMENT_PLAYBOOK.md`](../../accelerator/DEPLOYMENT_PLAYBOOK.md).

## 5. Infrastructure, DNS, and M04 SaaS boundaries

- **DNS and mail isolation:** Microsoft 365 (`ns1.bdm.microsoftonline.com`) remains the authoritative DNS and mail boundary; MX visibility does not prove inquiry delivery. The [M01 release gate](../operations/m01-release-gate-status.md) owns remaining delivery, authentication and `_dmarc` evidence. Azure Static Web Apps uses scoped custom-domain `TXT`, `A` and `CNAME` records ([Two Free Static Web Apps](two-free-static-apps.md)). No wildcard records or subdomain delegation are authorized; future app hostnames require individual approval and provider-specific validation under [proposed ADR-007](../decisions/adr-007-independent-app-hostnames.md).
- **M04/M08 turnkey SaaS boundary:** [CRM and M365 Bookings](../operations/m04-acceptance-matrix.md) are separate from [Stripe Hosted Invoicing and Payment Links](../payments/stripe-hosted-billing-runbook.md). The repository has an [offline booking/CRM rehearsal](../operations/m04-booking-rehearsal.md) and offline hosted payment reconciliation checks. Neither establishes vendor account configuration, live accessibility, delivery, settlement or activation. Both proposed flows avoid custom Jamula middleware; hosted payments keep cardholder data in the processor boundary.
