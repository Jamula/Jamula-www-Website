using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using JamulaAccelerator.Authorization;

namespace JamulaAccelerator.Connectors;

public sealed record ConnectorConnection(
    Guid TenantId,
    string ConnectionId,
    string ProviderId,
    string AccountId,
    IReadOnlySet<string> GrantedScopes,
    DateTimeOffset ExpiresAt,
    bool Revoked);

public sealed record ConnectorSourceMetadata(
    string ProviderId,
    string SourceId,
    string Title,
    string Version,
    string CanonicalUri,
    string MimeType,
    long SizeBytes,
    DateTimeOffset LastModifiedAt);

public sealed record ConnectorDocument(
    ConnectorSourceMetadata Metadata,
    string Content,
    string AclFingerprint);

/// <summary>
/// Provider-neutral strictly read-only connector contract.
/// Deliberately exposes no write, upload, share, or delete operations.
/// </summary>
public interface IConnectorPort
{
    string ProviderId { get; }
    OAuthProviderPolicy Policy { get; }

    PkceAuthorizationSession BeginAuthorization(
        CustomerContext context,
        ConnectorAuthorizationIntent intent);

    ConnectorConnection CompleteAuthorization(
        PkceAuthorizationSession session,
        ConnectorAuthorizationCallback callback,
        CustomerContext expectedContext);

    ValueTask<ResourceAccessResult> ValidateEffectiveAclAsync(
        CustomerContext context,
        ConnectorConnection connection,
        string sourceId,
        string? expectedVersion = null,
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ConnectorSourceMetadata>> ListAuthorizedSourcesAsync(
        CustomerContext context,
        ConnectorConnection connection,
        CancellationToken cancellationToken = default);

    ValueTask<ConnectorDocument?> ReadAuthorizedContentAsync(
        CustomerContext context,
        ConnectorConnection connection,
        string sourceId,
        string? expectedVersion = null,
        CancellationToken cancellationToken = default);

    ValueTask RevokeConnectionAsync(
        CustomerContext context,
        ConnectorConnection connection,
        CancellationToken cancellationToken = default);
}

public abstract class ReadOnlyConnectorBase : IConnectorPort
{
    public const int MaxDocumentBytes = 1024 * 1024;

    private static readonly HashSet<string> AllowedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "text/plain",
        "text/markdown",
        "text/csv",
        "application/json",
        "application/pdf",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
    };

    private readonly LiveResourceAuthorizer _authorizer;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, byte> _revokedConnections = new(StringComparer.Ordinal);

    protected ReadOnlyConnectorBase(
        OAuthProviderPolicy policy,
        LiveResourceAuthorizer authorizer,
        HttpClient httpClient,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(authorizer);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(clock);

        Policy = policy;
        _authorizer = authorizer;
        HttpClient = httpClient;
        _clock = clock;
    }

    public string ProviderId => Policy.ProviderId;
    public OAuthProviderPolicy Policy { get; }
    protected HttpClient HttpClient { get; }

    public PkceAuthorizationSession BeginAuthorization(
        CustomerContext context,
        ConnectorAuthorizationIntent intent) =>
        OAuthPkceGuard.ValidateAuthorizationStart(Policy, context, intent, _clock);

    public ConnectorConnection CompleteAuthorization(
        PkceAuthorizationSession session,
        ConnectorAuthorizationCallback callback,
        CustomerContext expectedContext) =>
        OAuthPkceGuard.ValidateCallback(Policy, session, callback, expectedContext, _clock);

