using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using JamulaAccelerator.Authorization;

namespace JamulaAccelerator.Connectors;

public sealed class OAuthProviderPolicy
{
    public OAuthProviderPolicy(
        string providerId,
        string issuer,
        string authorizationEndpoint,
        IEnumerable<string> allowedRedirectUris,
        IEnumerable<string> allowedReadOnlyScopes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorizationEndpoint);
        ArgumentNullException.ThrowIfNull(allowedRedirectUris);
        ArgumentNullException.ThrowIfNull(allowedReadOnlyScopes);

        if (!IsStrictHttpsUri(issuer))
        {
            throw new ArgumentException("Issuer must be an absolute HTTPS URI without query or fragment.", nameof(issuer));
        }
        if (!IsStrictHttpsUri(authorizationEndpoint))
        {
            throw new ArgumentException("Authorization endpoint must be an absolute HTTPS URI without query or fragment.", nameof(authorizationEndpoint));
        }

        var redirects = allowedRedirectUris.ToFrozenSet(StringComparer.Ordinal);
        if (redirects.Count == 0 || redirects.Any(uri => !IsStrictHttpsUri(uri)))
        {
            throw new ArgumentException("At least one exact HTTPS redirect URI without query or fragment is required.", nameof(allowedRedirectUris));
        }

        var scopes = allowedReadOnlyScopes.ToFrozenSet(StringComparer.Ordinal);
        if (scopes.Count == 0 || scopes.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one non-empty read-only scope is required.", nameof(allowedReadOnlyScopes));
        }

        ProviderId = providerId;
        Issuer = issuer;
        AuthorizationEndpoint = authorizationEndpoint;
        AllowedRedirectUris = redirects;
        AllowedReadOnlyScopes = scopes;
    }

    public string ProviderId { get; }
    public string Issuer { get; }
    public string AuthorizationEndpoint { get; }
    public IReadOnlySet<string> AllowedRedirectUris { get; }
    public IReadOnlySet<string> AllowedReadOnlyScopes { get; }

    internal static bool IsStrictHttpsUri(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
        && !value.Contains('*', StringComparison.Ordinal);
}

public sealed record ConnectorAuthorizationIntent(
    string RedirectUri,
    IReadOnlyList<string> RequestedScopes,
    string State,
    string Nonce,
    string CodeChallenge,
    string CodeChallengeMethod = "S256");

public sealed record PkceAuthorizationSession(
    Guid TenantId,
    Guid UserId,
    string ProviderId,
    string RedirectUri,
    IReadOnlySet<string> RequestedScopes,
    string State,
    string Nonce,
    string CodeChallenge,
    DateTimeOffset ExpiresAt);

public sealed record ConnectorAuthorizationCallback(
    string State,
    string Code,
    string CodeVerifier,
    string Issuer,
    string RedirectUri,
    string AccountId,
    IReadOnlyList<string> GrantedScopes,
    DateTimeOffset AccessTokenExpiresAt);

public static class OAuthPkceGuard
{
    public const string RequiredChallengeMethod = "S256";
    public const int MinVerifierLength = 43;
    public const int MaxVerifierLength = 128;
    public const int MinEntropyTokenLength = 32;
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(10);

    public static string ComputeCodeChallengeS256(string codeVerifier)
    {
        if (!IsValidCodeVerifier(codeVerifier))
        {
            throw new ArgumentException(
                $"PKCE code_verifier must be {MinVerifierLength}..{MaxVerifierLength} RFC 7636 unreserved characters.",
                nameof(codeVerifier));
        }

        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        return Base64UrlEncode(hash);
    }

    public static bool IsValidCodeVerifier(string? verifier)
    {
        if (string.IsNullOrEmpty(verifier)
            || verifier.Length < MinVerifierLength
            || verifier.Length > MaxVerifierLength)
        {
            return false;
        }

        foreach (var ch in verifier)
        {
            var unreserved = (ch is >= 'A' and <= 'Z')
                || (ch is >= 'a' and <= 'z')
                || (ch is >= '0' and <= '9')
                || ch is '-' or '.' or '_' or '~';
            if (!unreserved)
            {
                return false;
            }
        }

        return true;
    }

