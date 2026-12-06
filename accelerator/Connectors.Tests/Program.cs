using System.Net;
using System.Security.Claims;
using System.Text;
using JamulaAccelerator.Authorization;
using JamulaAccelerator.Connectors;
using Microsoft.AspNetCore.Authentication;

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

async Task ExpectThrowsAsync<T>(Func<Task> action, string message) where T : Exception
{
    try
    {
        await action();
    }
    catch (T)
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(T).Name}: {message}");
}

const string scheme = "client-entra";
var tenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
var otherTenantId = Guid.Parse("99999999-9999-9999-9999-999999999999");
var userId = Guid.Parse("22222222-2222-2222-2222-222222222222");
var otherUserId = Guid.Parse("88888888-8888-8888-8888-888888888888");
var directoryId = Guid.Parse("33333333-3333-3333-3333-333333333333");
var objectId = Guid.Parse("44444444-4444-4444-4444-444444444444");
var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
var clock = new FixedClock(now);

var memberships = new InMemoryCustomerMembershipStore();
var acls = new InMemoryResourceAclStore();
memberships.Upsert(new CustomerMembership(
    tenantId, userId, directoryId, objectId, true,
    now.AddMinutes(-5), now.AddHours(2), [CustomerPolicies.Viewer, CustomerPolicies.Member]));

var resolver = new CustomerContextResolver(tenantId, directoryId, scheme, memberships, clock);
var principal = new ClaimsPrincipal(new ClaimsIdentity(
[
    new Claim("tid", directoryId.ToString("D")),
    new Claim("oid", objectId.ToString("D")),
    new Claim("roles", CustomerPolicies.Viewer),
    new Claim("roles", CustomerPolicies.Member)
], "jwt", "oid", "roles"));
var authTicket = AuthenticateResult.Success(new AuthenticationTicket(
    principal,
    new AuthenticationProperties { IssuedUtc = now.AddMinutes(-1), ExpiresUtc = now.AddHours(1) },
    scheme));
var context = (await resolver.ResolveAsync(authTicket)).Context!;
var authorizer = new LiveResourceAuthorizer(memberships, acls, clock, TimeSpan.FromMinutes(15));

// 1. OAuthProviderPolicy & PKCE RFC 9700 validation tests.
ExpectThrows<ArgumentException>(() => MicrosoftGraphConnector.CreateDefaultPolicy(Guid.Empty, ["https://app.client.example/cb"]),
    "Empty Entra directory tenant must throw.");
ExpectThrows<ArgumentException>(() => new OAuthProviderPolicy("p", "http://insecure.example", "https://auth.example/o", ["https://app.example/cb"], ["read"]),
    "Non-HTTPS issuer must throw.");
ExpectThrows<ArgumentException>(() => new OAuthProviderPolicy("p", "https://issuer.example", "http://auth.example/o", ["https://app.example/cb"], ["read"]),
    "Non-HTTPS auth endpoint must throw.");
ExpectThrows<ArgumentException>(() => new OAuthProviderPolicy("p", "https://issuer.example", "https://auth.example/o", ["https://*.example/cb"], ["read"]),
    "Wildcard redirect URI must throw.");
ExpectThrows<ArgumentException>(() => new OAuthProviderPolicy("p", "https://issuer.example", "https://auth.example/o", ["https://app.example/cb"], [" "]),
    "Blank scope must throw.");

Check(!OAuthPkceGuard.IsValidCodeVerifier("short"), "Short verifier must fail.");
Check(!OAuthPkceGuard.IsValidCodeVerifier(new string('a', 129)), "Overlong verifier must fail.");
Check(!OAuthPkceGuard.IsValidCodeVerifier(new string('!', 50)), "Invalid charset verifier must fail.");
ExpectThrows<ArgumentException>(() => OAuthPkceGuard.ComputeCodeChallengeS256("bad"), "Invalid verifier must throw.");

var verifier = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
var challenge = OAuthPkceGuard.ComputeCodeChallengeS256(verifier);
var state = "state-token-with-sufficient-entropy-0123456789";
var nonce = "nonce-token-with-sufficient-entropy-0123456789";
const string redirectUri = "https://portal.client.example/oauth/callback";

var graphPolicy = MicrosoftGraphConnector.CreateDefaultPolicy(directoryId, [redirectUri]);
var drivePolicy = GoogleDriveConnector.CreateDefaultPolicy([redirectUri]);
var boxPolicy = BoxConnector.CreateDefaultPolicy([redirectUri]);

