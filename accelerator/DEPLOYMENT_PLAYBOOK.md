# Client Deployment Handoff Playbook — Single-Tenant .NET 11 Aspire RAG Accelerator

This playbook defines the repeatable, client-owned deployment procedure for the Jamula `.NET 11` Aspire read-only RAG and connector accelerator (`#189`, `#188`), paired with the M05.99 release-readiness dossier, versioned Responsible AI evaluation card (`RAI-CARD-M05-CUSTOMER-AI-V1`), isolated quarantine restore + tombstone-replay recovery runbook, and exact-SHA sign-off ledger in [RELEASE_READINESS.md](./RELEASE_READINESS.md) (`#194`). Every deployment runs strictly inside **the client's own Azure subscription and Microsoft Entra ID tenant**. Jamula retains zero multi-tenant custody, zero customer secrets, and zero runtime access to client files.

## 1. Architecture & Trust Boundaries

- **Single-tenant boundary:** One Azure Resource Group, one dedicated Virtual Network (delegated Container Apps Environment `/23` subnet + Private Endpoint `/27` subnet), one User-Assigned Managed Identity (with `Key Vault Secrets User` and `AcrPull`), one RBAC-enforced Azure Key Vault with `publicNetworkAccess: 'Disabled'` reachable solely via Private Endpoint + `privatelink.vaultcore.azure.net` Private DNS, one Azure Container Apps Environment, and one Microsoft Entra ID App Registration per client environment.
- **Identity & Authorization:** `Microsoft.Identity.Web` validates single-tenant Entra ID JWTs (never `/common` or `/organizations`), maps raw `tid`, `oid`, and `roles` claims without inbound WS-Fed remapping, resolves an immutable request-scoped `CustomerContext` against the server-owned membership store, and enforces deny-by-default fallback policies plus Entra App Roles (`customer_viewer`, `customer_member`, `customer_admin`).
- **Read-only Connectors (`ConnectorPort`):** HTTP `GET`-only adapters for Microsoft Graph (SharePoint via `Sites.Selected` + `User.Read`), Google Drive (`drive.file` with adapter-enforced `GET`-only calls; see Section 4 scope disclosure), and Box (`root_readonly`/`item_preview`). All adapters enforce RFC 9700 OAuth 2.0 Authorization Code + PKCE (`S256` only), exact HTTPS redirect allowlists, high-entropy state/nonce login-CSRF validation, issuer mix-up protection, and live ACL-at-retrieval revalidation before returning metadata or content.
- **Cited Read-Only RAG (`Microsoft.Extensions.AI`) & MCP (`ModelContextProtocol.AspNetCore`):** Every query passes prompt-injection screening, per-deployment request/token/cost kill-switch checks, live ACL retrieval, nonce-delimited untrusted source framing, and strict inline citation verification (`[source:<provider>:<id>]`). Uncited, fabricated, or stale/revoked responses fail closed.
- **Content-Suppressed Telemetry:** OpenTelemetry strips query strings, prompt/answer/document tags, HTTP headers, formatted log bodies, scopes, and ambient baggage. OTLP export is opt-in and rejects non-HTTPS external endpoints.

## 2. Client Prerequisites

1. **Client-owned Azure subscription** with Owner or Contributor + User Access Administrator permissions on the target Resource Group.
2. **Client-owned Microsoft Entra ID tenant** with Application Administrator permission to create a single-tenant App Registration.
3. **Tooling on deployment workstation or client CI runner:**
   - `.NET 11` SDK (`global.json` pinned to `11.0.100`)
   - Azure CLI (`az`) and Azure Developer CLI (`azd`)
   - Container registry inside the client subscription (for example Azure Container Registry)
4. **Approved inference backend** inside the client's chosen geography (for example Azure OpenAI / Azure AI Foundry deployment wired to `IChatClient` and `IEmbeddingGenerator<string, Embedding<float>>` with zero foundation-model training and stateful provider features disabled).

## 3. Microsoft Entra ID Single-Tenant Setup

1. Create a **Single tenant** App Registration (`Accounts in this organizational directory only`) in the client Entra tenant.
2. Expose an API Application ID URI (for example `api://<entra-client-id>`).
3. Define three App Roles in the App Registration manifest:
   - `customer_viewer` — Read-only RAG queries and authorized source listing.
   - `customer_member` — Viewer permissions plus interactive read-only RAG sessions.
   - `customer_admin` — Deployment quota inspection and AI kill-switch operation.