    public static PkceAuthorizationSession ValidateAuthorizationStart(
        OAuthProviderPolicy policy,
        CustomerContext context,
        ConnectorAuthorizationIntent intent,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(clock);

        var now = clock.GetUtcNow();
        if (now < context.ValidFrom || now >= context.ValidUntil)
        {
            throw new InvalidOperationException("Customer context is expired.");
        }

        if (!string.Equals(intent.CodeChallengeMethod, RequiredChallengeMethod, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("RFC 9700 requires PKCE code_challenge_method 'S256'.");
        }

        if (!IsValidBase64UrlChallenge(intent.CodeChallenge))
        {
            throw new InvalidOperationException("PKCE code_challenge must be a 43-character base64url SHA-256 digest.");
        }

        if (!policy.AllowedRedirectUris.Contains(intent.RedirectUri))
        {
            throw new InvalidOperationException("Redirect URI is not in the provider's exact allowlist.");
        }

        if (!IsStrongOpaqueToken(intent.State) || !IsStrongOpaqueToken(intent.Nonce))
        {
            throw new InvalidOperationException("State and nonce must be high-entropy opaque tokens (>=32 non-whitespace chars).");
        }

        if (intent.RequestedScopes is null || intent.RequestedScopes.Count == 0)
        {
            throw new InvalidOperationException("At least one read-only scope must be requested.");
        }

        foreach (var scope in intent.RequestedScopes)
        {
            if (string.IsNullOrWhiteSpace(scope) || !policy.AllowedReadOnlyScopes.Contains(scope))
            {
                throw new InvalidOperationException($"Requested scope '{scope}' is not permitted by read-only policy.");
            }
        }

        return new PkceAuthorizationSession(
            context.TenantId,
            context.UserId,
            policy.ProviderId,
            intent.RedirectUri,
            intent.RequestedScopes.ToFrozenSet(StringComparer.Ordinal),
            intent.State,
            intent.Nonce,
            intent.CodeChallenge,
            now.Add(SessionLifetime));
    }

    public static ConnectorConnection ValidateCallback(
        OAuthProviderPolicy policy,
        PkceAuthorizationSession session,
        ConnectorAuthorizationCallback callback,
        CustomerContext expectedContext,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(expectedContext);
        ArgumentNullException.ThrowIfNull(clock);

        var now = clock.GetUtcNow();
        if (now < expectedContext.ValidFrom || now >= expectedContext.ValidUntil)
        {
            throw new InvalidOperationException("Customer context is expired.");
        }

        if (now >= session.ExpiresAt)
        {
            throw new InvalidOperationException("PKCE authorization session has expired.");
        }

        if (session.TenantId != expectedContext.TenantId
            || session.UserId != expectedContext.UserId
            || !string.Equals(session.ProviderId, policy.ProviderId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Authorization session does not match expected tenant, user, or provider.");
        }

        if (!string.Equals(callback.Issuer, policy.Issuer, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Callback issuer mismatch (RFC 9700 mix-up defense).");
        }

        if (!string.Equals(callback.RedirectUri, session.RedirectUri, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Callback redirect URI does not match the initiated session.");
        }

        if (!ConstantTimeEquals(callback.State, session.State))
        {
            throw new InvalidOperationException("OAuth state mismatch (login-CSRF defense).");
        }

        if (string.IsNullOrWhiteSpace(callback.Code) || string.IsNullOrWhiteSpace(callback.AccountId))
        {
            throw new InvalidOperationException("Authorization code and provider account ID are required.");
        }

        if (!IsValidCodeVerifier(callback.CodeVerifier))
        {
            throw new InvalidOperationException("Invalid PKCE code_verifier format.");
        }

        var computedChallenge = ComputeCodeChallengeS256(callback.CodeVerifier);
        if (!ConstantTimeEquals(computedChallenge, session.CodeChallenge))
        {
            throw new InvalidOperationException("PKCE code_verifier does not match initiated code_challenge.");
        }

        if (callback.GrantedScopes is null || callback.GrantedScopes.Count == 0)
        {
            throw new InvalidOperationException("Provider returned no granted scopes.");
        }

        foreach (var scope in callback.GrantedScopes)
        {
            if (string.IsNullOrWhiteSpace(scope)
                || !policy.AllowedReadOnlyScopes.Contains(scope)
                || !session.RequestedScopes.Contains(scope))
            {
                throw new InvalidOperationException($"Granted scope '{scope}' exceeds the requested read-only policy.");
            }
        }

        if (callback.AccessTokenExpiresAt <= now)
        {
            throw new InvalidOperationException("Provider access token is already expired.");
        }

        return new ConnectorConnection(
            expectedContext.TenantId,
            Guid.NewGuid().ToString("N"),
            policy.ProviderId,
            callback.AccountId,
            callback.GrantedScopes.ToFrozenSet(StringComparer.Ordinal),
            callback.AccessTokenExpiresAt,
            Revoked: false);
    }

    private static bool IsStrongOpaqueToken(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length >= MinEntropyTokenLength
        && !value.Any(char.IsWhiteSpace);

    private static bool IsValidBase64UrlChallenge(string? challenge)
    {
        if (string.IsNullOrEmpty(challenge) || challenge.Length != 43)
        {
            return false;
        }

        foreach (var ch in challenge)
        {
            var allowed = (ch is >= 'A' and <= 'Z')
                || (ch is >= 'a' and <= 'z')
                || (ch is >= '0' and <= '9')
                || ch is '-' or '_';
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool ConstantTimeEquals(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return false;
        }

        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length
            && CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}