// Reject plain PKCE, invalid challenge, unlisted redirect, weak state/nonce, write scopes, empty scopes.
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Files.Read.Selected"], state, nonce, challenge, "plain"), clock),
    "PKCE plain method must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Files.Read.Selected"], state, nonce, "not-a-valid-43-char-challenge", "S256"), clock),
    "Malformed challenge must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Files.Read.Selected"], state, nonce, new string('!', 43), "S256"), clock),
    "Non-base64url challenge must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent("https://evil.example/cb", ["Files.Read.Selected"], state, nonce, challenge), clock),
    "Unlisted redirect URI must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Files.Read.Selected"], "short", nonce, challenge), clock),
    "Weak state must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, [], state, nonce, challenge), clock),
    "Empty scopes must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Files.ReadWrite.All"], state, nonce, challenge), clock),
    "Write scope escalation must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    drivePolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["https://www.googleapis.com/auth/drive"], state, nonce, challenge), clock),
    "Broad Google Drive write scope must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    boxPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["root_readwrite"], state, nonce, challenge), clock),
    "Box write scope must fail.");

// Complete callback negative checks: wrong issuer (mix-up), wrong redirect, wrong state (login-CSRF), wrong verifier, scope escalation, expired session/token/context.
var graphHandler = new StubHttpHandler(new Dictionary<string, (HttpStatusCode Status, string Body)>
{
    ["/v1.0/drives/items"] = (HttpStatusCode.OK, """
        {
          "value": [
            {
              "id": "sp-1",
              "name": "Architecture.md",
              "eTag": "etag-1",
              "webUrl": "https://contoso.sharepoint.com/docs/Architecture.md",
              "size": 128,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "text/markdown" }
            },
            {
              "id": "sp-revoked",
              "name": "Secret.txt",
              "eTag": "etag-2",
              "webUrl": "https://contoso.sharepoint.com/docs/Secret.txt",
              "size": 64,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "text/plain" }
            },
            {
              "id": "sp-exe",
              "name": "Binary.exe",
              "eTag": "etag-3",
              "webUrl": "https://contoso.sharepoint.com/docs/Binary.exe",
              "size": 64,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "application/octet-stream" }
            },
            {
              "id": ""
            }
          ]
        }
        """),
    ["/v1.0/drives/items/sp-1/content"] = (HttpStatusCode.OK, "Single-tenant Aspire architecture guide."),
    ["/v1.0/drives/items/sp-revoked/content"] = (HttpStatusCode.OK, "Revoked content.")
});

var driveHandler = new StubHttpHandler(new Dictionary<string, (HttpStatusCode Status, string Body)>
{
    ["/drive/v3/files?fields=files(id,name,version,webViewLink,mimeType,size,modifiedTime)"] = (HttpStatusCode.OK, """
        {
          "files": [
            {
              "id": "gd-1",
              "name": "Runbook.txt",
              "version": "4",
              "webViewLink": "https://drive.google.com/file/d/gd-1/view",
              "mimeType": "text/plain",
              "size": "96",
              "modifiedTime": "2026-06-01T11:00:00Z"
            },
            {
              "id": "gd-num-size",
              "name": "MissingFields.txt",
              "size": 42
            }
          ]
        }
        """),
    ["/drive/v3/files/gd-1?alt=media"] = (HttpStatusCode.OK, "Google Drive incident response runbook.")
});

var boxHandler = new StubHttpHandler(new Dictionary<string, (HttpStatusCode Status, string Body)>
{
    ["/2.0/folders/0/items"] = (HttpStatusCode.OK, """
        {
          "entries": [
            {
              "id": "box-1",
              "name": "Policy.json",
              "etag": "b-1",
              "mime_type": "application/json",
              "size": 88,
              "modified_at": "2026-06-01T11:30:00Z",
              "shared_link": { "url": "https://app.box.com/file/box-1" }
            },
            {
              "id": ""
            }
          ]
        }
        """),
    ["/2.0/files/box-1/content"] = (HttpStatusCode.OK, "{\"retentionDays\":90}")
});

