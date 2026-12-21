# Current Architecture and Trust Boundaries

**Status:** Authoritative repository architecture and trust-boundary reference reconciled against `main` (`4b82e4d`, `2026-12-11 UTC`, including live [v0.1.0](https://github.com/Jamula/Jamula-www-Website/releases/tag/v0.1.0) at `e753976` and merged PRs [#217](https://github.com/Jamula/Jamula-www-Website/pull/217)–[#228](https://github.com/Jamula/Jamula-www-Website/pull/228), [#230](https://github.com/Jamula/Jamula-www-Website/pull/230), and [#234](https://github.com/Jamula/Jamula-www-Website/pull/234)). Distinguishes **live production & implemented repository components** (solid nodes/edges) from **undeployed, client-hosted, or human-gated external boundaries** (dashed edges and explicit status notes). This document does not authorize cloud spend, vendor selection, analytics activation, or production deployment; see the [product roadmap](../roadmap/product-roadmap.md) and [live delivery ledger](../roadmap/current-roadmap.md) for current outcomes and [Two Free Static Web Apps](two-free-static-apps.md) for the approved domain/hosting contract.

## 1. Repository components, quality gate, and live hosting topology

All `14` first-party executable components in [`scripts/coverage/inventory.json`](../../scripts/coverage/inventory.json) (`website-browser`, `github-automation`, `monitor`, `monthly-business-review`, `validation-tool`, `coverage-gate`, `mcp-server`, and the `7` `accelerator-*` components) enforce `>=95%` line and `>=90%` branch coverage per component and aggregate in CI (`Required PR Validation`; `M02` closed).

```mermaid
flowchart LR
  subgraph MAIN["Protected GitHub main (Implemented & CI-Verified — 4b82e4d)"]
    MAN["www/src/content/publication-manifest.json<br/>Owner-Approved Public Corpus (#207 Closed)"]
    WWW["www/ — Astro 7 Static Site<br/>Woven Plane · /tech/ · /llms.txt · analytics-consent.js"]
    GHA[".github/workflows + .github/scripts/*.mjs<br/>Release, .westus2.3 Preview, CSP, Exact Rollback & Alert Verifiers"]
    VAL["scripts/validation/ (.NET 11)<br/>Governance, Markdown Links, Gitignore & ZIP/CRC32"]
    COV["scripts/coverage/ (Node MJS)<br/>14-Component >=95% Line / >=90% Branch Gate (#109 Closed)"]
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
    SWA1["swa-jamula-web-prod (Free, West US 2)<br/>LIVE v0.1.0: jamula.net (canonical) · www.jamula.net"]
    SWA2["swa-jamula-com-prod (Free, West US 2)<br/>LIVE v0.1.0: jamula.com · www.jamula.com"]
    GA4["USA-Only GA4<br/>Consent-Gated (#95 Open)"]
    MCPLIVE["Caller-Funded Loopback MCP Client<br/>(Public Hosting Blocked — #120 Open)"]
    CLIENT["Client-Owned Azure Subscription & Entra Tenant<br/>(Zero Jamula Custody — External Client Handoff)"]
  end

  WWW --> GHA
  GHA -->|"Authorized workflow_dispatch (material | fix | rollback)"| SWA1 & SWA2
  MON -->|"Scheduled probes (>80h 0-failure window; #204 closed) + --audit-readiness"| SWA1 & SWA2
  WWW -.->|"Opt-in consent + GPC check + #95 disposition"| GA4
  MCP -->|"127.0.0.1 HTTP /mcp"| MCPLIVE
  ACC -.->|"Client-side deployment per DEPLOYMENT_PLAYBOOK.md"| CLIENT
```

- **Implemented vs. live status:** No server-side CMS, public contact-form backend, or Jamula-hosted customer portal exists. Both Free Azure Static Web Apps in `rg-jamula-web-prod` (`7faa7eb7-9d9c-4629-bda5-06116254506b`, West US 2) actively serve [v0.1.0](https://github.com/Jamula/Jamula-www-Website/releases/tag/v0.1.0) (`e753976bed605d3a59a1d971a57ff6f678e43a37`, run [#47732869212](https://github.com/Jamula/Jamula-www-Website/actions/runs/47732869212)) with HTTP `200` across all four custom HTTPS hostnames and `>80` elapsed hours of passing `uptime-apex-monitor.yml` runs (`10` consecutive passes, `0` failures; `#182`, `#183`, `#204`, `#205`, `#206` closed; scheduled cron throttling caveats, Exchange Online inquiry-mailbox provisioning, and `_dmarc` TXT tracked under open [#209](https://github.com/Jamula/Jamula-www-Website/issues/209) / [#181](https://github.com/Jamula/Jamula-www-Website/issues/181) / [#180](https://github.com/Jamula/Jamula-www-Website/issues/180) Checkpoint B). `JamulaMbr` and `JamulaMcp` bind strictly to `127.0.0.1`.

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
- **Hosting boundary:** `JamulaMcp` incurs `$0` server inference spend (caller supplies any `IChatClient` locally), includes an offline loopback hosting-boundary probe (`scripts/mcp/HostingBoundaryProbe.cs`, `--probe-hosting-boundary`), and configures no remote telemetry exporter. While `#108`, `#115`, `#116`, `#119`, and `#207` are closed via PR [#223](https://github.com/Jamula/Jamula-www-Website/pull/223), public non-loopback hosting remains explicitly blocked behind [#120](https://github.com/Jamula/Jamula-www-Website/issues/120) until a cloud platform proves an account-enforced `$0` paid-overflow cap (see [`m03-acceptance-matrix.md`](../operations/m03-acceptance-matrix.md) and [`mcp-telemetry-runbook.md`](../operations/mcp-telemetry-runbook.md)).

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
    OBS["Scheduled Monitor (>80h Green; #204 Closed)<br/>+ JamulaMonitor --audit-readiness (#209 / #180)"]
    RECOVER["No Tag Created on App Failure<br/>planDualSiteRecovery Classification:<br/>partial-drift | unverified-live-state"]
    PUBREC["Inspect Tags & Releases Before Any Retry<br/>planDualSiteRecovery Classification:<br/>publish-state-unknown | published-with-post-check-failure |<br/>orphan-tag-conflict | publish-interrupted"]

    PREFLIGHT -.-> DISPATCH --> BUILD
    BUILD --> DEPNET & DEPCOM --> BOTH
    BOTH -->|"Yes"| PUBLISH
    BOTH -->|"No (1 or 2 apps failed)"| RECOVER
    PUBLISH -->|"Succeeded (v0.1.0 converged)"| OBS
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

- **DNS and mail isolation:** Microsoft 365 (`ns1.bdm.microsoftonline.com`) remains the authoritative DNS and mail boundary (`MX`, `SPF`, `selector1`/`selector2` `DKIM`, `google-site-verification` active; Exchange Online inquiry-alias provisioning for `spam@jamula.net` / `hello@jamula.net` and `_dmarc` TXT publication tracked in [`production-readiness.md`](../operations/production-readiness.md) under `#209` and `#181`). Azure Static Web Apps uses scoped custom-domain `TXT`, `A`, and `CNAME` records ([`two-free-static-apps.md`](two-free-static-apps.md)). No wildcard records or subdomain delegation are authorized; future app hostnames require individual approval and provider-specific validation under [proposed ADR-007](../decisions/adr-007-independent-app-hostnames.md). Preserve all existing mail/service records.
- **M04/M08 turnkey SaaS boundary:** CRM and M365 Bookings scheduling (`#186`, `#193`, `#256`) are separate from Stripe Hosted Invoicing / Payment Links (`#187`, `#255`). Both use external processor/SaaS boundaries with zero custom Jamula middleware or cardholder-data custody ([`m04-turnkey-readiness.md`](../operations/m04-turnkey-readiness.md), PR [#218](https://github.com/Jamula/Jamula-www-Website/pull/218)); each has its own professional, owner and activation gates.
