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
const string driveId = "b!drive-tenant-01";
const string subFolderId = "folder-sec-01";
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

Check(!OAuthPkceGuard.IsValidCodeVerifier(null), "Null verifier must fail.");
Check(!OAuthPkceGuard.IsValidCodeVerifier("short"), "Short verifier must fail.");
Check(!OAuthPkceGuard.IsValidCodeVerifier(new string('a', 129)), "Overlong verifier must fail.");
Check(!OAuthPkceGuard.IsValidCodeVerifier(new string('!', 50)), "Invalid charset verifier must fail.");
ExpectThrows<ArgumentException>(() => OAuthPkceGuard.ComputeCodeChallengeS256("bad"), "Invalid verifier must throw.");

var verifier = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
var challenge = OAuthPkceGuard.ComputeCodeChallengeS256(verifier);
var stateCounter = 0;
string NextState() => $"state-token-with-sufficient-entropy-{++stateCounter:D8}";
var state = NextState();
var nonce = "nonce-token-with-sufficient-entropy-0123456789";
const string redirectUri = "https://portal.client.example/oauth/callback";

var graphPolicy = MicrosoftGraphConnector.CreateDefaultPolicy(directoryId, [redirectUri]);
Check(graphPolicy.AllowedReadOnlyScopes.Contains("Sites.Selected")
    && graphPolicy.AllowedReadOnlyScopes.Contains("User.Read")
    && !graphPolicy.AllowedReadOnlyScopes.Contains("Files.Read.Selected"),
    "Graph default policy must permit Sites.Selected + User.Read and exclude legacy Files.Read.Selected.");
var drivePolicy = GoogleDriveConnector.CreateDefaultPolicy([redirectUri]);
var boxPolicy = BoxConnector.CreateDefaultPolicy([redirectUri]);

// Reject plain PKCE, invalid challenge, unlisted redirect, weak state/nonce, legacy/write scopes, empty scopes.
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], state, nonce, challenge, "plain"), clock),
    "PKCE plain method must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], state, nonce, "not-a-valid-43-char-challenge", "S256"), clock),
    "Malformed challenge must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], state, nonce, new string('!', 43), "S256"), clock),
    "Non-base64url challenge must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent("https://evil.example/cb", ["Sites.Selected"], state, nonce, challenge), clock),
    "Unlisted redirect URI must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], "short", nonce, challenge), clock),
    "Weak state must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, [], state, nonce, challenge), clock),
    "Empty scopes must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Files.Read.Selected"], state, nonce, challenge), clock),
    "Legacy Files.Read.Selected scope must be rejected.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Files.ReadWrite.All"], state, nonce, challenge), clock),
    "Write scope escalation must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    drivePolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["https://www.googleapis.com/auth/drive"], state, nonce, challenge), clock),
    "Broad Google Drive write scope must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateAuthorizationStart(
    boxPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["root_readwrite"], state, nonce, challenge), clock),
    "Box write scope must fail.");

// Graph constructor validation for driveId and folderId.
using var dummyClient = new HttpClient(new StubHttpHandler(new Dictionary<string, StubResponse>()))
{
    BaseAddress = new Uri("https://graph.microsoft.com")
};
ExpectThrows<ArgumentException>(() => _ = new MicrosoftGraphConnector(graphPolicy, authorizer, dummyClient, clock, " "),
    "Blank Graph driveId must throw.");
ExpectThrows<ArgumentException>(() => _ = new MicrosoftGraphConnector(graphPolicy, authorizer, dummyClient, clock, driveId, " "),
    "Blank Graph folderId must throw.");

// 2. Trusted server-side token exchange, atomic single-use PKCE store, and nonce validation.
var sessionStore = new InMemoryPkceSessionStore();
Check(!sessionStore.TryConsume(tenantId, userId, "", "state", out _), "Blank providerId must return false.");
Check(!sessionStore.TryConsume(tenantId, userId, graphPolicy.ProviderId, " ", out _), "Blank state must return false.");

var tokenExchanger = new FakeOAuthTokenExchanger((req, _) => ValueTask.FromResult(
    new OAuthTokenExchangeResult(
        $"{req.Policy.ProviderId}-acct",
        req.RequestedScopes.ToArray(),
        clock.Now.AddHours(1),
        req.ExpectedNonce)));

var escapedDrive = Uri.EscapeDataString(driveId);
var escapedFolder = Uri.EscapeDataString(subFolderId);

