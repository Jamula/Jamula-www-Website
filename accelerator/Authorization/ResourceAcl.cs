using System.Collections.Concurrent;
using System.Collections.Frozen;

namespace JamulaAccelerator.Authorization;

public enum ResourceAccessDenial
{
    None,
    ContextExpired,
    MembershipRevoked,
    AclMissing,
    AclRevoked,
    AclStale,
    VersionMismatch,
    PrincipalNotAllowed
}

public sealed class ResourceAclEntry(
    Guid tenantId,
    string providerId,
    string sourceId,
    string version,
    IEnumerable<Guid> allowedUserIds,
    IEnumerable<string> allowedRoles,
    bool revoked,
    DateTimeOffset lastValidatedAt,
    DateTimeOffset expiresAt)
{
    public Guid TenantId { get; } = tenantId != Guid.Empty
        ? tenantId
        : throw new ArgumentException("Tenant ID must not be empty.", nameof(tenantId));

    public string ProviderId { get; } = !string.IsNullOrWhiteSpace(providerId)
        ? providerId
        : throw new ArgumentException("Provider ID must not be empty.", nameof(providerId));

    public string SourceId { get; } = !string.IsNullOrWhiteSpace(sourceId)
        ? sourceId
        : throw new ArgumentException("Source ID must not be empty.", nameof(sourceId));

    public string Version { get; } = !string.IsNullOrWhiteSpace(version)
        ? version
        : throw new ArgumentException("Version must not be empty.", nameof(version));

    public IReadOnlySet<Guid> AllowedUserIds { get; } =
        (allowedUserIds ?? throw new ArgumentNullException(nameof(allowedUserIds))).ToFrozenSet();

    public IReadOnlySet<string> AllowedRoles { get; } =
        (allowedRoles ?? throw new ArgumentNullException(nameof(allowedRoles))).ToFrozenSet(StringComparer.Ordinal);

    public bool Revoked { get; } = revoked;
    public DateTimeOffset LastValidatedAt { get; } = lastValidatedAt;
    public DateTimeOffset ExpiresAt { get; } = expiresAt;
}

public sealed class ResourceAccessResult
{
    private ResourceAccessResult(bool allowed, ResourceAccessDenial denial, ResourceAclEntry? entry)
    {
        Allowed = allowed;
        Denial = denial;
        Entry = entry;
    }

    public bool Allowed { get; }
    public ResourceAccessDenial Denial { get; }
    public ResourceAclEntry? Entry { get; }

    public static ResourceAccessResult Allow(ResourceAclEntry entry) =>
        new(true, ResourceAccessDenial.None, entry ?? throw new ArgumentNullException(nameof(entry)));

    public static ResourceAccessResult Deny(ResourceAccessDenial denial) =>
        denial != ResourceAccessDenial.None
            ? new(false, denial, null)
            : throw new ArgumentException("Denial reason must not be None.", nameof(denial));
}

public interface IResourceAclStore
{
    ValueTask<ResourceAclEntry?> GetAclAsync(
        Guid tenantId,
        string providerId,
        string sourceId,
        CancellationToken cancellationToken);
}

public sealed class LiveResourceAuthorizer
{
    private readonly ICustomerMembershipStore _memberships;
    private readonly IResourceAclStore _acls;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _maxAclStaleness;