using var graphClient = new HttpClient(graphHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
using var driveClient = new HttpClient(driveHandler) { BaseAddress = new Uri("https://www.googleapis.com") };
using var boxClient = new HttpClient(boxHandler) { BaseAddress = new Uri("https://api.box.com") };

var graphConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, graphClient, clock);
var driveConnector = new GoogleDriveConnector(drivePolicy, authorizer, driveClient, clock);
var boxConnector = new BoxConnector(boxPolicy, authorizer, boxClient, clock);

var graphSession = graphConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["Files.Read.Selected"], state, nonce, challenge));

ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", verifier, "https://wrong.issuer.example", redirectUri, "acct-1", ["Files.Read.Selected"], now.AddHours(1)),
    context), "Issuer mix-up must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", verifier, graphPolicy.Issuer, "https://other.example/cb", "acct-1", ["Files.Read.Selected"], now.AddHours(1)),
    context), "Redirect mismatch must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback("wrong-state-token-01234567890123456789", "code-1", verifier, graphPolicy.Issuer, redirectUri, "acct-1", ["Files.Read.Selected"], now.AddHours(1)),
    context), "State mismatch must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, " ", verifier, graphPolicy.Issuer, redirectUri, "acct-1", ["Files.Read.Selected"], now.AddHours(1)),
    context), "Empty code must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", "short", graphPolicy.Issuer, redirectUri, "acct-1", ["Files.Read.Selected"], now.AddHours(1)),
    context), "Invalid verifier format must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", new string('z', 50), graphPolicy.Issuer, redirectUri, "acct-1", ["Files.Read.Selected"], now.AddHours(1)),
    context), "Wrong PKCE verifier must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", verifier, graphPolicy.Issuer, redirectUri, "acct-1", ["Sites.Selected"], now.AddHours(1)),
    context), "Unrequested scope escalation in callback must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", verifier, graphPolicy.Issuer, redirectUri, "acct-1", [], now.AddHours(1)),
    context), "Empty granted scopes must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", verifier, graphPolicy.Issuer, redirectUri, "acct-1", ["Files.Read.Selected"], now.AddSeconds(-1)),
    context), "Expired token must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession with { UserId = otherUserId },
    new ConnectorAuthorizationCallback(state, "code-1", verifier, graphPolicy.Issuer, redirectUri, "acct-1", ["Files.Read.Selected"], now.AddHours(1)),
    context), "Session user mismatch must fail.");

// Valid completions for all 3 providers (M365 Graph, Google Drive drive.file, Box).
var graphConn = graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", verifier, graphPolicy.Issuer, redirectUri, "m365-acct", ["Files.Read.Selected"], now.AddHours(1)),
    context);

var driveSession = driveConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, [GoogleDriveConnector.DriveFileScope], state, nonce, challenge));
var driveConn = driveConnector.CompleteAuthorization(
    driveSession,
    new ConnectorAuthorizationCallback(state, "code-2", verifier, drivePolicy.Issuer, redirectUri, "gd-acct", [GoogleDriveConnector.DriveFileScope], now.AddHours(1)),
    context);

var boxSession = boxConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["root_readonly"], state, nonce, challenge));
var boxConn = boxConnector.CompleteAuthorization(
    boxSession,
    new ConnectorAuthorizationCallback(state, "code-3", verifier, boxPolicy.Issuer, redirectUri, "box-acct", ["root_readonly"], now.AddHours(1)),
    context);

// Seed live ACLs: sp-1 authorized, sp-revoked revoked, sp-exe disallowed MIME, gd-1 authorized, box-1 authorized.
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-1", "etag-1", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-revoked", "etag-2", [userId], [], true, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-exe", "etag-3", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, GoogleDriveConnector.DefaultProviderId, "gd-1", "4", [], [CustomerPolicies.Viewer], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, BoxConnector.DefaultProviderId, "box-1", "b-1", [userId], [], false, now, now.AddHours(1)));

var graphSources = await graphConnector.ListAuthorizedSourcesAsync(context, graphConn);
Check(graphSources.Count == 1 && graphSources[0].SourceId == "sp-1", "Graph list must return only authorized allowlisted MIME source.");
var graphDoc = await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-1", "etag-1");
Check(graphDoc is not null && graphDoc.Content.Contains("Aspire architecture", StringComparison.Ordinal) && graphDoc.AclFingerprint.Length == 64,
    "Graph authorized content read must succeed with SHA-256 ACL fingerprint.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-revoked") is null,
    "Revoked Graph document must return null.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-exe") is null,
    "Disallowed MIME Graph document must return null.");