var graphIfMatchObserved = new List<string>();
var graphHandler = new StubHttpHandler(
    new Dictionary<string, StubResponse>
    {
        [$"/v1.0/drives/{escapedDrive}/root/children"] = new(HttpStatusCode.OK, """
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
                  "id": "sp-pdf",
                  "name": "Report.pdf",
                  "eTag": "etag-pdf",
                  "webUrl": "https://contoso.sharepoint.com/docs/Report.pdf",
                  "size": 64,
                  "lastModifiedDateTime": "2026-06-01T10:00:00Z",
                  "file": { "mimeType": "application/pdf" }
                },
                {
                  "id": "sp-docx",
                  "name": "Proposal.docx",
                  "eTag": "etag-docx",
                  "webUrl": "https://contoso.sharepoint.com/docs/Proposal.docx",
                  "size": 64,
                  "lastModifiedDateTime": "2026-06-01T10:00:00Z",
                  "file": { "mimeType": "application/vnd.openxmlformats-officedocument.wordprocessingml.document" }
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
        [$"/v1.0/drives/{escapedDrive}/items/{escapedFolder}/children"] = new(HttpStatusCode.OK, """
            {
              "value": [
                {
                  "id": "sp-sub-1",
                  "name": "SubGuide.txt",
                  "eTag": "etag-sub-1",
                  "webUrl": "https://contoso.sharepoint.com/docs/sub/SubGuide.txt",
                  "size": 64,
                  "lastModifiedDateTime": "2026-06-01T10:00:00Z",
                  "file": { "mimeType": "text/plain" }
                }
              ]
            }
            """),
        [$"/v1.0/drives/{escapedDrive}/items/sp-1"] = new(HttpStatusCode.OK, """
            {
              "id": "sp-1",
              "name": "Architecture.md",
              "eTag": "etag-1",
              "webUrl": "https://contoso.sharepoint.com/docs/Architecture.md",
              "size": 128,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "text/markdown" }
            }
            """),
        [$"/v1.0/drives/{escapedDrive}/items/sp-1/content"] = new(
            HttpStatusCode.OK,
            "Single-tenant Aspire architecture guide.",
            "text/markdown",
            new Dictionary<string, string> { ["ETag"] = "W/\"etag-1\"" }),
        [$"/v1.0/drives/{escapedDrive}/items/sp-pdf"] = new(HttpStatusCode.OK, """
            {
              "id": "sp-pdf",
              "name": "Report.pdf",
              "eTag": "etag-pdf",
              "webUrl": "https://contoso.sharepoint.com/docs/Report.pdf",
              "size": 64,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "application/pdf" }
            }
            """),
        [$"/v1.0/drives/{escapedDrive}/items/sp-docx"] = new(HttpStatusCode.OK, """
            {
              "id": "sp-docx",
              "name": "Proposal.docx",
              "eTag": "etag-docx",
              "webUrl": "https://contoso.sharepoint.com/docs/Proposal.docx",
              "size": 64,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "application/vnd.openxmlformats-officedocument.wordprocessingml.document" }
            }
            """),
        [$"/v1.0/drives/{escapedDrive}/items/sp-exe"] = new(HttpStatusCode.OK, """
            {
              "id": "sp-exe",
              "name": "Binary.exe",
              "eTag": "etag-3",
              "webUrl": "https://contoso.sharepoint.com/docs/Binary.exe",
              "size": 64,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "application/octet-stream" }
            }
            """),
        [$"/v1.0/drives/{escapedDrive}/items/sp-412"] = new(HttpStatusCode.OK, """
            {
              "id": "sp-412",
              "name": "Changed.txt",
              "eTag": "etag-old",
              "webUrl": "https://contoso.sharepoint.com/docs/Changed.txt",
              "size": 64,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "text/plain" }
            }
            """),
        [$"/v1.0/drives/{escapedDrive}/items/sp-412/content"] = new(HttpStatusCode.PreconditionFailed, ""),
        [$"/v1.0/drives/{escapedDrive}/items/sp-etag-drift"] = new(HttpStatusCode.OK, """
            {
              "id": "sp-etag-drift",
              "name": "Drift.txt",
              "eTag": "etag-old",
              "webUrl": "https://contoso.sharepoint.com/docs/Drift.txt",
              "size": 64,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "text/plain" }
            }
            """),
        [$"/v1.0/drives/{escapedDrive}/items/sp-etag-drift/content"] = new(
            HttpStatusCode.OK,
            "Drifted unauthorized content.",
            "text/plain",
            new Dictionary<string, string> { ["ETag"] = "\"etag-new\"" })
    },
    onRequest: req =>
    {
        if (req.Headers.TryGetValues("If-Match", out var vals))
        {
            graphIfMatchObserved.Add(string.Join(",", vals));
        }
    });

// Multi-page Google Drive fixture (page 1 -> page 2 -> stop) + point metadata + immutable revision download.
const string driveCatalogBase = "/drive/v3/files?fields=nextPageToken,files(id,name,version,webViewLink,mimeType,size,modifiedTime)&pageSize=50";
var driveHandler = new StubHttpHandler(new Dictionary<string, StubResponse>
{
    [driveCatalogBase] = new(HttpStatusCode.OK, """
        {
          "nextPageToken": "page-2-tok",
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
    [$"{driveCatalogBase}&pageToken=page-2-tok"] = new(HttpStatusCode.OK, """
        {
          "files": [
            {
              "id": "gd-2",
              "name": "PageTwo.csv",
              "version": "7",
              "webViewLink": "https://drive.google.com/file/d/gd-2/view",
              "mimeType": "text/csv",
              "size": 52,
              "modifiedTime": "2026-06-01T11:15:00Z"
            }
          ]
        }
        """),
    ["/drive/v3/files/gd-1?fields=id,name,version,webViewLink,mimeType,size,modifiedTime"] = new(HttpStatusCode.OK, """
        {
          "id": "gd-1",
          "name": "Runbook.txt",
          "version": "4",
          "webViewLink": "https://drive.google.com/file/d/gd-1/view",
          "mimeType": "text/plain",
          "size": "96",
          "modifiedTime": "2026-06-01T11:00:00Z"
        }
        """),
    ["/drive/v3/files/gd-1/revisions/4?alt=media"] = new(
        HttpStatusCode.OK,
        "Google Drive incident response runbook.",
        "text/plain",
        new Dictionary<string, string> { ["X-Drive-Revision"] = "4" }),
    ["/drive/v3/files/gd-2?fields=id,name,version,webViewLink,mimeType,size,modifiedTime"] = new(HttpStatusCode.OK, """
        {
          "id": "gd-2",
          "name": "PageTwo.csv",
          "version": "7",
          "webViewLink": "https://drive.google.com/file/d/gd-2/view",
          "mimeType": "text/csv",
          "size": 52,
          "modifiedTime": "2026-06-01T11:15:00Z"
        }
        """),
    ["/drive/v3/files/gd-2/revisions/7?alt=media"] = new(
        HttpStatusCode.OK,
        "col1,col2\n1,2",
        "text/csv",
        new Dictionary<string, string> { ["X-Drive-Revision"] = "7" }),
    ["/drive/v3/files/gd-drift?fields=id,name,version,webViewLink,mimeType,size,modifiedTime"] = new(HttpStatusCode.OK, """
        {
          "id": "gd-drift",
          "name": "Drift.txt",
          "version": "9",
          "webViewLink": "https://drive.google.com/file/d/gd-drift/view",
          "mimeType": "text/plain",
          "size": 32,
          "modifiedTime": "2026-06-01T11:20:00Z"
        }
        """),
    ["/drive/v3/files/gd-drift/revisions/9?alt=media"] = new(
        HttpStatusCode.OK,
        "Wrong revision bytes",
        "text/plain",
        new Dictionary<string, string> { ["X-Drive-Revision"] = "10" })
});

