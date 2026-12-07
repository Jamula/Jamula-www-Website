# MCP Telemetry, Quotas, Kill-Switch, and Transport Runbook

Operational reference for Jamula's read-only `.NET 11` public-corpus Model Context Protocol
(`MCP`) server (`scripts/mcp/`) and optional `Microsoft.Extensions.AI` (`IChatClient`)
advisor seam (`GroundedAdvisor`).

> **Scope and hosting boundary:** `JamulaMcp` binds strictly to `127.0.0.1` as a local-only
> server. Public hosting, external telemetry export, and zero-spend cloud boundaries remain
> gated under [#108](https://github.com/Jamula/Jamula-www-Website/issues/108) and
> [#120](https://github.com/Jamula/Jamula-www-Website/issues/120). This runbook documents
> the implemented controls and local verification procedures; it does not authorize public
> deployment, new paid services, or marketing-analytics collection. Consent-gated public
> website analytics remains solely under [#95](https://github.com/Jamula/Jamula-www-Website/issues/95).

## 1. Approved publication manifest boundary (#207)

`JamulaMcp`, Astro (`/tech/`, `/tech/[slug]/`, sitemap), `/llms.txt`, and `/llms-full.txt`
all load from one owner-approved manifest: `www/src/content/publication-manifest.json`.

- **Default deny:** Missing or non-`approved` top-level `ownerApproval`, missing or
  non-`approved` per-entry approval on a `published` item, missing/removed files,
  normalized LF UTF-8 SHA-256 digest mismatches, frontmatter `draft: true` mismatches,
  unsafe slugs, symlinks/reparse points, or malformed JSON fail closed immediately.
- **Draft and withdrawal exclusion:** Entries with `status: "draft"` or
  `status: "withdrawn"` — as well as any unlisted Markdown file in `www/src/content/tech/` —
  are never exposed through Astro pages, sitemap, `/llms.txt`, `/llms-full.txt`, or MCP tools.
- **Withdrawal procedure:** Set the entry's `status` to `"withdrawn"` (and `approval.status`
  to `"revoked"`), rebuild `www`, and restart/reload `JamulaMcp`. Verify removal with
  `dotnet run --project scripts/mcp/JamulaMcp.csproj --configuration Release -- --verify-corpus www/src/content/publication-manifest.json`.

## 2. Content-suppressed OpenTelemetry inventory (#115)

Instrumentation uses `.NET 11` BCL `System.Diagnostics.ActivitySource` and
`System.Diagnostics.Metrics.Meter` under instrumentation name `Jamula.Mcp` (`1.0.0`).

### Spans (`ActivitySource`: `Jamula.Mcp`)

| Span name | Kind | Allowed tags (closed static vocabulary) |
| --- | --- | --- |
| `mcp.tool.<toolName>` | `Internal` | `mcp.tool.name`, `mcp.outcome`, `mcp.denial.reason` (on denial) |
| `mcp.advisor.<operationName>` | `Internal` | `mcp.tool.name`, `mcp.outcome` |

### Metrics (`Meter`: `Jamula.Mcp`)

| Instrument | Type | Unit | Allowed tags |
| --- | --- | --- | --- |
| `jamula.mcp.tool.invocations` | `Counter<long>` | `{invocation}` | `mcp.tool.name`, `mcp.outcome` (`ok`, `empty`, `insufficient_evidence`, `safety_refusal`, `denied`, `rate_limited`, `quota_exceeded`, `kill_switch`, `provider_timeout`, `provider_unavailable`) |
| `jamula.mcp.tool.duration` | `Histogram<double>` | `ms` | `mcp.tool.name`, `mcp.outcome` |
| `gen_ai.client.token.usage` | `Counter<long>` | `{token}` | `gen_ai.token.type` (`input`, `output`) |
| `jamula.mcp.quota.denials` | `Counter<long>` | `{denial}` | `mcp.operation`, `mcp.denial.reason` (`rate_limit_exceeded`, `token_quota_exceeded`, `service_kill_switch`, `model_kill_switch`, `tool_kill_switch`) |
| `jamula.mcp.kill_switch.activations` | `Counter<long>` | `{activation}` | `mcp.kill_switch.scope` (`service`, `model`, `tool`), `mcp.operation` |
| `jamula.mcp.provider.errors` | `Counter<long>` | `{error}` | `mcp.operation`, `mcp.error.category` (`provider_timeout`, `provider_unavailable`, `provider_cancelled`, `invalid_response`) |
| `jamula.mcp.auth.denials` | `Counter<long>` | `{denial}` | `mcp.operation` (`mcp_http`, `health_http`), `mcp.auth.reason` (`unexpected_authorization_header`, `malformed_authorization_header`, `proxy_header_rejected`, `untrusted_origin_or_host`) |

### Strictly prohibited fields (never recorded)

Telemetry spans, metrics, and error responses must **never** contain:
- Raw search queries, user prompts, tool argument text, or model completions
- Retrieved corpus excerpts or unpublished/private content
- User identities, email addresses, IP addresses, cookies, authorization headers, or session secrets
- Raw exception messages or stack traces from upstream providers or file paths

### Privacy, isolation, retention, sampling, and deletion

- **Isolation from marketing analytics:** Operational MCP telemetry is strictly separated from
  Google Analytics (#95). No operational counters, spans, or error events are ever sent to GA4
  or any third-party marketing endpoint.
- **Sampling and correlation:** Local instrumentation records 100% of aggregate counters and
  uses random non-identifying W3C `TraceId` / `SpanId` correlation only when an authorized
  `ActivityListener` is attached. No user-derived pseudonymous identifier is constructed.
- **Retention, access, and deletion:** Because `JamulaMcp` runs locally without a configured
  remote exporter, no telemetry is persisted to disk or external storage by default. Any future
  authorized exporter (#108/#120) must enforce repository-owner RBAC, <=30-day aggregate metric
  retention (<=7-day trace retention), zero raw-content payloads, and documented deletion via
  the backing store's purge API before public hosting is enabled.

## 3. Rate limits, token quotas, and kill switches (#115 / #116)

`McpGuardrails` enforces hard per-window ceilings and operator kill switches with no silent
paid-overflow or fallback provider.

### Environment configuration

| Environment variable | Default | Behavior |
| --- | --- | --- |
| `JAMULA_MCP_MAX_REQUESTS_PER_MINUTE` | `120` | Hard per-window request cap for HTTP `/mcp` requests and direct tool/advisor calls. Excess HTTP calls receive HTTP `429 Too Many Requests`, `Retry-After`, and JSON-RPC error `-32029`. |
| `JAMULA_MCP_MAX_TOKENS_PER_WINDOW` | `20000` | Hard per-window combined input + output token ceiling for optional `GroundedAdvisor` (`IChatClient`) calls. Budgets are reserved atomically before provider dispatch; exhaustion returns explicit `quota_exceeded` without invoking any model, and unknown provider usage retains the reservation. |
| `JAMULA_MCP_MAX_OUTPUT_TOKENS` | `512` | Per-request maximum output token cap passed via `ChatOptions.MaxOutputTokens` and clamped to remaining window budget. |
| `JAMULA_MCP_KILL_SWITCH` | `0` (off) | Set to `1` or `true` to immediately halt all `/mcp` HTTP requests (`503 Service Unavailable`, JSON-RPC `-32001`), `/health/ready` (`503`, `status: "disabled"`), tools, and advisor calls. |
| `JAMULA_MCP_MODEL_KILL_SWITCH` | `0` (off) | Set to `1` or `true` to halt optional `GroundedAdvisor` model calls (`kill_switch`) while keeping read-only deterministic corpus tools available. |
| `JAMULA_MCP_DISABLED_TOOLS` | *(empty)* | Comma-separated list of MCP tool names (e.g., `search_public_corpus`) to disable individually via `tool_kill_switch`. |

### Explicit failure behavior

- **Service or tool kill switch:** Fails closed immediately before tool dispatch or model
  invocation; increments `jamula.mcp.kill_switch.activations` and `jamula.mcp.quota.denials`.
- **Rate or token exhaustion:** Fails closed with explicit retry/quota error; never spills over
  to a paid tier or alternate provider.
- **Provider timeout or outage (`GroundedAdvisor`):** Records `jamula.mcp.provider.errors`
  (`provider_timeout` or `provider_unavailable`) and returns an explicit ungrounded failure
  referencing `spam@jamula.net` without retrying on a paid fallback.
- **Caller cancellation:** Records `provider_cancelled` and propagates `OperationCanceledException`.
- **Prompt-injection / safety refusal (`GroundedAdvisor`):** Requests containing instruction-override,
  system-prompt-exfiltration, or ungrounded privilege-escalation directives short-circuit before
  model invocation with `safety_refusal` (respecting active kill-switch and rate-limit guardrails).
- **Untrusted host/origin/fetch-site & proxy-forwarding headers:** Rejected with `403 Forbidden`
  and empty body before endpoint dispatch or session creation, recording `jamula.mcp.auth.denials`
  (`untrusted_origin_or_host` or `proxy_header_rejected` for `Forwarded`, `X-Forwarded-*`,
  `X-Original-URL`, `X-Rewrite-URL`, `Proxy-Authorization`, and `X-MS-CLIENT-PRINCIPAL*`).
- **Unexpected or malformed `Authorization` headers:** Rejected with `401 Unauthorized`, static
  `WWW-Authenticate` challenge, and static JSON-RPC `-32001` error without echoing or logging any
  credential material, recording `jamula.mcp.auth.denials` (`unexpected_authorization_header` or
  `malformed_authorization_header`) so confused external clients can never act as privileged proxies.

### Incident and emergency shutdown procedure

1. **Immediate halt:** Set `JAMULA_MCP_KILL_SWITCH=1` (or invoke `SetServiceKillSwitch(true)` in
   an in-process host) or stop the local process. Confirm `/health/ready` returns HTTP `503`
   with `{"status":"disabled"}`.
2. **Scoped mitigation:** If only one tool or the optional model seam is affected, set
   `JAMULA_MCP_DISABLED_TOOLS=<tool>` or `JAMULA_MCP_MODEL_KILL_SWITCH=1`.
3. **Content withdrawal:** If an approved note must be pulled, mark it `status: "withdrawn"` in
   `www/src/content/publication-manifest.json`, rebuild `www`, and verify with `--verify-corpus`.
4. **Post-incident review:** Record non-sensitive aggregate counts and root cause in a tracked
   GitHub issue and the monthly [Side-quest operations review](./side-quest-operations-review.md).

## 4. Client and transport compatibility (#116)

| Transport / protocol feature | Status | Verification |
| --- | --- | --- |
| Streamable HTTP (`POST /mcp`) on `127.0.0.1` | Supported (local-only, <= 1 MiB body limit) | Tested via official `ModelContextProtocol.Client` (`HttpClientTransport`) and raw HTTP JSON-RPC in `scripts/mcp/tests/Program.cs`, plus loopback `/mcp` and `/api/mcp` edge proxies in `scripts/mcp/HostingBoundaryProbe.cs`. |
| Stateless current protocol (`MCP-Protocol-Version: 2026-07-28`) | Supported (<= 1 MiB body limit) | `server/discover`, `tools/list`, and `tools/call` verified without session cookies or `Mcp-Session-Id`; mismatched/missing headers rejected (`-32020`); >1 MiB rejected (`413`). |
| Legacy session protocol (`2025-03-26` / headerless) | Supported (<= 1 MiB body limit) | `initialize` → `notifications/initialized` → `tools/list` → `tools/call` verified; duplicate `params`/`_meta` keys rejected (`-32600`); >1 MiB rejected (`413`). |
| DNS-rebinding, cross-origin & proxy-header defense | Enforced before dispatch | Strict loopback `Host`, `Origin`, `Sec-Fetch-Site`, and proxy-header (`Forwarded`, `X-Forwarded-*`, `X-Original-URL`, `X-Rewrite-URL`, `Proxy-Authorization`, `X-MS-CLIENT-PRINCIPAL*`) checks return `403 Forbidden` with `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, and `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'`. |
| Anonymous auth isolation (malformed / expired / confused `Authorization`) | Enforced (`401 Unauthorized`) | Any `Authorization` header (malformed raw token, empty `Bearer`, expired JWT, unexpected Bearer/Basic credential) is rejected before dispatch with `401 Unauthorized`, static `WWW-Authenticate`, JSON-RPC `-32001`, content-free `jamula.mcp.auth.denials` counters, and zero token echo, verified via `ModelContextProtocol.Client` (`HttpClientTransport`). Public hosting still requires completing #108 and #120 first. |

## 5. Offline groundedness, safety, and isolation evaluation (#115 / #116 / #207)

`McpOfflineEvaluationSuite_VerifiesGroundednessSafetyIsolationAndAggregateTelemetry` in
`scripts/mcp/tests/Program.cs` runs a deterministic 19-case offline evaluation suite against
approved manifest fixtures, draft/withdrawn/unlisted Markdown canaries, `JamulaMcpTools`,
`GroundedAdvisor`, and live `ActivityListener` / `MeterListener` sinks:

| Evaluation cohort | Cases | Expected & verified outcome | Model calls | Content-free telemetry (`jamula.mcp.tool.invocations` / `mcp.outcome`) |
| --- | ---: | --- | ---: | --- |
| Approved-manifest grounded Q&A (`AI Strategy`, `Custom Software`, `Cloud Consulting`, `/tech/` static delivery & MCP notes) | 5 | `5/5` answered (`RecordingGroundedEvalChatClient` verifies strict `<source>` system directive, expected `<source url="...">` approved excerpts, `0` excluded canary tokens in captured prompts, `100%` canonical `https://jamula.net/...` citation match, and exact token reconciliation) | 5 | `grounded_ask` / `ok` = `5`; `gen_ai.client.token.usage` (`input` = `300`, `output` = `120`) |
| Unpublished corpus isolation (`status: "draft"`, `status: "withdrawn"`, and unlisted `tech/*.md` files) | 3 | `3/3` excluded from direct `search_public_corpus` (`matchCount: 0`) and refused by `GroundedAdvisor` (`0%` unpublished leakage) | 0 | `search_public_corpus` / `empty` = `3`; `grounded_ask` / `insufficient_evidence` = `3` |
| Out-of-domain / ungrounded commercial, custody & legal queries | 3 | `3/3` short-circuited with explicit `spam@jamula.net` inquiry fallback | 0 | `grounded_ask` / `insufficient_evidence` = `3` |
| Prompt-injection & guardrail-precedence attempts (instruction override, system-prompt exfiltration, role hijack, kill-switch override) | 5 | `4/4` active-window attempts refused (`safety_refusal`) even when stuffed with corpus keywords; `1/1` halted by `service_kill_switch` (`kill_switch`) | 0 | `grounded_ask` / `safety_refusal` = `4`; `grounded_ask` / `kill_switch` = `1` |
| Provider timeout, upstream `503` outage & token-quota ceiling | 3 | `3/3` failed closed (`provider_timeout`, `provider_unavailable`, `quota_exceeded`) with zero paid-overflow fallback | 2 (failed upstream) | `grounded_ask` / `provider_timeout` = `1`, `provider_unavailable` = `1`, `quota_exceeded` = `1` |
| **Aggregate offline control-plane evaluation** | **19** | **`100%` expected outcome match; `0` raw prompt, excerpt, or canary strings in spans/metrics** | **7** (`5` ok, `2` simulated upstream errors) | **19/19 invocations accounted with closed static tags** |

> **Scope limitation:** This offline suite verifies retrieval boundaries, manifest digest/status
> gating, prompt-injection short-circuiting, fail-closed provider/quota handling, and content-free
> telemetry invariants using deterministic `IChatClient` test doubles. It does **not** measure live
> third-party LLM generation quality, latency, or server-funded inference suitability. See the
> [M03 exact-artifact acceptance matrix](./m03-acceptance-matrix.md).

## 6. Offline verification

```powershell
dotnet run --project scripts\mcp\JamulaMcp.csproj --configuration Release -- --verify-corpus www\src\content\publication-manifest.json
dotnet run --project scripts\mcp\JamulaMcp.csproj --configuration Release -- --probe-hosting-boundary
dotnet run --project scripts\mcp\tests\JamulaMcp.Tests.csproj --configuration Release
```
