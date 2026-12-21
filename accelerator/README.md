# M05 Client-Deployable .NET 11 Aspire RAG Accelerator

Single-tenant `.NET 11` (`net11.0`) Aspire reference topology, cited read-only RAG engine (`Microsoft.Extensions.AI`), official `ModelContextProtocol.AspNetCore` read-only MCP endpoint, RFC 9700 PKCE HTTP `GET`-only storage connector adapters (Microsoft Graph `Sites.Selected` + `User.Read`, Google Drive `drive.file` with adapter-enforced `GET`-only calls, Box `root_readonly`/`item_preview`), and repeatable client-owned Azure Bicep/`azd` IaC for [#189](https://github.com/Jamula/Jamula-www-Website/issues/189) and [#188](https://github.com/Jamula/Jamula-www-Website/issues/188).

No customer secrets, tenant data, multi-tenant custody, or live paid external calls exist in this repository. Production deployments occur strictly inside each client's own Azure subscription and Entra ID tenant; see [DEPLOYMENT_PLAYBOOK.md](./DEPLOYMENT_PLAYBOOK.md) for the complete client handoff runbook (including required pre-build host integration for persistent stores, initial membership bootstrap, Key Vault connector bindings, and approved AI clients).

## Solution layout

| Project / Path | Responsibility |
|---|---|
| `accelerator/Authorization` | Immutable single-tenant `CustomerContextResolver`, deny-by-default `CustomerPolicies` (`customer_viewer`, `customer_member`, `customer_admin`), server-owned membership store seam, and live resource ACL/revocation evaluator (`LiveResourceAuthorizer`). |
| `accelerator/Telemetry` | Content-free `OperationTelemetry` (`ActivitySource` + `Meter`) detached from untrusted ambient request activities. |
| `accelerator/ServiceDefaults` | Aspire shared service defaults: content-suppressed OpenTelemetry (`ContentSuppressingActivityProcessor`, log body/scope suppression, HTTPS/loopback OTLP guard), security headers middleware, service discovery, HTTP resilience, and `/health` + `/alive` endpoints. |
| `accelerator/Connectors` | Strictly HTTP `GET`-only `IConnectorPort`, RFC 9700 OAuth PKCE (`S256`) & scope/redirect/state/issuer guard (`OAuthPkceGuard`), and concrete adapters for `MicrosoftGraphConnector` (`Sites.Selected` + `User.Read` with site `read` grants), `GoogleDriveConnector` (`drive.file` permits creating/modifying app-selected files at the provider layer; adapter enforces `GET`-only calls—see [DEPLOYMENT_PLAYBOOK.md](./DEPLOYMENT_PLAYBOOK.md)), and `BoxConnector` (`root_readonly`/`item_preview`) with live ACL-at-retrieval revalidation. |
| `accelerator/Rag` | Vendor-neutral `Microsoft.Extensions.AI` (`IChatClient` + `IEmbeddingGenerator<string, Embedding<float>>`) `CitedRagService` with `PromptInjectionGuard`, nonce-delimited source envelopes, `GroundedCitationVerifier`, and per-deployment request/token/cost `DeploymentQuotaGuard` kill switches. |
| `accelerator/Api` | ASP.NET Core `.NET 11` host wiring `Microsoft.Identity.Web` single-tenant Entra JWT authentication, `CustomerContext` middleware, deny-by-default fallback policy, read-only `/api/rag/query`, `/api/sources`, admin `/api/admin/kill-switch`, and authorized read-only `ModelContextProtocol.AspNetCore` `/mcp` tools (`rag_query_authorized`, `list_authorized_sources`, `get_deployment_quota_status`). Ships with empty in-memory stores and fail-closed AI clients by default until client-wired before image build. |
| `accelerator/AppHost` | `.NET 11` Aspire `AppHost` orchestrating `accelerator-api` with client-supplied single-tenant parameters (`customer-tenant-id`, `entra-tenant-id`, `entra-client-id`, `entra-audience`) and `/health` probes. |
| `accelerator/infra` | Client-owned Azure subscription IaC (`main.bicep`, `main.parameters.json`, `azure.yaml`) provisioning a dedicated VNet (delegated Container Apps subnet + Private Endpoint subnet), `privatelink.vaultcore.azure.net` Private DNS, User-Assigned Managed Identity (`Key Vault Secrets User` + `AcrPull`), private RBAC Key Vault (`publicNetworkAccess: 'Disabled'`), Log Analytics, and Azure Container Apps (`maxReplicas` defaulting to `1` until a shared `IDeploymentQuotaStore` is wired) with ACR managed-identity registry binding, OTel, and budget env vars. |

## Running the offline verification suites

```powershell
dotnet build Jamula.slnx --configuration Release
dotnet run --project accelerator\Authorization.Tests\JamulaAccelerator.Authorization.Tests.csproj --configuration Release
dotnet run --project accelerator\Telemetry.Tests\JamulaAccelerator.Telemetry.Tests.csproj --configuration Release
dotnet run --project accelerator\ServiceDefaults.Tests\JamulaAccelerator.ServiceDefaults.Tests.csproj --configuration Release
dotnet run --project accelerator\Connectors.Tests\JamulaAccelerator.Connectors.Tests.csproj --configuration Release
dotnet run --project accelerator\Rag.Tests\JamulaAccelerator.Rag.Tests.csproj --configuration Release
dotnet run --project accelerator\Api.Tests\JamulaAccelerator.Api.Tests.csproj --configuration Release
dotnet run --project accelerator\AppHost.Tests\JamulaAccelerator.AppHost.Tests.csproj --configuration Release
```

## Security invariants preserved

- **Deny-by-default:** Default and fallback authorization policies deny all routes; protected endpoints and MCP tools explicitly resolve `CustomerContext` from the validated single-tenant Entra token and authorize against `IAuthorizationService`.
- **Live revocation & ACL staleness:** Every connector list/read rechecks live server membership and resource ACL freshness (`MaxAclStaleness`); revoked memberships, revoked/stale ACLs, version mismatches, disallowed MIME types, and documents exceeding 1 MiB fail closed.
- **Catalog pagination:** Microsoft Graph follows `@odata.nextLink` in order; only HTTPS on the configured origin and the exact catalog API path are allowed (root-relative references are resolved against that origin). Google Drive follows opaque `nextPageToken` values as escaped query values. Both adapters permit 20 complete pages and throw `InvalidOperationException` rather than return a partial catalog if a valid continuation exceeds the cap, repeats, or is malformed; an unavailable or malformed continuation page also fails explicitly. An omitted continuation completes a catalog, including an empty/single page. Diagnostics use sanitized provider/page/reason only through `Trace` and exceptions, never continuation URLs, tokens, credentials, or file metadata.
- **Grounded & injection-resistant RAG:** Direct prompt-injection queries, poisoned source documents, ungrounded/uncited model outputs, fabricated citation IDs, leaked delimiter nonces, and tripped quota kill switches fail closed without leaking unverified text.
- **Content-suppressed telemetry:** `OperationTelemetry` and `ContentSuppressingActivityProcessor` strip prompt/document/header/query content and ambient baggage so exported spans, metrics, and logs remain content-free.

