using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using JamulaAccelerator.Api;
using JamulaAccelerator.Authorization;
using JamulaAccelerator.Connectors;
using JamulaAccelerator.Rag;
using JamulaAccelerator.Telemetry;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ApiProgram = JamulaAccelerator.Api.Program;

void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException($"Check failed: {message}");
    }
}

void ExpectThrows<T>(Action action, string message) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(T).Name}: {message}");
}

var tenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
var directoryTenantId = Guid.Parse("33333333-3333-3333-3333-333333333333");
var wrongDirectoryTenantId = Guid.Parse("77777777-7777-7777-7777-777777777777");
var viewerUserId = Guid.Parse("22222222-2222-2222-2222-222222222222");
var viewerOid = Guid.Parse("44444444-4444-4444-4444-444444444444");
var adminUserId = Guid.Parse("55555555-5555-5555-5555-555555555555");
var adminOid = Guid.Parse("66666666-6666-6666-6666-666666666666");
var unknownOid = Guid.Parse("88888888-8888-8888-8888-888888888888");
var adminOnlyUserId = Guid.Parse("99999999-9999-9999-9999-999999999999");
var adminOnlyOid = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
var noRoleUserId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
var noRoleOid = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
const string clientId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
const string audience = "api://aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";

// 1. Validate SingleTenantEntraOptions guard rails.
ExpectThrows<InvalidOperationException>(() => new SingleTenantEntraOptions().Validate(), "Empty TenantId must fail.");
ExpectThrows<InvalidOperationException>(() => new SingleTenantEntraOptions { TenantId = tenantId }.Validate(), "Empty DirectoryTenantId must fail.");
ExpectThrows<InvalidOperationException>(() => new SingleTenantEntraOptions { TenantId = tenantId, DirectoryTenantId = directoryTenantId }.Validate(), "Empty ClientId must fail.");
ExpectThrows<InvalidOperationException>(() => new SingleTenantEntraOptions { TenantId = tenantId, DirectoryTenantId = directoryTenantId, ClientId = clientId }.Validate(), "Empty Audience must fail.");
ExpectThrows<InvalidOperationException>(() => new SingleTenantEntraOptions
{
    TenantId = tenantId, DirectoryTenantId = directoryTenantId, ClientId = clientId, Audience = audience,
    Instance = "https://login.microsoftonline.com/common/"
}.Validate(), "Multi-tenant /common authority must be rejected.");
ExpectThrows<InvalidOperationException>(() => new SingleTenantEntraOptions
{
    TenantId = tenantId, DirectoryTenantId = directoryTenantId, ClientId = clientId, Audience = audience,
    Instance = "https://login.microsoftonline.com/organizations/"
}.Validate(), "Multi-tenant /organizations authority must be rejected.");
ExpectThrows<InvalidOperationException>(() => new SingleTenantEntraOptions
{
    TenantId = tenantId, DirectoryTenantId = directoryTenantId, ClientId = clientId, Audience = audience,
    AuthenticationScheme = " "
}.Validate(), "Blank AuthenticationScheme must fail.");
ExpectThrows<InvalidOperationException>(() => new SingleTenantEntraOptions
{
    TenantId = tenantId, DirectoryTenantId = directoryTenantId, ClientId = clientId, Audience = audience,
    MaxAclStaleness = TimeSpan.Zero
}.Validate(), "Non-positive MaxAclStaleness must fail.");

var boundConfig = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["JamulaAccelerator:TenantId"] = tenantId.ToString("D"),
        ["JamulaAccelerator:DirectoryTenantId"] = directoryTenantId.ToString("D"),
        ["JamulaAccelerator:ClientId"] = clientId,
        ["JamulaAccelerator:Audience"] = audience
    })
    .Build();
var parsedOptions = SingleTenantEntraOptions.FromConfiguration(boundConfig);
parsedOptions.Validate();
Check(parsedOptions.TenantId == tenantId && parsedOptions.DirectoryTenantId == directoryTenantId,
    "FromConfiguration must bind JamulaAccelerator section.");

