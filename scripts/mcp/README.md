# Jamula read-only MCP server for the public corpus (`.NET 11`)

A local Model Context Protocol (`MCP`) server and vendor-neutral
`Microsoft.Extensions.AI` (`IChatClient`) seam targeting `.NET 11` (`net11.0`).

## Scope, manifest boundary, and cost controls

`JamulaMcp` binds strictly to `127.0.0.1`, rejects unexpected `Host`,
`Origin`, `Sec-Fetch-Site`, and proxy-forwarding headers (`Forwarded`,
`X-Forwarded-*`, `X-Original-URL`, `X-Rewrite-URL`, `Proxy-Authorization`,
`X-MS-CLIENT-PRINCIPAL*`) with `403 Forbidden`
and rejects unexpected or malformed `Authorization` headers with `401 Unauthorized`
before endpoint dispatch, and serves read-only, manifest-verified tools over Jamula's single
owner-approved publication manifest (`www/src/content/publication-manifest.json`)
with content-suppressed `.NET 11` OpenTelemetry (`ActivitySource` and `Meter`)
instrumentation and per-window rate/quota kill switches. This is a local endpoint,
not a publicly hosted service; public hosting and a hard zero-spend boundary
have not been qualified. See the
[current hosting assessment](../../docs/architecture/side-quests-feasibility.md),
the [MCP telemetry, quota, and transport runbook](../../docs/operations/mcp-telemetry-runbook.md),
and the [M03 exact-artifact acceptance matrix](../../docs/operations/m03-acceptance-matrix.md).

`PublicCorpus` fails closed on missing or non-`approved` owner/entry approvals,
normalized SHA-256 digest mismatches, missing files, frontmatter `draft: true`
mismatches, symlinks/reparse points, and malformed manifests. Entries marked
`draft` or `withdrawn`, as well as unlisted Markdown files in
`www/src/content/tech/`, are excluded identically across Astro, `/llms.txt`,
`/llms-full.txt`, sitemap, and MCP.

Its registered read-only tools are:

- `get_jamula_overview` — approved baseline capabilities, canonical URLs, and
  inquiry path loaded directly from `publication-manifest.json`.
- `list_tech_notes` — approved published technical notes with canonical URLs,
  dates, SHA-256 digests, and summaries.
- `search_public_corpus` — deterministic ranked keyword search with bounded
  excerpts and canonical citation URLs.

### Quotas and kill switches

Operator controls are configured via environment variables (documented in
`docs/operations/mcp-telemetry-runbook.md`):

- `JAMULA_MCP_MAX_REQUESTS_PER_MINUTE` (default `120`) — returns HTTP `429` +
  `Retry-After` + JSON-RPC `-32029` when exceeded.
- `JAMULA_MCP_MAX_TOKENS_PER_WINDOW` (default `20000`) — caps optional
  `GroundedAdvisor` model token usage without paid overflow.
- `JAMULA_MCP_KILL_SWITCH=1` — halts `/mcp` and `/health/ready` with HTTP `503`.
- `JAMULA_MCP_MODEL_KILL_SWITCH=1` — halts optional `GroundedAdvisor` model calls.
- `JAMULA_MCP_DISABLED_TOOLS` — comma-separated tool names to disable individually.

Modern MCP requests must include `MCP-Protocol-Version`; requests that identify
themselves as modern without it, or carry mismatched version metadata, are
rejected. Legacy and headerless requests remain supported, and all `/mcp`
request bodies enforce a 1 MiB limit (`413 Payload Too Large`). Duplicate keys
directly in legacy or headerless `params` or `_meta` objects are rejected with a
JSON-RPC invalid-request error.

The registered tools make no model calls. An MCP client may bring its own model
and incur inference charges; hosting, network, telemetry, and other infrastructure
may also incur costs. No total-cost or free-operation guarantee is implied.

If server-side inference is later authorized (for example inside a client's
own Azure tenant in `M05`), `GroundedAdvisor` demonstrates the separate vendor-neutral
`Microsoft.Extensions.AI.IChatClient` pattern: ungrounded questions short-circuit
without calling the model, kill switches/quotas/provider errors fail closed with
explicit outcomes, and grounded responses record content-free
`gen_ai.client.token.usage` counters without logging prompts or completions.
`GroundedAdvisor` is not exposed as an MCP tool.

## Run or verify offline

```powershell
dotnet run --project scripts/mcp/JamulaMcp.csproj --configuration Release -- --port 5180
dotnet run --project scripts/mcp/JamulaMcp.csproj --configuration Release -- --verify-corpus www/src/content/publication-manifest.json
dotnet run --project scripts/mcp/JamulaMcp.csproj --configuration Release -- --probe-hosting-boundary
dotnet run --project scripts/mcp/JamulaMcp.csproj --configuration Release -- --verify-acceptance-gate www/src/content/publication-manifest.json
dotnet run --project scripts/mcp/tests/JamulaMcp.Tests.csproj --configuration Release
```

`--verify-acceptance-gate <manifest-path>` copies `publication-manifest.json`
and its published `tech/<id>.md` notes into a per-run temporary snapshot
directory, decodes those snapshot files with strict UTF-8 (rejecting invalid
UTF-8 or UTF-16 byte-order-mark re-encodings), validates
`ownerApproval.status == "approved"`, normalized LF SHA-256 digests for all
approved entries, and comparison of the manifest file's normalized LF SHA-256
against `HostingBoundaryProbe.ApprovedM03ManifestSha256`, runs the loopback
security and `/mcp` + `/api/mcp` boundary self-checks (`127.0.0.1` binding,
`Host`/`Origin`/`Sec-Fetch-Site` `403`, `Authorization` `401`, `X-Forwarded-*`
`403`, exact `1 MiB` `200` and exact `1 MiB + 1 byte`
chunked/`Content-Length` `413`, `429`
rate cap, `503` kill switch, and separate non-empty span + metric checks covering
span names, status descriptions, zero span events, and tags with `0` telemetry
canary leaks), and prints an LF-normalized deterministic JSON acceptance receipt
containing `serverVersion`, `serverAssemblySha256`, `manifestVersion`,
`manifestSha256`, `approvedEntryDigests`, `allChecksPassed`,
`localLoopbackAccepted: true`, `publicHostingAuthorized: false`, and
`publicExposureBlockers` (plus a path-free `failureCode` on failure, with
diagnostics written separately to `stderr`), exiting `0` when all local M03
acceptance invariants pass and `1` on any failure.

The documented root-relative command works when `dotnet run --project` changes
the process directory to `scripts/mcp`: only the exact documented
`www/src/content/publication-manifest.json` argument is resolved against the
current compiled assembly's repository root. Every other relative, absolute,
escaping, inaccessible, or missing argument remains bound to the caller's
requested path. A missing or non-numeric `schemaVersion`, Kestrel socket failure,
MCP/HTTP operation failure, or internal timeout produces the same fail-closed
receipt and exit code; caller cancellation still propagates. The public gate API
always executes the checks; the self-check delegate used by deterministic tests
is internal. Temporary snapshot cleanup clears copied read-only attributes and
is best-effort so cleanup failure cannot replace the gate result.