4. Assign users or security groups to the required App Roles and require phishing-resistant MFA via client Conditional Access for `customer_admin`.
5. Record the non-secret identifiers for `azd` / Bicep deployment:
   - `JAMULA_CUSTOMER_TENANT_ID`: Client-assigned immutable UUID (non-meaningful UUIDv4).
   - `JAMULA_ENTRA_DIRECTORY_TENANT_ID`: Client Entra tenant GUID.
   - `JAMULA_ENTRA_CLIENT_ID`: App Registration Application (client) ID.
   - `JAMULA_ENTRA_AUDIENCE`: Exposed Application ID URI (`api://<entra-client-id>`).

## 4. Read-Only Connector Onboarding (RFC 9700 PKCE)

Only enable providers approved by the client security owner. Do not grant broad write, upload, share, or enterprise admin scopes; review the provider-layer vs. adapter-layer enforcement distinction in the table below before approving each connector.

| Provider | Adapter Class | Permitted OAuth Scopes | Provider vs. Adapter Enforcement Notes | Prohibited Scopes |
|---|---|---|---|---|
| Microsoft 365 (SharePoint / OneDrive) | `MicrosoftGraphConnector` | `Sites.Selected`, `User.Read` | Pair `Sites.Selected` with an explicit per-site `read` permission grant on approved SharePoint sites so tokens cannot write or enumerate unapproved sites. | `Files.ReadWrite*`, `Sites.ReadWrite*`, `Sites.FullControl*` |
| Google Drive | `GoogleDriveConnector` | `https://www.googleapis.com/auth/drive.file` | **Important disclosure:** Google's `drive.file` scope permits creating and modifying app-selected files at the OAuth provider layer; it is **not** a provider-enforced read-only scope. `GoogleDriveConnector` enforces HTTP `GET`-only calls at the adapter layer, which does not strip write capability from the issued token. Clients requiring strictly provider-enforced read-only tokens must either disable Google Drive or explicitly approve and adopt a vetted read-only grant (`https://www.googleapis.com/auth/drive.readonly` only where broad read access across a user's Drive is explicitly approved). | `drive`, `drive.appdata`, `drive.metadata`, any admin or broad write scope |
| Box | `BoxConnector` | `root_readonly`, `item_preview` | Provider-enforced read-only / preview scopes paired with HTTP `GET`-only adapter enforcement. | `root_readwrite`, enterprise admin scopes |

For each enabled connector:
1. Register a dedicated OAuth client per environment (separate dev/staging/prod registrations and keys).
2. Configure exact HTTPS redirect URIs (no wildcards, no HTTP, no fragments).
3. Store client-owned OAuth credentials and token-encryption keys exclusively inside the provisioned Azure Key Vault; never commit `.env` or secret files to source control.
4. Configure provider change notifications/webhooks plus periodic ACL reconciliation so `MaxAclStaleness` (default 15 minutes) stays fresh; stale or missing ACLs fail closed.

## 5. Pre-Build Client Host Integration (Required Before Building the Image)

The reference host `Program.Main` (`AcceleratorApiHost.BuildApp` with default `AcceleratorHostDependencies`) intentionally ships with **empty in-memory stores** (`InMemoryCustomerMembershipStore`, `InMemoryResourceAclStore`, `InMemoryConnectorRegistry`), an in-memory `IDeploymentQuotaStore`, and **fail-closed AI clients** (`FailClosedChatClient`, `FailClosedEmbeddingGenerator`). Deploying the unmodified reference container with Entra role assignments alone will fail closed on every customer request and RAG query.

Before building and pushing the production container image, wire client-owned implementations into `AcceleratorHostDependencies` (or the host composition root):