// Realistic Box fixture: NO mime_type property, shared_link: null, folders skipped, extension MIME inference + Content-Type validation.
const string boxFields = "id,type,name,etag,size,modified_at,file_version";
var boxHandler = new StubHttpHandler(new Dictionary<string, StubResponse>
{
    [$"/2.0/folders/0/items?fields={boxFields}"] = new(HttpStatusCode.OK, """
        {
          "entries": [
            {
              "id": "folder-1",
              "type": "folder",
              "name": "PrivateFolder"
            },
            {
              "id": "box-1",
              "type": "file",
              "name": "Policy.json",
              "etag": "b-1",
              "size": 88,
              "modified_at": "2026-06-01T11:30:00Z",
              "shared_link": null,
              "file_version": { "id": "fv-1" }
            },
            {
              "id": "box-etag-only",
              "type": "file",
              "name": "Notes.md",
              "etag": "b-2",
              "size": 44,
              "modified_at": "2026-06-01T11:35:00Z",
              "shared_link": null
            },
            {
              "id": "box-csv",
              "type": "file",
              "name": "Metrics.csv",
              "etag": "b-csv",
              "size": 32,
              "modified_at": "2026-06-01T11:37:00Z",
              "shared_link": null
            },
            {
              "id": "box-pdf",
              "type": "file",
              "name": "Deck.pdf",
              "etag": "b-3",
              "size": 100,
              "modified_at": "2026-06-01T11:40:00Z",
              "shared_link": null
            },
            {
              "id": "box-spoof",
              "type": "file",
              "name": "Spoofed.txt",
              "etag": "b-4",
              "size": 40,
              "modified_at": "2026-06-01T11:45:00Z"
            },
            {
              "id": ""
            }
          ]
        }
        """),
    [$"/2.0/files/box-1?fields={boxFields}"] = new(HttpStatusCode.OK, """
        {
          "id": "box-1",
          "type": "file",
          "name": "Policy.json",
          "etag": "b-1",
          "size": 88,
          "modified_at": "2026-06-01T11:30:00Z",
          "shared_link": null,
          "file_version": { "id": "fv-1" }
        }
        """),
    ["/2.0/files/box-1/content?version=fv-1"] = new(
        HttpStatusCode.OK,
        "{\"retentionDays\":90}",
        "application/json",
        new Dictionary<string, string> { ["ETag"] = "\"fv-1\"" }),
    [$"/2.0/files/box-etag-only?fields={boxFields}"] = new(HttpStatusCode.OK, """
        {
          "id": "box-etag-only",
          "type": "file",
          "name": "Notes.md",
          "etag": "b-2",
          "size": 44,
          "modified_at": "2026-06-01T11:35:00Z",
          "shared_link": null
        }
        """),
    ["/2.0/files/box-etag-only/content?version=b-2"] = new(
        HttpStatusCode.OK,
        "# Box private notes",
        "text/markdown",
        new Dictionary<string, string> { ["ETag"] = "b-2" }),
    [$"/2.0/files/box-spoof?fields={boxFields}"] = new(HttpStatusCode.OK, """
        {
          "id": "box-spoof",
          "type": "file",
          "name": "Spoofed.txt",
          "etag": "b-4",
          "size": 40,
          "modified_at": "2026-06-01T11:45:00Z"
        }
        """),
    ["/2.0/files/box-spoof/content?version=b-4"] = new(
        HttpStatusCode.OK,
        "%PDF-1.7 binary",
        "application/pdf",
        new Dictionary<string, string> { ["ETag"] = "b-4" })
});