    public async ValueTask<ResourceAccessResult> ValidateEffectiveAclAsync(
        CustomerContext context,
        ConnectorConnection connection,
        string sourceId,
        string? expectedVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        if (!IsConnectionValid(context, connection))
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.AclRevoked);
        }

        return await _authorizer
            .AuthorizeResourceAsync(context, ProviderId, sourceId, expectedVersion, cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<ConnectorSourceMetadata>> ListAuthorizedSourcesAsync(
        CustomerContext context,
        ConnectorConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(connection);
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsConnectionValid(context, connection))
        {
            return [];
        }

        var rawItems = await FetchCatalogAsync(connection, cancellationToken).ConfigureAwait(false);
        var authorized = new List<ConnectorSourceMetadata>();
        foreach (var item in rawItems)
        {
            if (!IsPermittedSource(item))
            {
                continue;
            }

            var decision = await _authorizer
                .AuthorizeResourceAsync(context, ProviderId, item.SourceId, item.Version, cancellationToken)
                .ConfigureAwait(false);
            if (decision.Allowed)
            {
                authorized.Add(item);
            }
        }

        return authorized;
    }

    public async ValueTask<ConnectorDocument?> ReadAuthorizedContentAsync(
        CustomerContext context,
        ConnectorConnection connection,
        string sourceId,
        string? expectedVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsConnectionValid(context, connection))
        {
            return null;
        }

        var preCheck = await _authorizer
            .AuthorizeResourceAsync(context, ProviderId, sourceId, expectedVersion, cancellationToken)
            .ConfigureAwait(false);
        if (!preCheck.Allowed || preCheck.Entry is null)
        {
            return null;
        }

        var rawItems = await FetchCatalogAsync(connection, cancellationToken).ConfigureAwait(false);
        var metadata = rawItems.FirstOrDefault(item => string.Equals(item.SourceId, sourceId, StringComparison.Ordinal));
        if (metadata is null || !IsPermittedSource(metadata))
        {
            return null;
        }

        // Revalidate ACL against the exact provider version before streaming content.
        var versionCheck = await _authorizer
            .AuthorizeResourceAsync(context, ProviderId, sourceId, metadata.Version, cancellationToken)
            .ConfigureAwait(false);
        if (!versionCheck.Allowed || versionCheck.Entry is null)
        {
            return null;
        }

        var content = await FetchContentAsync(connection, sourceId, cancellationToken).ConfigureAwait(false);
        if (content is null || Encoding.UTF8.GetByteCount(content) > MaxDocumentBytes)
        {
            return null;
        }

        return new ConnectorDocument(metadata, content, ComputeAclFingerprint(versionCheck.Entry));
    }

    public ValueTask RevokeConnectionAsync(
        CustomerContext context,
        ConnectorConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(connection);
        cancellationToken.ThrowIfCancellationRequested();

        if (connection.TenantId != context.TenantId
            || !string.Equals(connection.ProviderId, ProviderId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Cannot revoke a connection bound to another tenant or provider.");
        }

        _revokedConnections[connection.ConnectionId] = 1;
        return ValueTask.CompletedTask;
    }

    protected abstract ValueTask<IReadOnlyList<ConnectorSourceMetadata>> FetchCatalogAsync(
        ConnectorConnection connection,
        CancellationToken cancellationToken);

    protected abstract ValueTask<string?> FetchContentAsync(
        ConnectorConnection connection,
        string sourceId,
        CancellationToken cancellationToken);

    protected async ValueTask<string?> GetBoundedTextAsync(Uri requestUri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        using var response = await HttpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        if (response.Content.Headers.ContentLength is > MaxDocumentBytes)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > MaxDocumentBytes)
            {
                return null;
            }

            memory.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(memory.ToArray());
    }

    private bool IsConnectionValid(CustomerContext context, ConnectorConnection connection)
    {
        var now = _clock.GetUtcNow();
        return connection.TenantId == context.TenantId
            && string.Equals(connection.ProviderId, ProviderId, StringComparison.Ordinal)
            && !connection.Revoked
            && !_revokedConnections.ContainsKey(connection.ConnectionId)
            && now < connection.ExpiresAt
            && connection.GrantedScopes.Count > 0
            && connection.GrantedScopes.All(Policy.AllowedReadOnlyScopes.Contains);
    }

    private bool IsPermittedSource(ConnectorSourceMetadata item) =>
        string.Equals(item.ProviderId, ProviderId, StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(item.SourceId)
        && !string.IsNullOrWhiteSpace(item.Version)
        && item.SizeBytes >= 0
        && item.SizeBytes <= MaxDocumentBytes
        && AllowedMimeTypes.Contains(item.MimeType);

    internal static string ComputeAclFingerprint(ResourceAclEntry entry)
    {
        var users = string.Join(",", entry.AllowedUserIds.OrderBy(id => id));
        var roles = string.Join(",", entry.AllowedRoles.OrderBy(role => role, StringComparer.Ordinal));
        var canonical = $"{entry.TenantId:D}|{entry.ProviderId}|{entry.SourceId}|{entry.Version}|{users}|{roles}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