1. **Persistent `ICustomerMembershipStore` + initial `customer_admin` bootstrap:** Replace `InMemoryCustomerMembershipStore` with a client-owned durable datastore and seed the initial `customer_admin` (and approved member/viewer) tenant memberships keyed by immutable `customerTenantId` + Entra `oid` so validated Entra JWTs resolve an active `CustomerContext`.
2. **Persistent `IResourceAclStore`:** Replace `InMemoryResourceAclStore` with a durable ACL store fed by provider webhooks/change notifications and periodic reconciliation within `MaxAclStaleness`, with immediate tombstone revocation.
3. **Durable shared `IDeploymentQuotaStore` (required before `maxReplicas > 1`):** Replace the default single-process in-memory `IDeploymentQuotaStore` with a deployment-keyed durable shared store (for example Redis/SQL/Cosmos with atomic reservations) before increasing `maxReplicas` above the default `1`, ensuring request/token/cost counters and kill-switch state are consistent across all replicas.
4. **Key Vault-backed `IOAuthTokenExchanger` and `IConnectorRegistry` bindings:** Wire `IOAuthTokenExchanger` and enabled `IConnectorPort` adapters (`MicrosoftGraphConnector`, `GoogleDriveConnector`, `BoxConnector`) to read OAuth client credentials and encrypted token material from the provisioned RBAC Key Vault via the User-Assigned Managed Identity (`AZURE_CLIENT_ID`) over the private VNet/Private Endpoint path.
5. **Approved `IChatClient` and `IEmbeddingGenerator<string, Embedding<float>>` implementations:** Replace `FailClosedChatClient` and `FailClosedEmbeddingGenerator` with the client's approved inference backend (for example Azure OpenAI / Azure AI Foundry in the client's geography, with zero foundation-model training and stateful provider features disabled).

## 6. Infrastructure Provisioning (`accelerator/infra`)

`accelerator/infra/main.bicep` provisions a dedicated Virtual Network (`10.10.0.0/22` with a `/23` subnet delegated to `Microsoft.App/environments` and a `/27` Private Endpoint subnet), a `privatelink.vaultcore.azure.net` Private DNS Zone + VNet link, a Key Vault Private Endpoint with `publicNetworkAccess: 'Disabled'` so the Container App reaches Key Vault exclusively over the private network path, `AcrPull` role assignment for the User-Assigned Managed Identity on the client's existing ACR wired to `configuration.registries`, and `maxReplicas` defaulting to `1`.

Deploy into the client subscription using `azd` or `az deployment group create`:

```powershell
# 1. Authenticate to the client Azure tenant and subscription
az login --tenant <client-entra-tenant-id>
az account set --subscription <client-subscription-id>

# 2. Build and push the integrated accelerator/Api image to the client ACR
# (Complete Section 5 first; set JAMULA_ACCELERATOR_IMAGE to the pushed immutable digest)

# 3. Provision VNet, Private Endpoint/DNS, Managed Identity (Key Vault + AcrPull),
#    RBAC Key Vault, Log Analytics, and Container App
az deployment group create `
  --resource-group <client-rg> `
  --template-file accelerator/infra/main.bicep `
  --parameters `
    environmentName=prod `
    location=westus2 `
    customerTenantId=<client-uuid> `
    entraDirectoryTenantId=<client-entra-tenant-id> `
    entraClientId=<entra-client-id> `
    entraAudience=api://<entra-client-id> `
    containerRegistryName=<client-acr-name> `
    containerRegistryServer=<client-acr-name>.azurecr.io `
    containerImage=<client-acr-name>.azurecr.io/jamula-accelerator-api@sha256:<digest> `
    maxReplicas=1 `
    maxRequestsPerDeployment=1000 `
    maxTotalTokensPerDeployment=1000000 `
    maxEstimatedCostUsd=25.00