using var graphClient = new HttpClient(graphHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
using var driveClient = new HttpClient(driveHandler) { BaseAddress = new Uri("https://www.googleapis.com") };
using var boxClient = new HttpClient(boxHandler) { BaseAddress = new Uri("https://api.box.com") };

// Connector without token exchanger must fail closed on CompleteAuthorizationAsync.
var noExchangerConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, graphClient, clock, driveId);
var noExchState = NextState();
_ = noExchangerConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], noExchState, nonce, challenge));
await ExpectThrowsAsync<InvalidOperationException>(
    () => noExchangerConnector.CompleteAuthorizationAsync(
        new ConnectorAuthorizationCallback(noExchState, "code-1", verifier, graphPolicy.Issuer, redirectUri), context).AsTask(),
    "CompleteAuthorizationAsync without IOAuthTokenExchanger must fail closed.");

var graphConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, graphClient, clock, driveId, "root", tokenExchanger, sessionStore);
var graphSubFolderConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, graphClient, clock, driveId, subFolderId, tokenExchanger);
var driveConnector = new GoogleDriveConnector(drivePolicy, authorizer, driveClient, clock, tokenExchanger);
var boxConnector = new BoxConnector(boxPolicy, authorizer, boxClient, clock, tokenExchanger);

// Direct ValidateCallbackRequest & ValidateTokenExchangeResult negative checks (issuer, redirect, state, code, verifier, scopes, expiry, user, nonce).
var rawSession = OAuthPkceGuard.ValidateAuthorizationStart(
    graphPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], NextState(), nonce, challenge), clock);
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateCallbackRequest(
    graphPolicy, rawSession, new ConnectorAuthorizationCallback(rawSession.State, "code-1", verifier, "https://wrong.issuer.example", redirectUri), context, clock),
    "Issuer mix-up must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateCallbackRequest(
    graphPolicy, rawSession, new ConnectorAuthorizationCallback(rawSession.State, "code-1", verifier, graphPolicy.Issuer, "https://other.example/cb"), context, clock),
    "Redirect mismatch must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateCallbackRequest(
    graphPolicy, rawSession, new ConnectorAuthorizationCallback("wrong-state-token-01234567890123456789", "code-1", verifier, graphPolicy.Issuer, redirectUri), context, clock),
    "State mismatch must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateCallbackRequest(
    graphPolicy, rawSession, new ConnectorAuthorizationCallback(rawSession.State, " ", verifier, graphPolicy.Issuer, redirectUri), context, clock),
    "Empty code must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateCallbackRequest(
    graphPolicy, rawSession, new ConnectorAuthorizationCallback(rawSession.State, "code-1", "short", graphPolicy.Issuer, redirectUri), context, clock),
    "Invalid verifier format must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateCallbackRequest(
    graphPolicy, rawSession, new ConnectorAuthorizationCallback(rawSession.State, "code-1", new string('z', 50), graphPolicy.Issuer, redirectUri), context, clock),
    "Wrong PKCE verifier must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateCallbackRequest(
    graphPolicy, rawSession with { UserId = otherUserId }, new ConnectorAuthorizationCallback(rawSession.State, "code-1", verifier, graphPolicy.Issuer, redirectUri), context, clock),
    "Session user mismatch must fail.");

ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateTokenExchangeResult(
    graphPolicy, rawSession, new OAuthTokenExchangeResult(" ", ["Sites.Selected"], now.AddHours(1), nonce), context, clock),
    "Blank AccountId from exchanger must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateTokenExchangeResult(
    graphPolicy, rawSession, new OAuthTokenExchangeResult("acct-1", ["User.Read"], now.AddHours(1), nonce), context, clock),
    "Unrequested scope escalation in token exchange must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateTokenExchangeResult(
    graphPolicy, rawSession, new OAuthTokenExchangeResult("acct-1", [], now.AddHours(1), nonce), context, clock),
    "Empty granted scopes must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateTokenExchangeResult(
    graphPolicy, rawSession, new OAuthTokenExchangeResult("acct-1", ["Sites.Selected"], now.AddSeconds(-1), nonce), context, clock),
    "Expired access token must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateTokenExchangeResult(
    graphPolicy, rawSession, new OAuthTokenExchangeResult("acct-1", ["Sites.Selected"], now.AddHours(1), "wrong-nonce-value"), context, clock),
    "Nonce mismatch must fail.");

// Policy requiring nonce rejects null nonce from token exchange.
var nonceRequiredPolicy = new OAuthProviderPolicy(
    "oidc-strict", "https://issuer.example", "https://issuer.example/authorize", [redirectUri], ["Sites.Selected"], requireNonce: true);
var oidcSession = OAuthPkceGuard.ValidateAuthorizationStart(
    nonceRequiredPolicy, context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], NextState(), nonce, challenge), clock);
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateTokenExchangeResult(
    nonceRequiredPolicy, oidcSession, new OAuthTokenExchangeResult("acct-1", ["Sites.Selected"], now.AddHours(1), Nonce: null), context, clock),
    "Missing nonce when policy requires nonce must fail.");

// Duplicate state registration in session store fails closed.
var dupState = NextState();
_ = graphConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], dupState, nonce, challenge));
ExpectThrows<InvalidOperationException>(() => graphConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], dupState, nonce, challenge)),
    "Duplicate PKCE state must fail closed.");

