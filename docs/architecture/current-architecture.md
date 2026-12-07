# Current Architecture and Trust Boundaries

**Status:** Authoritative repository architecture and trust-boundary reference reconciled against `main` (`e753976`, including `2ba6903` and PR [#217](https://github.com/Jamula/Jamula-www-Website/pull/217)). Distinguish **implemented offline/loopback repository components** (solid nodes/edges) from **undeployed or human-gated live endpoints** (dashed edges and explicit status notes). This document is not proof of live cloud provisioning, vendor selection, or production release authorization; see the [current delivery roadmap](../roadmap/current-roadmap.md) for active gates and [Two Free Static Web Apps](two-free-static-apps.md) for the approved domain/hosting contract.

## 1. Repository components, quality gate, and live hosting topology

All `14` first-party executable components in [`scripts/coverage/inventory.json`](../../scripts/coverage/inventory.json) (`website-browser`, `github-automation`, `monitor`, `monthly-business-review`, `validation-tool`, `coverage-gate`, `mcp-server`, and the `7` `accelerator-*` components) enforce `>=95%` line and `>=90%` branch coverage per component and aggregate in CI (`Required PR Validation`).

```mermaid
flowchart LR
  subgraph MAIN["Protected GitHub main (Implemented & CI-Verified)"]
    MAN["www/src/content/publication-manifest.json<br/>Owner-Approved Public Corpus (#207)"]
    WWW["www/ — Astro 7 Static Site<br/>Woven Plane · /tech/ · /llms.txt · analytics-consent.js"]
    GHA[".github/workflows + .github/scripts/*.mjs<br/>Release, Preview, CSP, Recovery & Alert Verifiers"]
    VAL["scripts/validation/ (.NET 11)<br/>Governance, Markdown Links, Gitignore & ZIP/CRC32"]
    COV["scripts/coverage/ (Node MJS)<br/>14-Component >=95% Line / >=90% Branch Gate"]
    MON["scripts/monitor/ (.NET 11)<br/>4-Host DNS, HTTP->HTTPS, 200 & Custom 404 Monitor"]
    MBR["scripts/mbr/ (.NET 11 + Vanilla JS)<br/>127.0.0.1 MBR + OperationsEvidence (#119)"]
    MCP["scripts/mcp/ (.NET 11)<br/>127.0.0.1 Read-Only MCP + McpGuardrails + OTel (#115/#116)"]
    ACC["accelerator/ (7 .NET 11 Aspire Projects + Bicep)<br/>Offline-Verified Single-Tenant RAG Kit (#189/#188)"]

    MAN --> WWW
    MAN --> MCP
    VAL --> GHA
    COV --> WWW & GHA & VAL & MON & MBR & MCP & ACC
    MCP -.->|"Optional public-only ops JSON"| MBR
  end

  subgraph LIVE["Live & External Boundaries (Human-Gated / Undeployed Status)"]
    SWA1["swa-jamula-web-prod (Free)<br/>jamula.net (canonical) · www.jamula.net"]
    SWA2["swa-jamula-com-prod (Free)<br/>jamula.com · www.jamula.com"]
    GA4["USA-Only GA4<br/>Consent-Gated (#95 Pending)"]
    MCPLIVE["Caller-Funded Loopback MCP Client<br/>(Public Hosting Unapproved — #108/#120)"]
    CLIENT["Client-Owned Azure Subscription & Entra Tenant<br/>(Zero Jamula Custody — #194 Gate)"]
  end

  WWW --> GHA
  GHA -.->|"Authorized manual workflow_dispatch only (#180/#183)"| SWA1 & SWA2
  MON -->|"15-min scheduled probes (currently HTTP 404 -> #204)"| SWA1 & SWA2
  WWW -.->|"Opt-in consent + GPC check + #95 disposition"| GA4
  MCP -->|"127.0.0.1 HTTP /mcp"| MCPLIVE
  ACC -.->|"Source & Bicep handoff after #194"| CLIENT
```

- **Implemented vs. live status:** No server-side CMS, public contact-form backend, or Jamula-hosted customer portal exists. Both Free Azure Static Web Apps are configured in workflow source, but `0` production releases have been dispatched yet (all four custom hostnames return `HTTP 404` under active alert [#204](https://github.com/Jamula/Jamula-www-Website/issues/204) until owner authorization in [#180](https://github.com/Jamula/Jamula-www-Website/issues/180) / [#183](https://github.com/Jamula/Jamula-www-Website/issues/183)). `JamulaMbr` and `JamulaMcp` bind strictly to `127.0.0.1`.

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
- **Hosting boundary:** `JamulaMcp` incurs `$0` server inference spend (caller supplies any `IChatClient` locally) and has no remote telemetry exporter; public hosting remains unapproved behind [#108](https://github.com/Jamula/Jamula-www-Website/issues/108) and [#120](https://github.com/Jamula/Jamula-www-Website/issues/120) (see [`mcp-telemetry-runbook.md`](../operations/mcp-telemetry-runbook.md)).

## 3. Isolated PR preview vs. dual-SWA production release and recovery (`#183`, `#205`, `#206`, `#209`)

Pull-request builds never access `swa-deployment` secrets, previews are never promoted to production, and partial failure across the two independent Azure Static Web Apps is governed by `planDualSiteRecovery` (`.github/scripts/production-deployment.mjs`, PRs [#212](https://github.com/Jamula/Jamula-www-Website/pull/212) and [#215](https://github.com/Jamula/Jamula-www-Website/pull/215)).

```mermaid
flowchart TD
  subgraph PREVIEW["Isolated Pull-Request Preview Flow (.net App Only)"]
    PRB["PR Build (azure-static-web-apps.yml)<br/>Secretless · Emits swa-site-&lt;sha&gt;"]
    WFR["Trusted main workflow_run (azure-static-web-apps-preview.yml)<br/>swa-preview.mjs + JamulaValidation ZIP/CRC32/Config Check"]
    ACT{"Selection Action"}
    UP["Upload Numeric Named Preview<br/>victorious-ocean-0d4abea1e-&lt;pr&gt;.3.azurestaticapps.net<br/>verify-preview.mjs (noindex, CSP, 404)"]
    MANCLEAN["Block Broken workflow_run action: close<br/>Emit Manual Cleanup Summary (<=3 Free Staging Slots, #206)"]
    PRB --> WFR --> ACT
    ACT -->|"upload (open PR touching www/)"| UP
    ACT -->|"close (PR closed / www/ reverted)"| MANCLEAN
  end

  subgraph PROD["Authorized Production Release & Recovery Flow (main Only)"]
    PREFLIGHT["Owner Preflight & Checkpoint A (#180 / #205)<br/>Free SKUs · Custom TLS · swa-deployment Secrets"]
    DISPATCH["Manual workflow_dispatch on refs/heads/main<br/>(change_type: material | fix) + SLSA attest"]
    BUILD["Single Immutable Artifact + /release.json"]
    DEPNET["deploy -> swa-jamula-web-prod<br/>jamula.net · www.jamula.net + verifyProductionSite"]
    DEPCOM["deploy-com -> swa-jamula-com-prod<br/>jamula.com · www.jamula.com + verifyProductionSite"]
    BOTH{"Both Apps Verified?"}
    PUBLISH["publish Job<br/>Create Immutable vX.Y.Z Tag & GitHub Release<br/>(material) or Reuse Tag (fix)"]
    OBS["24h Scheduled Monitor Observation (#209)<br/>-> Close Alert #204 & Checkpoint B (#180)"]
    RECOVER["No Tag Created on App Failure<br/>planDualSiteRecovery Classification:<br/>partial-drift | unverified-live-state"]
    PUBREC["Inspect Tags & Releases Before Any Retry<br/>planDualSiteRecovery Classification:<br/>publish-state-unknown | published-with-post-check-failure (no material retry) |<br/>orphan-tag-conflict | publish-interrupted"]

    PREFLIGHT -.-> DISPATCH --> BUILD
    BUILD --> DEPNET & DEPCOM --> BOTH
    BOTH -->|"Yes"| PUBLISH
    BOTH -->|"No (1 or 2 apps failed)"| RECOVER
    PUBLISH -->|"Succeeded (converged)"| OBS
    PUBLISH -.->|"Failed / Interrupted"| PUBREC
  end
```

- **Recovery vs. exact-artifact rollback (`#205`):** Forward retry re-dispatches the exact reviewed `main` SHA (`change_type=material` for unpublished targets; `change_type=fix` only when `targetVersion === previousVersion`), while source recovery merges a reviewed revert PR on `main` and dispatches `change_type=fix` (emitting a new `/release.json` stamp and SLSA digest). Retained-archive byte-for-byte rollback without rebuilding remains an explicit open item in [`dual-site-release-recovery.md`](../operations/dual-site-release-recovery.md).
- **Preview cleanup (`#206`):** Azure `StaticSitesClient` rejects `action: close` under `workflow_run` (`BadRequest: Request is missing the pull request id`); automated `close` is therefore blocked in workflow YAML and operators remove numeric preview environments via Azure CLI/Portal per [`swa-preview-isolation-and-cleanup.md`](../operations/swa-preview-isolation-and-cleanup.md).

## 4. Client-owned M05 `.NET 11` Aspire RAG trust boundary (`#189`, `#188`, `#194`)

Implemented in PRs [#201](https://github.com/Jamula/Jamula-www-Website/pull/201) and [#213](https://github.com/Jamula/Jamula-www-Website/pull/213), `accelerator/` packages Phase 3 capabilities as repeatable single-tenant intellectual property deployed strictly inside each client's own Azure subscription and Microsoft Entra ID tenant—eliminating Jamula multi-tenant hosting spend, 24x7 SaaS custody, and cross-customer blast radius.

```mermaid
flowchart LR
  subgraph JAMULA["Jamula Repository Boundary ($0 Custody)"]
    SRC["accelerator/ (.NET 11 Aspire AppHost + 6 Libraries/API)<br/>+ accelerator/infra/main.bicep + DEPLOYMENT_PLAYBOOK.md<br/>(Ships with InMemory Stores & FailClosed AI Defaults)"]
  end

  subgraph CLIENT["Client-Owned Azure Subscription & Single-Tenant Entra ID (Undeployed Until Client Handoff & #194)"]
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
  SRC -.->|"Reviewed release handoff (#194)"| API
```

- **Implemented offline vs. client-deployment boundary:** All `7` `.NET 11` `accelerator/` projects (`Authorization`, `Telemetry`, `ServiceDefaults`, `Connectors`, `Rag`, `Api`, `AppHost`) and their `7` offline test suites compile and pass `>=95%` line / `>=90%` branch gates offline with zero network egress, while `accelerator/infra/main.bicep` is verified by offline text-contract checks in `AppHost.Tests` (`az bicep build` compiler validation and live sandbox deployment remain outstanding under [#189](https://github.com/Jamula/Jamula-www-Website/issues/189) and [#194](https://github.com/Jamula/Jamula-www-Website/issues/194)). Before building a production container image, the client engineering team must wire persistent `ICustomerMembershipStore`, `IResourceAclStore`, `IDeploymentQuotaStore` (required before raising `maxReplicas` above `1`), Key Vault connector secrets, and approved `IChatClient` / `IEmbeddingGenerator` implementations per [`accelerator/DEPLOYMENT_PLAYBOOK.md`](../../accelerator/DEPLOYMENT_PLAYBOOK.md), gated by [#194](https://github.com/Jamula/Jamula-www-Website/issues/194).

## 5. Infrastructure, DNS, and M04 SaaS boundaries

- **DNS and mail isolation:** Microsoft 365 remains the authoritative DNS and mail boundary (`MX`, `SPF`, `DKIM`, `autodiscover`). Azure Static Web Apps uses only scoped custom-domain `TXT`, `A`, and `CNAME` records ([`two-free-static-apps.md`](two-free-static-apps.md)); no wildcard or subdomain delegation is authorized.
- **M04 turnkey SaaS boundary (`#186`, `#187`, `#193`):** CRM, M365 Bookings scheduling, and Stripe Hosted Invoicing / Payment Links operate as external processor/SaaS boundaries with zero custom Jamula middleware or cardholder-data custody ([`m04-turnkey-readiness.md`](../operations/m04-turnkey-readiness.md)); none are activated in production until `#193` passes.