var driveSources = await driveConnector.ListAuthorizedSourcesAsync(context, driveConn);
Check(driveSources.Count == 1 && driveSources[0].SourceId == "gd-1", "Google Drive list must return authorized source.");
var driveDoc = await driveConnector.ReadAuthorizedContentAsync(context, driveConn, "gd-1", "4");
Check(driveDoc is not null && driveDoc.Content.Contains("incident response", StringComparison.Ordinal),
    "Google Drive authorized content read must succeed.");

var boxSources = await boxConnector.ListAuthorizedSourcesAsync(context, boxConn);
Check(boxSources.Count == 1 && boxSources[0].SourceId == "box-1", "Box list must return authorized source.");
var boxDoc = await boxConnector.ReadAuthorizedContentAsync(context, boxConn, "box-1", "b-1");
Check(boxDoc is not null && boxDoc.Content.Contains("retentionDays", StringComparison.Ordinal),
    "Box authorized content read must succeed.");

// Cross-tenant / cross-provider connection substitution must fail closed.
var crossTenantConn = graphConn with { TenantId = otherTenantId };
Check((await graphConnector.ListAuthorizedSourcesAsync(context, crossTenantConn)).Count == 0,
    "Cross-tenant connection must return zero sources.");
Check(!(await graphConnector.ValidateEffectiveAclAsync(context, crossTenantConn, "sp-1")).Allowed,
    "Cross-tenant ValidateEffectiveAcl must deny.");
Check((await graphConnector.ValidateEffectiveAclAsync(context, graphConn, "sp-1", "etag-1")).Allowed,
    "Valid ValidateEffectiveAcl must allow.");
await ExpectThrowsAsync<InvalidOperationException>(
    () => graphConnector.RevokeConnectionAsync(context, crossTenantConn).AsTask(),
    "Revoking another tenant's connection must throw.");

// Oversized document (>1 MiB) and HTTP error handling fail closed.
var oversizedHandler = new StubHttpHandler(new Dictionary<string, (HttpStatusCode Status, string Body)>
{
    ["/v1.0/drives/items"] = (HttpStatusCode.OK, """
        {
          "value": [
            {
              "id": "sp-1",
              "name": "Big.txt",
              "eTag": "etag-1",
              "webUrl": "https://contoso.sharepoint.com/docs/Big.txt",
              "size": 100,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "text/plain" }
            }
          ]
        }
        """),
    ["/v1.0/drives/items/sp-1/content"] = (HttpStatusCode.OK, new string('A', ReadOnlyConnectorBase.MaxDocumentBytes + 16))
});
using var oversizedClient = new HttpClient(oversizedHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
var oversizedConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, oversizedClient, clock);
Check(await oversizedConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-1", "etag-1") is null,
    "Oversized content body must fail closed.");