// Token exchanger returning null or throwing fails closed, and session is already consumed (no replay).
var failingExchanger = new FakeOAuthTokenExchanger((_, _) => ValueTask.FromResult<OAuthTokenExchangeResult>(null!));
var failingConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, graphClient, clock, driveId, "root", failingExchanger);
var failState = NextState();
_ = failingConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], failState, nonce, challenge));
await ExpectThrowsAsync<InvalidOperationException>(
    () => failingConnector.CompleteAuthorizationAsync(
        new ConnectorAuthorizationCallback(failState, "code-fail", verifier, graphPolicy.Issuer, redirectUri), context).AsTask(),
    "Null result from token exchanger must fail closed.");
await ExpectThrowsAsync<InvalidOperationException>(
    () => failingConnector.CompleteAuthorizationAsync(
        new ConnectorAuthorizationCallback(failState, "code-fail", verifier, graphPolicy.Issuer, redirectUri), context).AsTask(),
    "Replaying failed/consumed PKCE session must fail closed.");

// Valid completions for all 3 providers + single-use replay rejection.
var graphState = NextState();
var graphSession = graphConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected", "User.Read"], graphState, nonce, challenge));
var graphConn = await graphConnector.CompleteAuthorizationAsync(
    new ConnectorAuthorizationCallback(graphState, "code-1", verifier, graphPolicy.Issuer, redirectUri),
    context);
await ExpectThrowsAsync<InvalidOperationException>(
    () => graphConnector.CompleteAuthorizationAsync(
        new ConnectorAuthorizationCallback(graphState, "code-1", verifier, graphPolicy.Issuer, redirectUri), context).AsTask(),
    "Replaying an already-consumed PKCE session must fail closed.");

var driveState = NextState();
_ = driveConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, [GoogleDriveConnector.DriveFileScope], driveState, nonce, challenge));
var driveConn = await driveConnector.CompleteAuthorizationAsync(
    new ConnectorAuthorizationCallback(driveState, "code-2", verifier, drivePolicy.Issuer, redirectUri),
    context);

var boxExchanger = new FakeOAuthTokenExchanger((req, _) => ValueTask.FromResult(
    new OAuthTokenExchangeResult("box-acct", req.RequestedScopes.ToArray(), clock.Now.AddHours(1), Nonce: null)));
var boxNoNonceConnector = new BoxConnector(boxPolicy, authorizer, boxClient, clock, boxExchanger);
var boxState = NextState();
_ = boxNoNonceConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["root_readonly"], boxState, nonce, challenge));
var boxConn = await boxNoNonceConnector.CompleteAuthorizationAsync(
    new ConnectorAuthorizationCallback(boxState, "code-3", verifier, boxPolicy.Issuer, redirectUri),
    context);

// 3. Seed live ACLs and verify Graph (root + subfolder + PDF/DOCX/EXE rejection + 412/ETag drift), Drive (multi-page + revision drift), Box (no mime_type, shared_link null, Content-Type spoof rejection).
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-1", "etag-1", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-sub-1", "etag-sub-1", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-revoked", "etag-2", [userId], [], true, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-pdf", "etag-pdf", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-docx", "etag-docx", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-exe", "etag-3", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-412", "etag-old", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-etag-drift", "etag-old", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, GoogleDriveConnector.DefaultProviderId, "gd-1", "4", [], [CustomerPolicies.Viewer], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, GoogleDriveConnector.DefaultProviderId, "gd-2", "7", [], [CustomerPolicies.Viewer], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, GoogleDriveConnector.DefaultProviderId, "gd-drift", "9", [], [CustomerPolicies.Viewer], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, BoxConnector.DefaultProviderId, "box-1", "fv-1", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, BoxConnector.DefaultProviderId, "box-etag-only", "b-2", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, BoxConnector.DefaultProviderId, "box-csv", "b-csv", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, BoxConnector.DefaultProviderId, "box-pdf", "b-3", [userId], [], false, now, now.AddHours(1)));
acls.Upsert(new ResourceAclEntry(tenantId, BoxConnector.DefaultProviderId, "box-spoof", "b-4", [userId], [], false, now, now.AddHours(1)));

var graphSources = await graphConnector.ListAuthorizedSourcesAsync(context, graphConn);
Check(graphSources.Count == 1 && graphSources[0].SourceId == "sp-1",
    "Graph list must return only authorized UTF-8 text MIME source (excluding PDF, DOCX, EXE, revoked).");
var graphSubSources = await graphSubFolderConnector.ListAuthorizedSourcesAsync(context, graphConn);
Check(graphSubSources.Count == 1 && graphSubSources[0].SourceId == "sp-sub-1",
    "Graph non-root folder route must list subfolder children.");
var graphDoc = await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-1", "etag-1");
Check(graphDoc is not null
    && graphDoc.Content.Contains("Aspire architecture", StringComparison.Ordinal)
    && graphDoc.AclFingerprint.Length == 64
    && graphIfMatchObserved.Contains("etag-1"),
    "Graph authorized content read must use point metadata, send If-Match, verify ETag, and return SHA-256 ACL fingerprint.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-revoked") is null,
    "Revoked Graph document must return null.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-pdf") is null,
    "PDF Graph document must be rejected.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-docx") is null,
    "DOCX Graph document must be rejected.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-exe") is null,
    "Disallowed MIME Graph document must return null.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-412", "etag-old") is null,
    "Graph 412 PreconditionFailed on version change must fail closed.");
Check(await graphConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-etag-drift", "etag-old") is null,
    "Graph ETag mismatch on download must fail closed.");