// 2. Verify fail-closed default AI clients never make external calls and fail closed.
using (var failChat = new FailClosedChatClient())
using (var failEmb = new FailClosedEmbeddingGenerator())
{
    var chatResp = await failChat.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]);
    Check(string.IsNullOrEmpty(chatResp.Text) && failChat.GetService(typeof(string)) is null,
        "FailClosedChatClient must return empty response.");
    var updates = 0;
    await foreach (var _ in failChat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
    {
        updates++;
    }
    Check(updates == 0, "FailClosedChatClient streaming must yield zero updates.");
    var embResp = await failEmb.GenerateAsync(["hi"]);
    Check(embResp.Count == 0 && failEmb.GetService(typeof(string)) is null,
        "FailClosedEmbeddingGenerator must return empty embeddings.");
}

// 3. Offline RSA keypair & StaticConfigurationManager for real Microsoft.Identity.Web JWT validation.
using var rsa = RSA.Create(2048);
var signingKey = new RsaSecurityKey(rsa) { KeyId = "offline-entra-key-1" };
var v2Issuer = $"https://login.microsoftonline.com/{directoryTenantId:D}/v2.0";
var oidcConfig = new OpenIdConnectConfiguration { Issuer = v2Issuer };
oidcConfig.SigningKeys.Add(signingKey);
var offlineOidcManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(oidcConfig);

var clock = TimeProvider.System;
var now = clock.GetUtcNow();

string IssueEntraJwt(
    Guid tid,
    Guid oid,
    string[] roles,
    string? customIssuer = null,
    string? customAudience = null,
    DateTimeOffset? notBefore = null,
    DateTimeOffset? expires = null)
{
    var claims = new List<Claim>
    {
        new("tid", tid.ToString("D")),
        new("oid", oid.ToString("D"))
    };
    foreach (var role in roles)
    {
        claims.Add(new Claim("roles", role));
    }

    var tokenHandler = new JwtSecurityTokenHandler { MapInboundClaims = false };
    var descriptor = new SecurityTokenDescriptor
    {
        Issuer = customIssuer ?? v2Issuer,
        Audience = customAudience ?? audience,
        Subject = new ClaimsIdentity(claims),
        NotBefore = (notBefore ?? now.AddMinutes(-2)).UtcDateTime,
        Expires = (expires ?? now.AddMinutes(30)).UtcDateTime,
        SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256)
    };
    return tokenHandler.WriteToken(tokenHandler.CreateToken(descriptor));
}

// 4. Configure memberships, resource ACLs, read-only Graph connector, and deterministic AI clients.
var memberships = new InMemoryCustomerMembershipStore();
memberships.Upsert(new CustomerMembership(
    tenantId, viewerUserId, directoryTenantId, viewerOid, true,
    now.AddMinutes(-10), now.AddHours(2), [CustomerPolicies.Viewer]));
memberships.Upsert(new CustomerMembership(
    tenantId, adminUserId, directoryTenantId, adminOid, true,
    now.AddMinutes(-10), now.AddHours(2), [CustomerPolicies.Viewer, CustomerPolicies.Admin]));
memberships.Upsert(new CustomerMembership(
    tenantId, adminOnlyUserId, directoryTenantId, adminOnlyOid, true,
    now.AddMinutes(-10), now.AddHours(2), [CustomerPolicies.Admin]));
memberships.Upsert(new CustomerMembership(
    tenantId, noRoleUserId, directoryTenantId, noRoleOid, true,
    now.AddMinutes(-10), now.AddHours(2), ["unrecognized_role"]));

var acls = new InMemoryResourceAclStore();
acls.Upsert(new ResourceAclEntry(
    tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-policy-1", "v1",
    [viewerUserId, adminUserId], [CustomerPolicies.Viewer], false, now, now.AddHours(2)));

var authorizer = new LiveResourceAuthorizer(memberships, acls, clock, TimeSpan.FromMinutes(15));
const string graphItemJson = """
    {
      "id": "sp-policy-1",
      "name": "SecurityPolicy.md",
      "eTag": "v1",
      "webUrl": "https://contoso.sharepoint.com/SecurityPolicy.md",
      "size": 120,
      "lastModifiedDateTime": "2026-06-01T10:00:00Z",
      "file": { "mimeType": "text/markdown" }
    }
    """;