var errorHandler = new StubHttpHandler(new Dictionary<string, (HttpStatusCode Status, string Body)>
{
    ["/v1.0/drives/items"] = (HttpStatusCode.OK, "{}"),
    ["/drive/v3/files?fields=files(id,name,version,webViewLink,mimeType,size,modifiedTime)"] = (HttpStatusCode.ServiceUnavailable, ""),
    ["/2.0/folders/0/items"] = (HttpStatusCode.ServiceUnavailable, "")
});
using var errGraphClient = new HttpClient(errorHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
using var errDriveClient = new HttpClient(errorHandler) { BaseAddress = new Uri("https://www.googleapis.com") };
using var errBoxClient = new HttpClient(errorHandler) { BaseAddress = new Uri("https://api.box.com") };
Check((await new MicrosoftGraphConnector(graphPolicy, authorizer, errGraphClient, clock).ListAuthorizedSourcesAsync(context, graphConn)).Count == 0,
    "Missing value JSON on Graph must fail closed with empty list.");
Check((await new GoogleDriveConnector(drivePolicy, authorizer, errDriveClient, clock).ListAuthorizedSourcesAsync(context, driveConn)).Count == 0,
    "HTTP 503 catalog on Drive must fail closed with empty list.");
Check((await new BoxConnector(boxPolicy, authorizer, errBoxClient, clock).ListAuthorizedSourcesAsync(context, boxConn)).Count == 0,
    "HTTP 503 catalog on Box must fail closed with empty list.");

var emptyGraphHandler = new StubHttpHandler(new Dictionary<string, (HttpStatusCode Status, string Body)>
{
    ["/v1.0/drives/items"] = (HttpStatusCode.ServiceUnavailable, ""),
    ["/drive/v3/files?fields=files(id,name,version,webViewLink,mimeType,size,modifiedTime)"] = (HttpStatusCode.OK, "{}"),
    ["/2.0/folders/0/items"] = (HttpStatusCode.OK, "{}")
});
using var emptyGraphClient = new HttpClient(emptyGraphHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
using var emptyDriveClient = new HttpClient(emptyGraphHandler) { BaseAddress = new Uri("https://www.googleapis.com") };
using var emptyBoxClient = new HttpClient(emptyGraphHandler) { BaseAddress = new Uri("https://api.box.com") };
Check((await new MicrosoftGraphConnector(graphPolicy, authorizer, emptyGraphClient, clock).ListAuthorizedSourcesAsync(context, graphConn)).Count == 0,
    "HTTP 503 on Graph must fail closed.");
Check((await new GoogleDriveConnector(drivePolicy, authorizer, emptyDriveClient, clock).ListAuthorizedSourcesAsync(context, driveConn)).Count == 0,
    "Missing files JSON on Drive must fail closed.");
Check((await new BoxConnector(boxPolicy, authorizer, emptyBoxClient, clock).ListAuthorizedSourcesAsync(context, boxConn)).Count == 0,
    "Missing entries JSON on Box must fail closed.");

// Check connection state branches (Revoked flag, expired connection, mismatched provider, empty scopes).
Check((await graphConnector.ListAuthorizedSourcesAsync(context, graphConn with { Revoked = true })).Count == 0,
    "Revoked connection flag must fail closed.");
Check((await graphConnector.ListAuthorizedSourcesAsync(context, graphConn with { ExpiresAt = now.AddSeconds(-1) })).Count == 0,
    "Expired connection must fail closed.");
Check((await graphConnector.ListAuthorizedSourcesAsync(context, graphConn with { ProviderId = "box" })).Count == 0,
    "Provider-mismatched connection must fail closed.");
Check((await graphConnector.ListAuthorizedSourcesAsync(context, graphConn with { GrantedScopes = new HashSet<string>() })).Count == 0,
    "Empty-scope connection must fail closed.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-1", "etag-mismatch") is null,
    "Version mismatch on ReadAuthorizedContentAsync must fail closed.");

// Connection revocation tombstone blocks future reads immediately.
await graphConnector.RevokeConnectionAsync(context, graphConn);
Check((await graphConnector.ListAuthorizedSourcesAsync(context, graphConn)).Count == 0,
    "Revoked connection must list zero sources.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-1", "etag-1") is null,
    "Revoked connection must return null content.");

// Expired PKCE session and expired customer context checks.
clock.Now = graphSession.ExpiresAt.AddSeconds(1);
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", verifier, graphPolicy.Issuer, redirectUri, "acct", ["Files.Read.Selected"], clock.Now.AddHours(1)),
    context), "Expired PKCE session must fail.");
clock.Now = context.ValidUntil.AddSeconds(1);
ExpectThrows<InvalidOperationException>(() => graphConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["Files.Read.Selected"], state, nonce, challenge)),
    "Expired context BeginAuthorization must fail.");
ExpectThrows<InvalidOperationException>(() => graphConnector.CompleteAuthorization(
    graphSession,
    new ConnectorAuthorizationCallback(state, "code-1", verifier, graphPolicy.Issuer, redirectUri, "acct", ["Files.Read.Selected"], clock.Now.AddHours(1)),
    context), "Expired context CompleteAuthorization must fail.");

Console.WriteLine("Connector RFC 9700 PKCE, Graph/Drive/Box read-only adapters, and ACL revalidation tests passed.");

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class StubHttpHandler(IReadOnlyDictionary<string, (HttpStatusCode Status, string Body)> routes)
    : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Get)
        {
            throw new InvalidOperationException($"Read-only connector attempted non-GET HTTP method: {request.Method}");
        }

        var key = request.RequestUri!.PathAndQuery;
        if (routes.TryGetValue(key, out var route))
        {
            return Task.FromResult(new HttpResponseMessage(route.Status)
            {
                Content = new StringContent(route.Body, Encoding.UTF8, "application/json")
            });
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