// Google Drive multi-page listing + point metadata + immutable revision download + drift rejection.
var driveSources = await driveConnector.ListAuthorizedSourcesAsync(context, driveConn);
Check(driveSources.Count == 2
    && driveSources.Any(s => s.SourceId == "gd-1")
    && driveSources.Any(s => s.SourceId == "gd-2"),
    "Google Drive list must follow nextPageToken across multiple pages.");
var driveDoc = await driveConnector.ReadAuthorizedContentAsync(context, driveConn, "gd-1", "4");
Check(driveDoc is not null && driveDoc.Content.Contains("incident response", StringComparison.Ordinal),
    "Google Drive authorized revision read must succeed.");
var drivePage2Doc = await driveConnector.ReadAuthorizedContentAsync(context, driveConn, "gd-2", "7");
Check(drivePage2Doc is not null && drivePage2Doc.Content.Contains("col1,col2", StringComparison.Ordinal),
    "Google Drive page-2 item must be readable via point metadata + revision route.");
Check(await driveConnector.ReadAuthorizedContentAsync(context, driveConn, "gd-drift", "9") is null,
    "Google Drive X-Drive-Revision header mismatch must fail closed.");

// Google Drive pagination loop detection stops cleanly.
var loopDriveHandler = new StubHttpHandler(new Dictionary<string, StubResponse>
{
    [driveCatalogBase] = new(HttpStatusCode.OK, """{"nextPageToken":"loop-tok","files":[]}"""),
    [$"{driveCatalogBase}&pageToken=loop-tok"] = new(HttpStatusCode.OK, """{"nextPageToken":"loop-tok","files":[]}""")
});
using var loopDriveClient = new HttpClient(loopDriveHandler) { BaseAddress = new Uri("https://www.googleapis.com") };
Check((await new GoogleDriveConnector(drivePolicy, authorizer, loopDriveClient, clock).ListAuthorizedSourcesAsync(context, driveConn)).Count == 0,
    "Google Drive repeated nextPageToken loop must terminate safely.");

// Box realistic contract: no mime_type, shared_link: null, CanonicalUri derived from id, Content-Type enforcement.
var boxSources = await boxConnector.ListAuthorizedSourcesAsync(context, boxConn);
Check(boxSources.Count == 4
    && boxSources.Any(s => s.SourceId == "box-1" && s.CanonicalUri == "https://app.box.com/file/box-1" && s.Version == "fv-1")
    && boxSources.Any(s => s.SourceId == "box-etag-only" && s.Version == "b-2" && s.MimeType == "text/markdown")
    && boxSources.Any(s => s.SourceId == "box-csv" && s.MimeType == "text/csv")
    && !boxSources.Any(s => s.SourceId == "box-pdf"),
    "Box list must accept private files with shared_link: null and no mime_type while excluding folders and unsupported extensions.");
var boxDoc = await boxConnector.ReadAuthorizedContentAsync(context, boxConn, "box-1", "fv-1");
Check(boxDoc is not null && boxDoc.Content.Contains("retentionDays", StringComparison.Ordinal),
    "Box authorized content read with file_version must succeed.");
var boxEtagDoc = await boxConnector.ReadAuthorizedContentAsync(context, boxConn, "box-etag-only", "b-2");
Check(boxEtagDoc is not null && boxEtagDoc.Content.Contains("Box private notes", StringComparison.Ordinal),
    "Box authorized content read with etag fallback must succeed.");
Check(await boxConnector.ReadAuthorizedContentAsync(context, boxConn, "box-spoof", "b-4") is null,
    "Box download returning disallowed Content-Type (application/pdf) must fail closed.");

// 4. In-flight revocations during catalog and download must fail closed.
// 4a. Post-catalog connection revocation.
MicrosoftGraphConnector? inflightCatalogConnector = null;
var inflightCatalogHandler = new StubHttpHandler(
    new Dictionary<string, StubResponse>
    {
        [$"/v1.0/drives/{escapedDrive}/root/children"] = new(HttpStatusCode.OK, """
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
                }
              ]
            }
            """)
    },
    onRequest: _ => inflightCatalogConnector!.RevokeConnectionAsync(context, graphConn).GetAwaiter().GetResult());
using var inflightCatalogClient = new HttpClient(inflightCatalogHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
inflightCatalogConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, inflightCatalogClient, clock, driveId);
Check((await inflightCatalogConnector.ListAuthorizedSourcesAsync(context, graphConn)).Count == 0,
    "In-flight connection revocation during FetchCatalogAsync must fail closed with empty list.");