var graphHandler = new StubHttpHandler(new Dictionary<string, string>
{
    ["/v1.0/drives/drive-1/root/children"] = $$"""
        {
          "value": [
            {{graphItemJson}}
          ]
        }
        """,
    ["/v1.0/drives/drive-1/items/sp-policy-1"] = graphItemJson,
    ["/v1.0/drives/drive-1/items/sp-policy-1/content"] = "All connector tokens stay server-side in client Key Vault."
});
using var graphHttp = new HttpClient(graphHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
var graphConnector = new MicrosoftGraphConnector(
    MicrosoftGraphConnector.CreateDefaultPolicy(directoryTenantId, ["https://portal.client.example/cb"]),
    authorizer,
    graphHttp,
    clock,
    driveId: "drive-1");
var registry = new InMemoryConnectorRegistry();
registry.Register(graphConnector, new ConnectorConnection(
    tenantId, "conn-sp-1", MicrosoftGraphConnector.DefaultProviderId, "acct-sp",
    new HashSet<string>(StringComparer.Ordinal) { "Sites.Selected" },
    now.AddHours(2), Revoked: false));

var fakeChat = new DeterministicChatClient
{
    NextReply = "Connector tokens stay server-side in client Key Vault [source:src-1]."
};
var fakeEmbeddings = new DeterministicEmbeddingGenerator();

var entraOptions = new SingleTenantEntraOptions
{
    TenantId = tenantId,
    DirectoryTenantId = directoryTenantId,
    ClientId = clientId,
    Audience = audience
};

var deps = new AcceleratorHostDependencies
{
    EntraOptions = entraOptions,
    BudgetOptions = new RagBudgetOptions { MaxRequestsPerDeployment = 50 },
    TimeProvider = clock,
    MembershipStore = memberships,
    ResourceAclStore = acls,
    ConnectorRegistry = registry,
    ChatClient = fakeChat,
    EmbeddingGenerator = fakeEmbeddings,
    OfflineOidcConfigurationManager = offlineOidcManager,
    OtlpEndpoint = "",
    LoopbackPort = 0
};

// Verify --validate-config via Program.Main (configuration-driven startup with default dependencies) and RunMainAsync.
Check(await ApiProgram.Main([
    "--validate-config",
    $"--JamulaAccelerator:TenantId={tenantId:D}",
    $"--JamulaAccelerator:DirectoryTenantId={directoryTenantId:D}",
    $"--JamulaAccelerator:ClientId={clientId}",
    $"--JamulaAccelerator:Audience={audience}"
]) == 0, "Program.Main --validate-config with default dependencies must exit 0.");

// Verify configuration-driven startup binds non-default JamulaAccelerator:Budget values and clears default Console/Debug loggers.
await using (var configApp = AcceleratorApiHost.BuildApp([
    $"--JamulaAccelerator:TenantId={tenantId:D}",
    $"--JamulaAccelerator:DirectoryTenantId={directoryTenantId:D}",
    $"--JamulaAccelerator:ClientId={clientId}",
    $"--JamulaAccelerator:Audience={audience}",
    "--JamulaAccelerator:Budget:MaxRequestsPerDeployment=7",
    "--JamulaAccelerator:Budget:MaxTotalTokensPerDeployment=1234",
    "--JamulaAccelerator:Budget:MaxEstimatedCostUsd=1.50"
]))
{
    var quotaSnapshot = configApp.Services.GetRequiredService<DeploymentQuotaGuard>().GetSnapshot();
    Check(quotaSnapshot.MaxRequests == 7
        && quotaSnapshot.MaxTokens == 1234
        && quotaSnapshot.MaxEstimatedCostUsd == 1.50m,
        $"Configuration-driven startup must bind non-default JamulaAccelerator:Budget values (got {quotaSnapshot}).");

    var loggerProviders = configApp.Services.GetServices<ILoggerProvider>().ToArray();
    Check(loggerProviders.All(provider =>
        !provider.GetType().Name.Contains("Console", StringComparison.OrdinalIgnoreCase)
        && !provider.GetType().Name.Contains("Debug", StringComparison.OrdinalIgnoreCase)),
        "Non-loopback host must clear default Console and Debug logging providers.");
}

Check(await ApiProgram.RunMainAsync(["--validate-config"], deps) == 0, "--validate-config must exit 0.");
using (var quickStop = new CancellationTokenSource(TimeSpan.FromMilliseconds(150)))
{
    Check(await ApiProgram.RunMainAsync([], deps, quickStop.Token) == 0, "RunMainAsync graceful shutdown must exit 0.");
}

// Verify direct AcceleratorMcpTools calls outside an authenticated HTTP request fail closed.
var noHttpContextAccessor = new Microsoft.AspNetCore.Http.HttpContextAccessor();
using (var probeApp = AcceleratorApiHost.BuildApp([], deps))
{
    var standaloneTools = new AcceleratorMcpTools(
        noHttpContextAccessor,
        probeApp.Services.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationService>(),
        probeApp.Services.GetRequiredService<CitedRagService>(),
        probeApp.Services.GetRequiredService<DeploymentQuotaGuard>());
    Check((await standaloneTools.RagQueryAuthorizedAsync("test")).Contains("\"authorized\":false", StringComparison.Ordinal),
        "MCP rag_query_authorized without HttpContext must fail closed.");
    Check((await standaloneTools.ListAuthorizedSourcesAsync()).Contains("\"authorized\":false", StringComparison.Ordinal),
        "MCP list_authorized_sources without HttpContext must fail closed.");
    Check((await standaloneTools.GetDeploymentQuotaStatusAsync()).Contains("\"authorized\":false", StringComparison.Ordinal),
        "MCP get_deployment_quota_status without HttpContext must fail closed.");
}

var capturedActivities = new List<Activity>();
using var activityListener = new ActivityListener
{
    ShouldListenTo = source => source.Name == OperationTelemetry.InstrumentationName,
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
    ActivityStopped = activity => capturedActivities.Add(activity)
};
ActivitySource.AddActivityListener(activityListener);

await using var app = AcceleratorApiHost.BuildApp([], deps);
await app.StartAsync();
try
{
    var address = app.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    using var http = new HttpClient { BaseAddress = new Uri(address) };

    var viewerToken = IssueEntraJwt(directoryTenantId, viewerOid, [CustomerPolicies.Viewer]);
    var adminToken = IssueEntraJwt(directoryTenantId, adminOid, [CustomerPolicies.Viewer, CustomerPolicies.Admin]);
    var adminOnlyToken = IssueEntraJwt(directoryTenantId, adminOnlyOid, [CustomerPolicies.Admin]);
    var noRoleToken = IssueEntraJwt(directoryTenantId, noRoleOid, ["unrecognized_role"]);
    var noMembershipToken = IssueEntraJwt(directoryTenantId, unknownOid, [CustomerPolicies.Viewer]);
    var wrongTenantToken = IssueEntraJwt(wrongDirectoryTenantId, viewerOid, [CustomerPolicies.Viewer],
        customIssuer: $"https://login.microsoftonline.com/{wrongDirectoryTenantId:D}/v2.0");
    var wrongAudienceToken = IssueEntraJwt(directoryTenantId, viewerOid, [CustomerPolicies.Viewer],
        customAudience: "api://wrong-audience");
    var expiredToken = IssueEntraJwt(directoryTenantId, viewerOid, [CustomerPolicies.Viewer],
        notBefore: now.AddMinutes(-30), expires: now.AddMinutes(-10));

    HttpRequestMessage WithBearer(HttpMethod method, string path, string? token, HttpContent? content = null)
    {
        var req = new HttpRequestMessage(method, path) { Content = content };
        if (token is not null)
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return req;
    }

    // Health checks allow anonymous liveness/readiness probes.
    Check((await http.GetAsync("/health")).StatusCode == HttpStatusCode.OK, "/health must return 200.");
    Check((await http.GetAsync("/alive")).StatusCode == HttpStatusCode.OK, "/alive must return 200.");

    // Unauthenticated, wrong-tenant, wrong-audience, and expired tokens fail with 401.
    Check((await http.SendAsync(WithBearer(HttpMethod.Get, "/api/sources", null))).StatusCode == HttpStatusCode.Unauthorized,
        "Unauthenticated /api/sources must return 401.");
    Check((await http.SendAsync(WithBearer(HttpMethod.Post, "/api/rag/query", null, JsonContent.Create(new RagQueryRequest("hi"))))).StatusCode == HttpStatusCode.Unauthorized,
        "Unauthenticated /api/rag/query must return 401.");
    Check((await http.SendAsync(WithBearer(HttpMethod.Post, "/api/admin/kill-switch", adminToken, new StringContent("null", Encoding.UTF8, "application/json")))).StatusCode == HttpStatusCode.BadRequest,
        "Null kill-switch payload must return 400.");
    Check((await http.SendAsync(WithBearer(HttpMethod.Get, "/api/sources", wrongTenantToken))).StatusCode == HttpStatusCode.Unauthorized,
        "Cross-tenant Entra JWT must be rejected with 401.");
    Check((await http.SendAsync(WithBearer(HttpMethod.Get, "/api/sources", wrongAudienceToken))).StatusCode == HttpStatusCode.Unauthorized,
        "Wrong-audience Entra JWT must be rejected with 401.");
    Check((await http.SendAsync(WithBearer(HttpMethod.Get, "/api/sources", expiredToken))).StatusCode == HttpStatusCode.Unauthorized,
        "Expired Entra JWT must be rejected with 401.");

    // Authenticated Entra user without server-owned membership fails with 403.
    Check((await http.SendAsync(WithBearer(HttpMethod.Get, "/api/sources", noMembershipToken))).StatusCode == HttpStatusCode.Forbidden,
        "Missing server membership must return 403.");

    // Deny-by-default fallback policy denies /api/default-denied even for an authenticated admin!
    Check((await http.SendAsync(WithBearer(HttpMethod.Get, "/api/default-denied", adminToken))).StatusCode == HttpStatusCode.Forbidden,
        "FallbackPolicy must deny unprotected routes even for valid admin JWT.");

    // Valid viewer can list authorized sources and run cited RAG query.
    var sourcesResp = await http.SendAsync(WithBearer(HttpMethod.Get, "/api/sources", viewerToken));
    var sourcesBody = await sourcesResp.Content.ReadAsStringAsync();
    Check(sourcesResp.StatusCode == HttpStatusCode.OK && sourcesBody.Contains("sp-policy-1", StringComparison.Ordinal),
        "Viewer /api/sources must return authorized source.");

    const string canaryQuestion = "Where are connector tokens stored? canary-secret-phrase-42";
    var badQueryResp = await http.SendAsync(WithBearer(HttpMethod.Post, "/api/rag/query", viewerToken,
        JsonContent.Create(new RagQueryRequest(" "))));
    Check(badQueryResp.StatusCode == HttpStatusCode.BadRequest, "Blank query must return 400.");

    var ragResp = await http.SendAsync(WithBearer(HttpMethod.Post, "/api/rag/query", viewerToken,
        JsonContent.Create(new RagQueryRequest(canaryQuestion))));
    var ragBody = await ragResp.Content.ReadAsStringAsync();
    Check(ragResp.StatusCode == HttpStatusCode.OK
        && ragBody.Contains("\"answered\":true", StringComparison.Ordinal)
        && ragBody.Contains("sp-policy-1", StringComparison.Ordinal),
        "Viewer /api/rag/query must return verified cited answer.");
    Check(capturedActivities.Count >= 1 && capturedActivities.All(a =>
        !a.TagObjects.Any(t => (t.Value?.ToString() ?? "").Contains("canary-secret-phrase-42", StringComparison.Ordinal))),
        "Captured telemetry must suppress query content.");

    // Role enforcement: viewer cannot toggle kill-switch (403); admin can (200), then RAG fails closed (503).
    var viewerKill = await http.SendAsync(WithBearer(HttpMethod.Post, "/api/admin/kill-switch", viewerToken,
        JsonContent.Create(new KillSwitchUpdateRequest(true, "unauthorized"))));
    Check(viewerKill.StatusCode == HttpStatusCode.Forbidden, "Viewer must be denied /api/admin/kill-switch.");

    var adminKill = await http.SendAsync(WithBearer(HttpMethod.Post, "/api/admin/kill-switch", adminToken,
        JsonContent.Create(new KillSwitchUpdateRequest(true, "cost-cap"))));
    Check(adminKill.StatusCode == HttpStatusCode.OK, "Admin must be allowed /api/admin/kill-switch.");

    var killedRag = await http.SendAsync(WithBearer(HttpMethod.Post, "/api/rag/query", viewerToken,
        JsonContent.Create(new RagQueryRequest("Where are tokens stored?"))));
    Check(killedRag.StatusCode == HttpStatusCode.ServiceUnavailable,
        "Active kill-switch must return 503 ServiceUnavailable.");

    // Re-enable AI for MCP integration tests.
    var adminReset = await http.SendAsync(WithBearer(HttpMethod.Post, "/api/admin/kill-switch", adminToken,
        JsonContent.Create(new KillSwitchUpdateRequest(false, null))));
    Check(adminReset.StatusCode == HttpStatusCode.OK, "Admin reset kill-switch must succeed.");

    // 5. Official ModelContextProtocol.AspNetCore /mcp endpoint integration tests.
    async Task<(HttpStatusCode Status, string Body, string? SessionId)> PostMcpAsync(
        string? token, string jsonRpc, string? sessionId = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(jsonRpc, Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (token is not null)
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        if (!string.IsNullOrEmpty(sessionId))
        {
            req.Headers.Add("Mcp-Session-Id", sessionId);
        }

        using var resp = await http.SendAsync(req);
        var sid = resp.Headers.TryGetValues("Mcp-Session-Id", out var values) ? values.FirstOrDefault() : sessionId;
        return (resp.StatusCode, await resp.Content.ReadAsStringAsync(), sid);
    }

    // Unauthenticated MCP call is rejected with 401; missing membership or unrecognized role is rejected with 403.
    var anonMcp = await PostMcpAsync(null,
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}""");
    Check(anonMcp.Status == HttpStatusCode.Unauthorized, "Unauthenticated /mcp must return 401.");
    var noMembershipMcp = await PostMcpAsync(noMembershipToken,
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}""");
    Check(noMembershipMcp.Status == HttpStatusCode.Forbidden, "MCP caller without server membership must return 403.");
    var noRoleMcp = await PostMcpAsync(noRoleToken,
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}""");
    Check(noRoleMcp.Status == HttpStatusCode.Forbidden, "MCP caller without Viewer/Member/Admin role must return 403.");

    // Viewer MCP session: initialize -> tools/list -> rag_query_authorized -> list_authorized_sources -> admin tool denied.
    var initViewer = await PostMcpAsync(viewerToken,
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"viewer-mcp","version":"1.0"}}}""");
    Check(initViewer.Status == HttpStatusCode.OK && initViewer.Body.Contains("jamula-accelerator-mcp", StringComparison.Ordinal),
        $"Viewer MCP initialize failed: {(int)initViewer.Status} {initViewer.Body}");
    await PostMcpAsync(viewerToken, """{"jsonrpc":"2.0","method":"notifications/initialized"}""", initViewer.SessionId);

    var mcpRag = await PostMcpAsync(viewerToken,
        """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"rag_query_authorized","arguments":{"question":"Where are connector tokens stored?"}}}""",
        initViewer.SessionId);
    Check(mcpRag.Status == HttpStatusCode.OK && mcpRag.Body.Contains("sp-policy-1", StringComparison.Ordinal),
        $"MCP rag_query_authorized must return cited answer: {mcpRag.Body}");

    var mcpSources = await PostMcpAsync(viewerToken,
        """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"list_authorized_sources","arguments":{}}}""",
        initViewer.SessionId);
    Check(mcpSources.Status == HttpStatusCode.OK && mcpSources.Body.Contains("SecurityPolicy.md", StringComparison.Ordinal),
        $"MCP list_authorized_sources must return authorized metadata: {mcpSources.Body}");

    var mcpViewerQuota = await PostMcpAsync(viewerToken,
        """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"get_deployment_quota_status","arguments":{}}}""",
        initViewer.SessionId);
    Check(mcpViewerQuota.Status == HttpStatusCode.OK && mcpViewerQuota.Body.Contains("forbidden", StringComparison.Ordinal),
        $"Viewer calling admin MCP quota tool must fail closed: {mcpViewerQuota.Body}");

    // Admin MCP session: get_deployment_quota_status succeeds.
    var initAdmin = await PostMcpAsync(adminToken,
        """{"jsonrpc":"2.0","id":10,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"admin-mcp","version":"1.0"}}}""");
    await PostMcpAsync(adminToken, """{"jsonrpc":"2.0","method":"notifications/initialized"}""", initAdmin.SessionId);
    var mcpAdminQuota = await PostMcpAsync(adminToken,
        """{"jsonrpc":"2.0","id":11,"method":"tools/call","params":{"name":"get_deployment_quota_status","arguments":{}}}""",
        initAdmin.SessionId);
    Check(mcpAdminQuota.Status == HttpStatusCode.OK && mcpAdminQuota.Body.Contains("maxRequests", StringComparison.Ordinal),
        $"Admin calling MCP quota tool must succeed: {mcpAdminQuota.Body}");

    // Admin-only MCP session (customer_admin without customer_viewer):
    // transport gate allows Admin, quota tool succeeds, viewer-only tools fail closed.
    var initAdminOnly = await PostMcpAsync(adminOnlyToken,
        """{"jsonrpc":"2.0","id":20,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"admin-only-mcp","version":"1.0"}}}""");
    Check(initAdminOnly.Status == HttpStatusCode.OK && initAdminOnly.Body.Contains("jamula-accelerator-mcp", StringComparison.Ordinal),
        $"Admin-only MCP initialize must succeed: {(int)initAdminOnly.Status} {initAdminOnly.Body}");
    await PostMcpAsync(adminOnlyToken, """{"jsonrpc":"2.0","method":"notifications/initialized"}""", initAdminOnly.SessionId);

    var mcpAdminOnlyQuota = await PostMcpAsync(adminOnlyToken,
        """{"jsonrpc":"2.0","id":21,"method":"tools/call","params":{"name":"get_deployment_quota_status","arguments":{}}}""",
        initAdminOnly.SessionId);
    Check(mcpAdminOnlyQuota.Status == HttpStatusCode.OK
        && mcpAdminOnlyQuota.Body.Contains("maxRequests", StringComparison.Ordinal)
        && !mcpAdminOnlyQuota.Body.Contains("forbidden", StringComparison.Ordinal),
        $"Admin-only caller must be allowed get_deployment_quota_status: {mcpAdminOnlyQuota.Body}");

    var mcpAdminOnlyRag = await PostMcpAsync(adminOnlyToken,
        """{"jsonrpc":"2.0","id":22,"method":"tools/call","params":{"name":"rag_query_authorized","arguments":{"question":"Where are connector tokens stored?"}}}""",
        initAdminOnly.SessionId);
    Check(mcpAdminOnlyRag.Status == HttpStatusCode.OK && mcpAdminOnlyRag.Body.Contains("unauthorized", StringComparison.Ordinal),
        $"Admin-only caller must be denied rag_query_authorized: {mcpAdminOnlyRag.Body}");

    var mcpAdminOnlySources = await PostMcpAsync(adminOnlyToken,
        """{"jsonrpc":"2.0","id":23,"method":"tools/call","params":{"name":"list_authorized_sources","arguments":{}}}""",
        initAdminOnly.SessionId);
    Check(mcpAdminOnlySources.Status == HttpStatusCode.OK && mcpAdminOnlySources.Body.Contains("unauthorized", StringComparison.Ordinal),
        $"Admin-only caller must be denied list_authorized_sources: {mcpAdminOnlySources.Body}");

    // Live ACL revocation immediately blocks subsequent RAG query even with valid viewer JWT!
    acls.Revoke(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-policy-1");
    var postRevokeRag = await http.SendAsync(WithBearer(HttpMethod.Post, "/api/rag/query", viewerToken,
        JsonContent.Create(new RagQueryRequest("Where are connector tokens stored?"))));
    var postRevokeBody = await postRevokeRag.Content.ReadAsStringAsync();
    Check(postRevokeRag.StatusCode == HttpStatusCode.OK && postRevokeBody.Contains("\"answered\":false", StringComparison.Ordinal),
        "Revoked resource ACL must immediately fail closed.");

    // Live membership revocation immediately blocks subsequent requests with 403!
    memberships.Revoke(directoryTenantId, viewerOid);
    var postMemRevoke = await http.SendAsync(WithBearer(HttpMethod.Get, "/api/sources", viewerToken));
    Check(postMemRevoke.StatusCode == HttpStatusCode.Forbidden,
        "Revoked server membership must immediately fail with 403.");
}
finally
{
    await app.StopAsync();
}

Console.WriteLine("Api offline Microsoft.Identity.Web Entra JWT, RBAC, ACL revocation, telemetry, and MCP integration tests passed.");

internal sealed class StubHttpHandler(IReadOnlyDictionary<string, string> routes) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = request.RequestUri!.PathAndQuery;
        return Task.FromResult(CreateResponse(key));
    }

    private HttpResponseMessage CreateResponse(string key)
    {
        if (!routes.TryGetValue(key, out var body))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var content = new StringContent(body, Encoding.UTF8, "application/json");
        HttpResponseMessage? response = null;
        try
        {
            response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Content = content;
            return response;
        }
        catch
        {
            response?.Dispose();
            content.Dispose();
            throw;
        }
    }
}

internal sealed class DeterministicChatClient : IChatClient
{
    public string NextReply { get; set; } = string.Empty;

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, NextReply))
        {
            Usage = new UsageDetails { InputTokenCount = 50, OutputTokenCount = 25 }
        });

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}

internal sealed class DeterministicEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
            values.Select(_ => new Embedding<float>(new float[] { 1f, 0.5f })).ToList()));

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