    public LiveResourceAuthorizer(
        ICustomerMembershipStore memberships,
        IResourceAclStore acls,
        TimeProvider clock,
        TimeSpan maxAclStaleness)
    {
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(acls);
        ArgumentNullException.ThrowIfNull(clock);
        if (maxAclStaleness <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAclStaleness), "Maximum ACL staleness must be positive.");
        }

        _memberships = memberships;
        _acls = acls;
        _clock = clock;
        _maxAclStaleness = maxAclStaleness;
    }

    public async ValueTask<ResourceAccessResult> AuthorizeResourceAsync(
        CustomerContext context,
        string providerId,
        string sourceId,
        string? expectedVersion = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        cancellationToken.ThrowIfCancellationRequested();

        var now = _clock.GetUtcNow();
        if (!IsWithinWindow(now, context.ValidFrom, context.ValidUntil))
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.ContextExpired);
        }

        var liveMemberships = await _memberships
            .FindActiveAsync(context.DirectoryTenantId, context.DirectoryObjectId, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (liveMemberships is null)
        {
            throw new InvalidOperationException("The membership store returned no collection.");
        }

        now = _clock.GetUtcNow();
        if (!IsWithinWindow(now, context.ValidFrom, context.ValidUntil))
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.ContextExpired);
        }

        if (liveMemberships.Count != 1)
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.MembershipRevoked);
        }

        var membership = liveMemberships[0];
        if (membership is null
            || !membership.Active
            || membership.TenantId != context.TenantId
            || membership.UserId != context.UserId
            || membership.DirectoryTenantId != context.DirectoryTenantId
            || membership.DirectoryObjectId != context.DirectoryObjectId
            || !IsWithinWindow(now, membership.ValidFrom, membership.ValidUntil))
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.MembershipRevoked);
        }

        var effectiveRoles = context.Roles.Where(membership.Roles.Contains).ToFrozenSet(StringComparer.Ordinal);
        if (effectiveRoles.Count == 0)
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.MembershipRevoked);
        }

        var acl = await _acls.GetAclAsync(context.TenantId, providerId, sourceId, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        now = _clock.GetUtcNow();
        if (!IsWithinWindow(now, context.ValidFrom, context.ValidUntil))
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.ContextExpired);
        }

        if (!IsWithinWindow(now, membership.ValidFrom, membership.ValidUntil))
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.MembershipRevoked);
        }

        if (acl is null
            || acl.TenantId != context.TenantId
            || !string.Equals(acl.ProviderId, providerId, StringComparison.Ordinal)
            || !string.Equals(acl.SourceId, sourceId, StringComparison.Ordinal))
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.AclMissing);
        }

        if (acl.Revoked)
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.AclRevoked);
        }

        if (now >= acl.ExpiresAt || acl.LastValidatedAt > now || now - acl.LastValidatedAt > _maxAclStaleness)
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.AclStale);
        }

        if (expectedVersion is not null && !string.Equals(acl.Version, expectedVersion, StringComparison.Ordinal))
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.VersionMismatch);
        }

        var userAllowed = acl.AllowedUserIds.Contains(context.UserId);
        var roleAllowed = effectiveRoles.Any(acl.AllowedRoles.Contains);
        if (!userAllowed && !roleAllowed)
        {
            return ResourceAccessResult.Deny(ResourceAccessDenial.PrincipalNotAllowed);
        }

        return ResourceAccessResult.Allow(acl);
    }

    private static bool IsWithinWindow(DateTimeOffset now, DateTimeOffset validFrom, DateTimeOffset validUntil) =>
        now >= validFrom && now < validUntil;
}

public sealed class InMemoryCustomerMembershipStore : ICustomerMembershipStore
{
    private readonly ConcurrentDictionary<(Guid DirectoryTenantId, Guid DirectoryObjectId), CustomerMembership> _entries = new();

    public void Upsert(CustomerMembership membership)
    {
        ArgumentNullException.ThrowIfNull(membership);
        _entries[(membership.DirectoryTenantId, membership.DirectoryObjectId)] = membership;
    }

    public bool Revoke(Guid directoryTenantId, Guid directoryObjectId) =>
        _entries.TryRemove((directoryTenantId, directoryObjectId), out _);

    public ValueTask<IReadOnlyList<CustomerMembership>> FindActiveAsync(
        Guid directoryTenantId,
        Guid directoryObjectId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_entries.TryGetValue((directoryTenantId, directoryObjectId), out var membership) && membership.Active)
        {
            return ValueTask.FromResult<IReadOnlyList<CustomerMembership>>([membership]);
        }

        return ValueTask.FromResult<IReadOnlyList<CustomerMembership>>([]);
    }
}

public sealed class InMemoryResourceAclStore : IResourceAclStore
{
    private readonly ConcurrentDictionary<(Guid TenantId, string ProviderId, string SourceId), ResourceAclEntry> _entries = new();

    public void Upsert(ResourceAclEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entries[(entry.TenantId, entry.ProviderId, entry.SourceId)] = entry;
    }

    public bool Revoke(Guid tenantId, string providerId, string sourceId)
    {
        var key = (tenantId, providerId, sourceId);
        if (!_entries.TryGetValue(key, out var existing))
        {
            return false;
        }

        _entries[key] = new ResourceAclEntry(
            existing.TenantId,
            existing.ProviderId,
            existing.SourceId,
            existing.Version,
            existing.AllowedUserIds,
            existing.AllowedRoles,
            revoked: true,
            existing.LastValidatedAt,
            existing.ExpiresAt);
        return true;
    }

    public ValueTask<ResourceAclEntry?> GetAclAsync(
        Guid tenantId,
        string providerId,
        string sourceId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _entries.TryGetValue((tenantId, providerId, sourceId), out var entry);
        return ValueTask.FromResult(entry);
    }
}