// 4b. Post-download ACL revocation.
var inflightAclHandler = new StubHttpHandler(
    new Dictionary<string, StubResponse>
    {
        [$"/v1.0/drives/{escapedDrive}/items/sp-1"] = new(HttpStatusCode.OK, """
            {
              "id": "sp-1",
              "name": "Architecture.md",
              "eTag": "etag-1",
              "webUrl": "https://contoso.sharepoint.com/docs/Architecture.md",
              "size": 128,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "text/markdown" }
            }
            """),
        [$"/v1.0/drives/{escapedDrive}/items/sp-1/content"] = new(HttpStatusCode.OK, "Sensitive content", "text/markdown")
    },
    onRequest: req =>
    {
        if (req.RequestUri!.PathAndQuery.EndsWith("/content", StringComparison.Ordinal))
        {
            acls.Revoke(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-1");
        }
    });
using var inflightAclClient = new HttpClient(inflightAclHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
var inflightAclConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, inflightAclClient, clock, driveId);
Check(await inflightAclConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-1", "etag-1") is null,
    "In-flight ACL revocation during FetchContentAsync must fail closed.");
acls.Upsert(new ResourceAclEntry(tenantId, MicrosoftGraphConnector.DefaultProviderId, "sp-1", "etag-1", [userId], [], false, now, now.AddHours(1)));

// 4c. Post-download connection revocation.
MicrosoftGraphConnector? inflightConnConnector = null;
var inflightConnHandler = new StubHttpHandler(
    new Dictionary<string, StubResponse>
    {
        [$"/v1.0/drives/{escapedDrive}/items/sp-1"] = new(HttpStatusCode.OK, """
            {
              "id": "sp-1",
              "name": "Architecture.md",
              "eTag": "etag-1",
              "webUrl": "https://contoso.sharepoint.com/docs/Architecture.md",
              "size": 128,
              "lastModifiedDateTime": "2026-06-01T10:00:00Z",
              "file": { "mimeType": "text/markdown" }
            }
            """),
        [$"/v1.0/drives/{escapedDrive}/items/sp-1/content"] = new(HttpStatusCode.OK, "Sensitive content", "text/markdown")
    },
    onRequest: req =>
    {
        if (req.RequestUri!.PathAndQuery.EndsWith("/content", StringComparison.Ordinal))
        {
            inflightConnConnector!.RevokeConnectionAsync(context, graphConn).GetAwaiter().GetResult();
        }
    });
using var inflightConnClient = new HttpClient(inflightConnHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
inflightConnConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, inflightConnClient, clock, driveId);
Check(await inflightConnConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-1", "etag-1") is null,
    "In-flight connection revocation during FetchContentAsync must fail closed.");

// 5. Cross-tenant / cross-provider connection substitution must fail closed.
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

// 6. Oversized document (>1 MiB) and HTTP error handling fail closed.
var oversizedHandler = new StubHttpHandler(new Dictionary<string, StubResponse>
{
    [$"/v1.0/drives/{escapedDrive}/items/sp-1"] = new(HttpStatusCode.OK, """
        {
          "id": "sp-1",
          "name": "Big.txt",
          "eTag": "etag-1",
          "webUrl": "https://contoso.sharepoint.com/docs/Big.txt",
          "size": 100,
          "lastModifiedDateTime": "2026-06-01T10:00:00Z",
          "file": { "mimeType": "text/plain" }
        }
        """),
    [$"/v1.0/drives/{escapedDrive}/items/sp-1/content"] = new(HttpStatusCode.OK, new string('A', ReadOnlyConnectorBase.MaxDocumentBytes + 16), "text/plain")
});
using var oversizedClient = new HttpClient(oversizedHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
var oversizedConnector = new MicrosoftGraphConnector(graphPolicy, authorizer, oversizedClient, clock, driveId);
Check(await oversizedConnector.ReadAuthorizedContentAsync(context, graphConn, "sp-1", "etag-1") is null,
    "Oversized content body must fail closed.");

var errorHandler = new StubHttpHandler(new Dictionary<string, StubResponse>
{
    [$"/v1.0/drives/{escapedDrive}/root/children"] = new(HttpStatusCode.OK, "{}"),
    [driveCatalogBase] = new(HttpStatusCode.ServiceUnavailable, ""),
    [$"/2.0/folders/0/items?fields={boxFields}"] = new(HttpStatusCode.ServiceUnavailable, "")
});
using var errGraphClient = new HttpClient(errorHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
using var errDriveClient = new HttpClient(errorHandler) { BaseAddress = new Uri("https://www.googleapis.com") };
using var errBoxClient = new HttpClient(errorHandler) { BaseAddress = new Uri("https://api.box.com") };
Check((await new MicrosoftGraphConnector(graphPolicy, authorizer, errGraphClient, clock, driveId).ListAuthorizedSourcesAsync(context, graphConn)).Count == 0,
    "Missing value JSON on Graph must fail closed with empty list.");
Check((await new GoogleDriveConnector(drivePolicy, authorizer, errDriveClient, clock).ListAuthorizedSourcesAsync(context, driveConn)).Count == 0,
    "HTTP 503 catalog on Drive must fail closed with empty list.");
Check((await new BoxConnector(boxPolicy, authorizer, errBoxClient, clock).ListAuthorizedSourcesAsync(context, boxConn)).Count == 0,
    "HTTP 503 catalog on Box must fail closed with empty list.");
Check(await new MicrosoftGraphConnector(graphPolicy, authorizer, errGraphClient, clock, driveId).ReadAuthorizedContentAsync(context, graphConn, "sp-1", "etag-1") is null,
    "HTTP 404 point metadata on Graph must fail closed.");
Check(await new GoogleDriveConnector(drivePolicy, authorizer, errDriveClient, clock).ReadAuthorizedContentAsync(context, driveConn, "gd-1", "4") is null,
    "HTTP 404 point metadata on Drive must fail closed.");
Check(await new BoxConnector(boxPolicy, authorizer, errBoxClient, clock).ReadAuthorizedContentAsync(context, boxConn, "box-1", "fv-1") is null,
    "HTTP 404 point metadata on Box must fail closed.");

var emptyHandler = new StubHttpHandler(new Dictionary<string, StubResponse>
{
    [$"/v1.0/drives/{escapedDrive}/root/children"] = new(HttpStatusCode.ServiceUnavailable, ""),
    [driveCatalogBase] = new(HttpStatusCode.OK, "{}"),
    [$"/2.0/folders/0/items?fields={boxFields}"] = new(HttpStatusCode.OK, "{}")
});
using var emptyGraphClient = new HttpClient(emptyHandler) { BaseAddress = new Uri("https://graph.microsoft.com") };
using var emptyDriveClient = new HttpClient(emptyHandler) { BaseAddress = new Uri("https://www.googleapis.com") };
using var emptyBoxClient = new HttpClient(emptyHandler) { BaseAddress = new Uri("https://api.box.com") };
Check((await new MicrosoftGraphConnector(graphPolicy, authorizer, emptyGraphClient, clock, driveId).ListAuthorizedSourcesAsync(context, graphConn)).Count == 0,
    "HTTP 503 on Graph must fail closed.");
Check((await new GoogleDriveConnector(drivePolicy, authorizer, emptyDriveClient, clock).ListAuthorizedSourcesAsync(context, driveConn)).Count == 0,
    "Missing files JSON on Drive must fail closed.");
Check((await new BoxConnector(boxPolicy, authorizer, emptyBoxClient, clock).ListAuthorizedSourcesAsync(context, boxConn)).Count == 0,
    "Missing entries JSON on Box must fail closed.");

// 7. Check connection state branches (Revoked flag, expired connection, mismatched provider, empty scopes, version mismatch).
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

// 8. Expired PKCE session and expired customer context checks.
var expiringState = NextState();
var expiringSession = graphConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], expiringState, nonce, challenge));
clock.Now = expiringSession.ExpiresAt.AddSeconds(1);
await ExpectThrowsAsync<InvalidOperationException>(() => graphConnector.CompleteAuthorizationAsync(
    new ConnectorAuthorizationCallback(expiringState, "code-1", verifier, graphPolicy.Issuer, redirectUri), context).AsTask(),
    "Expired PKCE session must fail.");