```

Alternatively, initialize an `azd` environment from `accelerator/infra/azure.yaml` using `accelerator/infra/main.parameters.json` environment placeholders (`AZURE_ENV_NAME`, `AZURE_LOCATION`, `JAMULA_CUSTOMER_TENANT_ID`, `JAMULA_ENTRA_DIRECTORY_TENANT_ID`, `JAMULA_ENTRA_CLIENT_ID`, `JAMULA_ENTRA_AUDIENCE`, `JAMULA_ACR_NAME`, `JAMULA_ACR_SERVER`, `JAMULA_ACCELERATOR_IMAGE`, optional `OTEL_EXPORTER_OTLP_ENDPOINT`).

## 7. Operational Controls, Quota Kill Switch, and Revocation

- **Health probes:** `/alive` (liveness) and `/health` (readiness) return minimal status with security headers and zero tenant details.
- **AI Kill Switch:** `customer_admin` callers can inspect content-free usage counters via MCP `get_deployment_quota_status` or immediately trip/reset the kill switch via `POST /api/admin/kill-switch` with `{ "enabled": true, "reason": "..." }`. Exceeding request, token, or estimated cost ceilings automatically trips the kill switch and returns HTTP `503` while leaving non-AI operations unaffected.
- **Revocation & Offboarding:**
  1. Remove the user from the server-owned membership store (`Revoke`) or Entra App Role — subsequent requests fail immediately with HTTP `403`.
  2. Revoke a document ACL (`InMemoryResourceAclStore.Revoke` / client datastore tombstone) — retrieval fails closed immediately on the next query.
  3. Revoke a connector connection (`IConnectorPort.RevokeConnectionAsync`) and purge cached derivatives/embeddings within 24 hours.
  4. Rotate or disable Key Vault secrets and purge the Resource Group on engagement closeout.
- **Disaster Recovery & Isolated Quarantine Restore (`C0`–`C5`):** Ordinary encrypted personal/customer (`C2`) backup copies must physically expire within **35 days**, `C3` derived embeddings/indexes use **no routine backup by default** (rebuild from live authorized provider files), and every restore must land in an **isolated non-serving quarantine environment** and replay the separately protected deletion/revocation/withdrawal **tombstone ledger** through current UTC before traffic promotion (failing closed if ledger freshness or ordering is unproven). Follow the 11-step recovery runbook in [RELEASE_READINESS.md](./RELEASE_READINESS.md#4-isolated-quarantine-restore--tombstone-replay-recovery-runbook).
- **Pre-Launch Responsible AI & Participatory Accessibility Gate (`RAI-04`):** Before enabling live customer traffic, execute a deployment-specific AI evaluation card (`>=100` adjudicated cases per launch language and enabled source type on the client's live `IChatClient` / `IEmbeddingGenerator` deployment) and the compensated participatory accessibility evaluation (`>=8` representative intended users including `>=4` disabled participants across screen-reader, keyboard/mobility, `200%`/`400%` zoom reflow, and cognitive cohorts) detailed in [RELEASE_READINESS.md](./RELEASE_READINESS.md#5-versioned-responsible-ai-evaluation-card-rai-card-m05-customer-ai-v1--client-rollout-gates).

## 8. Pre-Handoff Offline Verification Checklist

Before handing off to a client engineering team, verify all offline suites and governance/coverage gates pass locally with zero external network calls:

```powershell
dotnet build Jamula.slnx --configuration Release
dotnet run --project scripts/validation/JamulaValidation.csproj --configuration Release -- validate-governance .
dotnet run --project accelerator/Authorization.Tests/JamulaAccelerator.Authorization.Tests.csproj --configuration Release
dotnet run --project accelerator/Telemetry.Tests/JamulaAccelerator.Telemetry.Tests.csproj --configuration Release
dotnet run --project accelerator/ServiceDefaults.Tests/JamulaAccelerator.ServiceDefaults.Tests.csproj --configuration Release
dotnet run --project accelerator/Connectors.Tests/JamulaAccelerator.Connectors.Tests.csproj --configuration Release
dotnet run --project accelerator/Rag.Tests/JamulaAccelerator.Rag.Tests.csproj --configuration Release
dotnet run --project accelerator/Api.Tests/JamulaAccelerator.Api.Tests.csproj --configuration Release
dotnet run --project accelerator/AppHost.Tests/JamulaAccelerator.AppHost.Tests.csproj --configuration Release
node scripts/coverage/collect.mjs artifacts/coverage
node scripts/coverage/gate.mjs artifacts/coverage artifacts/coverage/summary.json
```

Confirm:
- Zero hardcoded secrets, tenant GUIDs, or customer data exist anywhere in `accelerator/` or `accelerator/infra/`.
- Deny-by-default fallback policy, Entra single-tenant JWT validation, role separation, live membership/ACL revocation, RFC 9700 PKCE checks, prompt-injection fixtures, ungrounded citation refusals, quota kill switches, and content-suppressed telemetry all pass offline.