clock.Now = context.ValidUntil.AddSeconds(1);
ExpectThrows<InvalidOperationException>(() => graphConnector.BeginAuthorization(
    context, new ConnectorAuthorizationIntent(redirectUri, ["Sites.Selected"], NextState(), nonce, challenge)),
    "Expired context BeginAuthorization must fail.");
await ExpectThrowsAsync<InvalidOperationException>(() => graphConnector.CompleteAuthorizationAsync(
    new ConnectorAuthorizationCallback(graphState, "code-1", verifier, graphPolicy.Issuer, redirectUri), context).AsTask(),
    "Expired context CompleteAuthorizationAsync must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateCallbackRequest(
    graphPolicy, rawSession, new ConnectorAuthorizationCallback(rawSession.State, "code-1", verifier, graphPolicy.Issuer, redirectUri), context, clock),
    "Expired context ValidateCallbackRequest must fail.");
ExpectThrows<InvalidOperationException>(() => OAuthPkceGuard.ValidateTokenExchangeResult(
    graphPolicy, rawSession, new OAuthTokenExchangeResult("acct-1", ["Sites.Selected"], clock.Now.AddHours(1), nonce), context, clock),
    "Expired context ValidateTokenExchangeResult must fail.");

Console.WriteLine("Connector RFC 9700 PKCE, Graph/Drive/Box read-only adapters, and ACL revalidation tests passed.");

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class FakeOAuthTokenExchanger(
    Func<OAuthTokenExchangeRequest, CancellationToken, ValueTask<OAuthTokenExchangeResult>> handler)
    : IOAuthTokenExchanger
{
    public ValueTask<OAuthTokenExchangeResult> ExchangeAuthorizationCodeAsync(
        OAuthTokenExchangeRequest request,
        CancellationToken cancellationToken = default) =>
        handler(request, cancellationToken);
}

internal sealed record StubResponse(
    HttpStatusCode Status,
    string Body,
    string MediaType = "application/json",
    IReadOnlyDictionary<string, string>? Headers = null);

internal sealed class StubHttpHandler(
    IReadOnlyDictionary<string, StubResponse> routes,
    Action<HttpRequestMessage>? onRequest = null)
    : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        if (request.Method != HttpMethod.Get)
        {
            throw new InvalidOperationException($"Read-only connector attempted non-GET HTTP method: {request.Method}");
        }

        onRequest?.Invoke(request);

        var key = request.RequestUri!.PathAndQuery;
        if (routes.TryGetValue(key, out var route))
        {
            return CreateResponse(route.Status, route.Body, route.MediaType, route.Headers);
        }

        return CreateResponse(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage CreateResponse(
        HttpStatusCode status,
        string? body = null,
        string mediaType = "application/json",
        IReadOnlyDictionary<string, string>? headers = null)
    {
        HttpContent? content = body is null ? null : new StringContent(body, Encoding.UTF8, mediaType);
        var response = new HttpResponseMessage(status);
        try
        {
            response.Content = content;
            content = null;
            if (headers is not null)
            {
                foreach (var (name, value) in headers)
                {
                    response.Headers.TryAddWithoutValidation(name, value);
                }
            }

            return response;
        }
        catch
        {
            content?.Dispose();
            response.Dispose();
            throw;
        }
    }
}
