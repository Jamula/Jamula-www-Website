using System.Security.Claims;
using JamulaAccelerator.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

const string scheme = "client-entra";
var tenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
var userId = Guid.Parse("22222222-2222-2222-2222-222222222222");
var directoryId = Guid.Parse("33333333-3333-3333-3333-333333333333");
var objectId = Guid.Parse("44444444-4444-4444-4444-444444444444");
var otherId = Guid.Parse("55555555-5555-5555-5555-555555555555");
var now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
var roles = new[] { CustomerPolicies.Viewer, CustomerPolicies.Member, CustomerPolicies.Admin };
var clock = new TestClock(now);
var store = new TestMembershipStore();
var resolver = new CustomerContextResolver(tenantId, directoryId, scheme, store, clock);
using var services = new ServiceCollection()
    .AddLogging()
    .AddCustomerPolicies()
    .BuildServiceProvider();
var policyProvider = services.GetRequiredService<IAuthorizationPolicyProvider>();
var authorization = services.GetRequiredService<IAuthorizationService>();

void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

ClaimsIdentity Identity(
    string? tid = null,
    string? oid = null,
    IEnumerable<string>? assignedRoles = null,
    bool authenticated = true,
    string roleClaimType = ClaimTypes.Role)
{
    var claims = new List<Claim>();
    if (tid is not null) claims.Add(new Claim("tid", tid));
    if (oid is not null) claims.Add(new Claim("oid", oid));
    claims.AddRange((assignedRoles ?? []).Select(role => new Claim(roleClaimType, role)));
    return new ClaimsIdentity(claims, authenticated ? "test" : null, ClaimTypes.Name, roleClaimType);
}

ClaimsIdentity ValidIdentity(IEnumerable<string>? assignedRoles = null) =>
    Identity(directoryId.ToString("D"), objectId.ToString("D"), assignedRoles);

AuthenticateResult Ticket(
    ClaimsPrincipal principal,
    string ticketScheme = scheme,
    DateTimeOffset? expires = null,
    DateTimeOffset? validFrom = null,
    bool includeExpiry = true) =>
    AuthenticateResult.Success(new AuthenticationTicket(principal, new AuthenticationProperties
    {
        ExpiresUtc = includeExpiry ? expires ?? now.AddMinutes(2) : null,
        IssuedUtc = validFrom
    }, ticketScheme));

CustomerMembership Membership(
    Guid? tenant = null,
    Guid? user = null,
    Guid? directory = null,
    Guid? subject = null,
    bool active = true,
    DateTimeOffset? from = null,
    DateTimeOffset? until = null,
    IEnumerable<string>? assignedRoles = null) =>
    new(tenant ?? tenantId, user ?? userId, directory ?? directoryId, subject ?? objectId,
        active, from ?? now.AddMinutes(-1), until ?? now.AddMinutes(1), assignedRoles ?? roles);

async Task<CustomerContext> Resolve(ClaimsPrincipal principal)
{
    var result = await resolver.ResolveAsync(Ticket(principal));
    Check(result.Succeeded && result.Denial == CustomerContextDenial.None && result.Context is not null,
        "Expected an active, bound customer context.");
    return result.Context!;
}

async Task ExpectDenied(AuthenticateResult authentication, CustomerContextDenial denial, string scenario)
{
    var result = await resolver.ResolveAsync(authentication);
    Check(!result.Succeeded && result.Context is null && result.Denial == denial, scenario);
}

async Task ExpectRole(ClaimsPrincipal principal, object? resource, string role, bool allowed, string scenario)
{
    var result = await authorization.AuthorizeAsync(principal, resource, role);
    Check(result.Succeeded == allowed, scenario);
}

async Task ExpectThrowsAsync<T>(Func<Task> action, string scenario) where T : Exception
{
    try
    {
        await action();
    }
    catch (T)
    {
        return;
    }
    throw new InvalidOperationException(scenario);
}

void ExpectThrows<T>(Action action, string scenario) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }
    throw new InvalidOperationException(scenario);
}

ExpectThrows<ArgumentException>(() => new CustomerContextResolver(Guid.Empty, directoryId, scheme, store, clock),
    "An empty customer tenant was accepted.");
ExpectThrows<ArgumentException>(() => new CustomerContextResolver(tenantId, Guid.Empty, scheme, store, clock),
    "An empty directory tenant was accepted.");
ExpectThrows<ArgumentException>(() => new CustomerContextResolver(tenantId, directoryId, " ", store, clock),
    "An empty authentication scheme was accepted.");
ExpectThrows<ArgumentNullException>(() => new CustomerContextResolver(tenantId, directoryId, scheme, null!, clock),
    "A missing membership store was accepted.");
ExpectThrows<ArgumentNullException>(() => new CustomerContextResolver(tenantId, directoryId, scheme, store, null!),
    "A missing clock was accepted.");
ExpectThrows<ArgumentNullException>(() => new CustomerMembership(tenantId, userId, directoryId, objectId,
    true, now, now.AddMinutes(1), null!), "Missing membership roles were accepted.");
await ExpectThrowsAsync<ArgumentNullException>(async () => await resolver.ResolveAsync(null!),
    "A missing authentication result was accepted.");

store.Memberships = [Membership()];
var duplicateTenant = ValidIdentity();
duplicateTenant.AddClaim(new Claim("tid", directoryId.ToString("D")));
var duplicateSubject = ValidIdentity();
duplicateSubject.AddClaim(new Claim("oid", objectId.ToString("D")));
var wrongCase = Identity(null, objectId.ToString("D"));
wrongCase.AddClaim(new Claim("Tid", directoryId.ToString("D")));
var identityCases = new (AuthenticateResult Authentication, CustomerContextDenial Denial, string Name)[]
{
    (AuthenticateResult.NoResult(), CustomerContextDenial.Authentication, "No authentication"),
    (AuthenticateResult.Fail("invalid"), CustomerContextDenial.Authentication, "Failed authentication"),
    (Ticket(new ClaimsPrincipal(ValidIdentity()), "other-scheme"), CustomerContextDenial.Authentication, "Wrong scheme"),
    (Ticket(new ClaimsPrincipal(ValidIdentity()), includeExpiry: false), CustomerContextDenial.Authentication, "Missing token expiry"),
    (Ticket(new ClaimsPrincipal(ValidIdentity()), expires: now), CustomerContextDenial.Authentication, "Expired token"),
    (Ticket(new ClaimsPrincipal(ValidIdentity()), validFrom: now.AddSeconds(1)),
        CustomerContextDenial.Authentication, "Token not yet valid"),
    (Ticket(new ClaimsPrincipal(Identity(directoryId.ToString("D"), objectId.ToString("D"), authenticated: false))),
        CustomerContextDenial.Identity, "Unauthenticated identity"),
    (Ticket(new ClaimsPrincipal([ValidIdentity(), ValidIdentity()])), CustomerContextDenial.Identity, "Ambiguous identities"),
    (Ticket(new ClaimsPrincipal(Identity(null, objectId.ToString("D")))), CustomerContextDenial.Identity, "Missing tenant"),
    (Ticket(new ClaimsPrincipal(Identity(directoryId.ToString("D"), null))), CustomerContextDenial.Identity, "Missing subject"),
    (Ticket(new ClaimsPrincipal(Identity("not-a-guid", objectId.ToString("D")))), CustomerContextDenial.Identity, "Invalid tenant"),
    (Ticket(new ClaimsPrincipal(Identity(directoryId.ToString("D"), "not-a-guid"))), CustomerContextDenial.Identity, "Invalid subject"),
    (Ticket(new ClaimsPrincipal(Identity(Guid.Empty.ToString("D"), objectId.ToString("D")))),
        CustomerContextDenial.Identity, "Empty tenant"),
    (Ticket(new ClaimsPrincipal(Identity(directoryId.ToString("D"), Guid.Empty.ToString("D")))),
        CustomerContextDenial.Identity, "Empty subject"),
    (Ticket(new ClaimsPrincipal(duplicateTenant)), CustomerContextDenial.Identity, "Duplicate tenant"),
    (Ticket(new ClaimsPrincipal(duplicateSubject)), CustomerContextDenial.Identity, "Duplicate subject"),
    (Ticket(new ClaimsPrincipal(wrongCase)), CustomerContextDenial.Identity, "Wrong claim name"),
    (Ticket(new ClaimsPrincipal(Identity(otherId.ToString("D"), objectId.ToString("D")))),
        CustomerContextDenial.DirectoryTenant, "Unexpected directory tenant")
};
foreach (var (authentication, denial, name) in identityCases)
{
    var callsBefore = store.Calls;
    await ExpectDenied(authentication, denial, name);
    Check(store.Calls == callsBefore, $"{name} consulted the membership store.");
}

var membershipCases = new (IReadOnlyList<CustomerMembership> Memberships, string Name)[]
{
    ([], "Missing membership"),
    ([Membership(), Membership()], "Ambiguous memberships"),
    ([null!], "Null membership"),
    ([Membership(active: false)], "Revoked membership"),
    ([Membership(tenant: otherId)], "Wrong customer tenant"),
    ([Membership(user: Guid.Empty)], "Empty internal user"),
    ([Membership(directory: otherId)], "Wrong directory tenant in membership"),
    ([Membership(subject: otherId)], "Wrong directory subject in membership"),
    ([Membership(from: now.AddTicks(1))], "Membership not yet valid"),
    ([Membership(until: now)], "Expired membership"),
    ([Membership(from: now.AddMinutes(1), until: now.AddMinutes(-1))], "Invalid membership interval")
};
foreach (var (memberships, name) in membershipCases)
{
    store.Memberships = memberships;
    await ExpectDenied(Ticket(new ClaimsPrincipal(ValidIdentity(roles))), CustomerContextDenial.Membership, name);
}

store.Memberships = [Membership()];
var changingSubject = ValidIdentity([CustomerPolicies.Viewer]);
store.OnFind = () =>
{
    changingSubject.RemoveClaim(changingSubject.FindFirst("oid")!);
    changingSubject.AddClaim(new Claim("oid", otherId.ToString("D")));
};
await ExpectDenied(Ticket(new ClaimsPrincipal(changingSubject)), CustomerContextDenial.Identity,
    "Subject changed during membership lookup.");
var changingRoles = ValidIdentity([CustomerPolicies.Viewer]);
var pendingMembership = new TaskCompletionSource<IReadOnlyList<CustomerMembership>>(
    TaskCreationOptions.RunContinuationsAsynchronously);
store.OnFind = null;
store.Pending = pendingMembership;
var pendingResolution = resolver.ResolveAsync(Ticket(new ClaimsPrincipal(changingRoles))).AsTask();
Check(!pendingResolution.IsCompleted, "The membership read did not suspend.");
changingRoles.AddClaim(new Claim(ClaimTypes.Role, CustomerPolicies.Admin));
pendingMembership.SetResult([Membership()]);
var changedRoleResult = await pendingResolution;
Check(!changedRoleResult.Succeeded && changedRoleResult.Denial == CustomerContextDenial.Identity,
    "Roles changed while the membership read was suspended.");
store.Pending = null;
var changingPrincipal = new ClaimsPrincipal(ValidIdentity([CustomerPolicies.Viewer]));
store.OnFind = () => changingPrincipal.AddIdentity(ValidIdentity());
await ExpectDenied(Ticket(changingPrincipal), CustomerContextDenial.Identity,
    "An authenticated identity was added during membership lookup.");
store.OnFind = () => clock.Now = now.AddMinutes(2);
await ExpectDenied(Ticket(new ClaimsPrincipal(ValidIdentity())), CustomerContextDenial.Authentication,
    "Token expired during membership lookup.");
clock.Now = now;
store.OnFind = null;

var callsBeforeCancellation = store.Calls;
await ExpectThrowsAsync<OperationCanceledException>(
    async () => await resolver.ResolveAsync(Ticket(new ClaimsPrincipal(ValidIdentity())), new CancellationToken(true)),
    "Pre-cancelled resolution did not cancel.");
Check(store.Calls == callsBeforeCancellation, "Pre-cancelled resolution called the store.");
using (var cancellation = new CancellationTokenSource())
{
    store.OnFind = cancellation.Cancel;
    await ExpectThrowsAsync<OperationCanceledException>(
        async () => await resolver.ResolveAsync(Ticket(new ClaimsPrincipal(ValidIdentity())), cancellation.Token),
        "Cancellation during the membership read was ignored.");
    store.OnFind = null;
}
store.Failure = new InvalidOperationException("membership store unavailable");
await ExpectThrowsAsync<InvalidOperationException>(
    async () => await resolver.ResolveAsync(Ticket(new ClaimsPrincipal(ValidIdentity()))),
    "The membership store failure was hidden.");
store.Failure = null;
store.ReturnNull = true;
await ExpectThrowsAsync<InvalidOperationException>(
    async () => await resolver.ResolveAsync(Ticket(new ClaimsPrincipal(ValidIdentity()))),
    "A missing membership collection was hidden.");
store.ReturnNull = false;

var sourceRoles = new List<string> { CustomerPolicies.Viewer, CustomerPolicies.Member };
var snapshot = Membership(assignedRoles: sourceRoles);
sourceRoles.Clear();
store.Memberships = [snapshot];
var intersectedPrincipal = new ClaimsPrincipal(ValidIdentity([CustomerPolicies.Viewer, CustomerPolicies.Admin]));
var intersectedContext = await Resolve(intersectedPrincipal);
Check(intersectedContext.TenantId == tenantId && intersectedContext.UserId == userId &&
    intersectedContext.DirectoryTenantId == directoryId && intersectedContext.DirectoryObjectId == objectId,
    "Context did not preserve the server-resolved identifiers.");
Check(intersectedContext.Roles.SetEquals([CustomerPolicies.Viewer]),
    "Effective roles must be the immutable intersection of membership and authenticated roles.");
Check(store.LastDirectoryTenantId == directoryId && store.LastDirectoryObjectId == objectId,
    "The store lookup was not bound to the authenticated identity.");
await ExpectRole(intersectedPrincipal, intersectedContext, CustomerPolicies.Viewer, true, "Intersected viewer role denied.");
await ExpectRole(intersectedPrincipal, intersectedContext, CustomerPolicies.Admin, false, "Token-only admin role granted.");
await ExpectRole(intersectedPrincipal, intersectedContext, CustomerPolicies.Member, false, "Membership-only member role granted.");

store.Memberships = [Membership(from: now, until: now.AddMinutes(1))];
foreach (var role in roles)
{
    var identity = ValidIdentity([role]);
    var principal = new ClaimsPrincipal(identity);
    var context = await Resolve(principal);
    foreach (var candidate in roles)
    {
        await ExpectRole(principal, context, candidate, candidate == role, $"{role}: policy {candidate}.");
    }
    await ExpectRole(principal, null, role, false, $"{role}: missing context.");
    await ExpectRole(new ClaimsPrincipal(ValidIdentity([role])), context, role, false, $"{role}: cloned identity.");
    await ExpectRole(new ClaimsPrincipal([identity, ValidIdentity()]), context, role, false,
        $"{role}: multiple authenticated identities.");
    await ExpectRole(new ClaimsPrincipal(Identity(directoryId.ToString("D"), objectId.ToString("D"),
        [role], authenticated: false)), context, role, false, $"{role}: unauthenticated identity.");

    foreach (var policy in new[] { await policyProvider.GetDefaultPolicyAsync(),
        await policyProvider.GetFallbackPolicyAsync() ?? throw new InvalidOperationException("Missing fallback policy.") })
    {
        Check(!(await authorization.AuthorizeAsync(principal, context, policy)).Succeeded,
            $"{role}: unnamed policy did not deny.");
    }
}

var customRoleIdentity = Identity(directoryId.ToString("D"), objectId.ToString("D"),
    [CustomerPolicies.Viewer], roleClaimType: "roles");
var customRolePrincipal = new ClaimsPrincipal(customRoleIdentity);
var customRoleContext = await Resolve(customRolePrincipal);
await ExpectRole(customRolePrincipal, customRoleContext, CustomerPolicies.Viewer, true,
    "The configured identity role claim type was not honored.");
var casePrincipal = new ClaimsPrincipal(ValidIdentity([CustomerPolicies.Viewer.ToUpperInvariant()]));
var caseContext = await Resolve(casePrincipal);
await ExpectRole(casePrincipal, caseContext, CustomerPolicies.Viewer, false, "A differently cased role was accepted.");
var wrongRoleIdentity = ValidIdentity();
wrongRoleIdentity.AddClaim(new Claim("roles", CustomerPolicies.Viewer));
var wrongRolePrincipal = new ClaimsPrincipal(wrongRoleIdentity);
var wrongRoleContext = await Resolve(wrongRolePrincipal);
await ExpectRole(wrongRolePrincipal, wrongRoleContext, CustomerPolicies.Viewer, false,
    "A role from an unconfigured claim type was accepted.");

var mutableIdentity = ValidIdentity([CustomerPolicies.Viewer]);
var mutablePrincipal = new ClaimsPrincipal(mutableIdentity);
var mutableContext = await Resolve(mutablePrincipal);
var roleClaim = mutableIdentity.FindFirst(ClaimTypes.Role)!;
mutableIdentity.RemoveClaim(roleClaim);
await ExpectRole(mutablePrincipal, mutableContext, CustomerPolicies.Viewer, false, "A removed role remained authorized.");
mutableIdentity.AddClaim(roleClaim);
var oidClaim = mutableIdentity.FindFirst("oid")!;
mutableIdentity.RemoveClaim(oidClaim);
mutableIdentity.AddClaim(new Claim("oid", otherId.ToString("D")));
await ExpectRole(mutablePrincipal, mutableContext, CustomerPolicies.Viewer, false, "A changed subject remained authorized.");
mutableIdentity.AddClaim(oidClaim);
await ExpectRole(mutablePrincipal, mutableContext, CustomerPolicies.Viewer, false, "Duplicate subjects remained authorized.");
mutableIdentity.RemoveClaim(mutableIdentity.FindFirst("oid")!);
await ExpectRole(mutablePrincipal, mutableContext, CustomerPolicies.Viewer, true, "Restored identity was denied.");

clock.Now = now.AddTicks(-1);
await ExpectRole(mutablePrincipal, mutableContext, CustomerPolicies.Viewer, false, "A not-yet-valid context was authorized.");
clock.Now = now.AddMinutes(1);
await ExpectRole(mutablePrincipal, mutableContext, CustomerPolicies.Viewer, false, "An expired context was authorized.");
clock.Now = now;
await ExpectRole(mutablePrincipal, mutableContext, CustomerPolicies.Viewer, true, "A valid context was denied.");

store.Memberships = [Membership()];
var tokenPrincipal = new ClaimsPrincipal(ValidIdentity([CustomerPolicies.Viewer]));
var tokenResult = await resolver.ResolveAsync(Ticket(tokenPrincipal, expires: now.AddSeconds(30), validFrom: now));
var tokenContext = tokenResult.Context ?? throw new InvalidOperationException("Expected token-bounded context.");
Check(tokenContext.ValidFrom == now && tokenContext.ValidUntil == now.AddSeconds(30),
    "Context validity must be bounded by the validated token.");
clock.Now = now.AddSeconds(29);
await ExpectRole(tokenPrincipal, tokenContext, CustomerPolicies.Viewer, true, "An unexpired token was denied.");
clock.Now = now.AddSeconds(30);
await ExpectRole(tokenPrincipal, tokenContext, CustomerPolicies.Viewer, false, "An expired token remained authorized.");
clock.Now = now.AddTicks(-1);
await ExpectRole(tokenPrincipal, tokenContext, CustomerPolicies.Viewer, false, "A not-yet-valid token was authorized.");
clock.Now = now;

// ResourceAcl, LiveResourceAuthorizer, and server-owned in-memory store tests.
ExpectThrows<ArgumentException>(
    () => new ResourceAclEntry(Guid.Empty, "m365-graph", "doc-1", "v1", [userId], [], false, now, now.AddHours(1)),
    "Empty tenant ID in ResourceAclEntry must throw.");
ExpectThrows<ArgumentException>(
    () => new ResourceAclEntry(tenantId, " ", "doc-1", "v1", [userId], [], false, now, now.AddHours(1)),
    "Blank provider ID in ResourceAclEntry must throw.");
ExpectThrows<ArgumentException>(
    () => new ResourceAclEntry(tenantId, "m365-graph", " ", "v1", [userId], [], false, now, now.AddHours(1)),
    "Blank source ID in ResourceAclEntry must throw.");
ExpectThrows<ArgumentException>(
    () => new ResourceAclEntry(tenantId, "m365-graph", "doc-1", " ", [userId], [], false, now, now.AddHours(1)),
    "Blank version in ResourceAclEntry must throw.");
ExpectThrows<ArgumentNullException>(
    () => new ResourceAclEntry(tenantId, "m365-graph", "doc-1", "v1", null!, [], false, now, now.AddHours(1)),
    "Null allowedUserIds must throw.");
ExpectThrows<ArgumentNullException>(
    () => new ResourceAclEntry(tenantId, "m365-graph", "doc-1", "v1", [], null!, false, now, now.AddHours(1)),
    "Null allowedRoles must throw.");
ExpectThrows<ArgumentNullException>(() => ResourceAccessResult.Allow(null!), "Allow(null) must throw.");
ExpectThrows<ArgumentException>(() => ResourceAccessResult.Deny(ResourceAccessDenial.None), "Deny(None) must throw.");

var memMemberships = new InMemoryCustomerMembershipStore();
var memAcls = new InMemoryResourceAclStore();
ExpectThrows<ArgumentOutOfRangeException>(
    () => new LiveResourceAuthorizer(memMemberships, memAcls, clock, TimeSpan.Zero),
    "Non-positive staleness window must throw.");
ExpectThrows<ArgumentNullException>(() => memMemberships.Upsert(null!), "Upsert(null) membership must throw.");
ExpectThrows<ArgumentNullException>(() => memAcls.Upsert(null!), "Upsert(null) ACL must throw.");

var activeMembership = Membership(assignedRoles: [CustomerPolicies.Viewer]);
memMemberships.Upsert(activeMembership);
var memResolver = new CustomerContextResolver(tenantId, directoryId, scheme, memMemberships, clock);
var liveAuthorizer = new LiveResourceAuthorizer(memMemberships, memAcls, clock, TimeSpan.FromMinutes(15));
var viewerPrincipal = new ClaimsPrincipal(ValidIdentity([CustomerPolicies.Viewer]));
var liveCtx = (await memResolver.ResolveAsync(Ticket(viewerPrincipal, expires: now.AddMinutes(30)))).Context!;

var validAcl = new ResourceAclEntry(
    tenantId, "m365-graph", "doc-1", "v1",
    [userId], [CustomerPolicies.Admin], false, now.AddMinutes(-5), now.AddHours(1));
memAcls.Upsert(validAcl);
var allowedByUser = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-1", "v1");
Check(allowedByUser.Allowed && allowedByUser.Denial == ResourceAccessDenial.None && ReferenceEquals(allowedByUser.Entry, validAcl),
    "Valid user ACL should be allowed.");

var roleOnlyAcl = new ResourceAclEntry(
    tenantId, "m365-graph", "doc-role", "v2",
    [], [CustomerPolicies.Viewer], false, now.AddMinutes(-1), now.AddHours(1));
memAcls.Upsert(roleOnlyAcl);
var allowedByRole = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-role");
Check(allowedByRole.Allowed, "Valid role ACL should be allowed.");

var wrongVersion = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-1", "v999");
Check(!wrongVersion.Allowed && wrongVersion.Denial == ResourceAccessDenial.VersionMismatch, "Version mismatch must deny.");

var notAllowedAcl = new ResourceAclEntry(
    tenantId, "m365-graph", "doc-admin", "v1",
    [otherId], [CustomerPolicies.Admin], false, now, now.AddHours(1));
memAcls.Upsert(notAllowedAcl);
var deniedPrincipal = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-admin");
Check(!deniedPrincipal.Allowed && deniedPrincipal.Denial == ResourceAccessDenial.PrincipalNotAllowed,
    "Unlisted user and role must deny.");

var missingAcl = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-missing");
Check(!missingAcl.Allowed && missingAcl.Denial == ResourceAccessDenial.AclMissing, "Missing ACL must deny.");

// Stale ACL (older than 15 min) and future LastValidatedAt and expired ACL.
memAcls.Upsert(new ResourceAclEntry(
    tenantId, "m365-graph", "doc-stale", "v1",
    [userId], [], false, now.AddMinutes(-16), now.AddHours(1)));
var staleDecision = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-stale");
Check(!staleDecision.Allowed && staleDecision.Denial == ResourceAccessDenial.AclStale, "Stale ACL must deny.");

memAcls.Upsert(new ResourceAclEntry(
    tenantId, "m365-graph", "doc-future", "v1",
    [userId], [], false, now.AddMinutes(1), now.AddHours(1)));
var futureDecision = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-future");
Check(!futureDecision.Allowed && futureDecision.Denial == ResourceAccessDenial.AclStale, "Future-dated ACL must deny.");

memAcls.Upsert(new ResourceAclEntry(
    tenantId, "m365-graph", "doc-exp", "v1",
    [userId], [], false, now, now));
var expiredAclDecision = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-exp");
Check(!expiredAclDecision.Allowed && expiredAclDecision.Denial == ResourceAccessDenial.AclStale, "Expired ACL must deny.");

// Revoked ACL via InMemoryResourceAclStore.Revoke.
Check(!memAcls.Revoke(tenantId, "m365-graph", "doc-nonexistent"), "Revoking unknown ACL returns false.");
Check(memAcls.Revoke(tenantId, "m365-graph", "doc-1"), "Revoking existing ACL returns true.");
var revokedAclDecision = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-1");
Check(!revokedAclDecision.Allowed && revokedAclDecision.Denial == ResourceAccessDenial.AclRevoked, "Revoked ACL must deny.");

// Membership role stripped live.
memMemberships.Upsert(Membership(assignedRoles: [CustomerPolicies.Admin]));
var strippedRoleDecision = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-role");
Check(!strippedRoleDecision.Allowed && strippedRoleDecision.Denial == ResourceAccessDenial.MembershipRevoked,
    "Membership losing context roles must deny.");

// Inactive membership and revoked membership.
memMemberships.Upsert(Membership(active: false, assignedRoles: [CustomerPolicies.Viewer]));
var inactiveMemDecision = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-role");
Check(!inactiveMemDecision.Allowed && inactiveMemDecision.Denial == ResourceAccessDenial.MembershipRevoked,
    "Inactive membership must deny.");
Check(memMemberships.Revoke(directoryId, objectId), "Revoking membership returns true.");
Check(!memMemberships.Revoke(directoryId, objectId), "Second revoke returns false.");

// Context expiry and store edge cases (null collection, clock expiry during lookup, mismatched membership fields).
clock.Now = liveCtx.ValidUntil;
var expiredCtxDecision = await liveAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-role");
Check(!expiredCtxDecision.Allowed && expiredCtxDecision.Denial == ResourceAccessDenial.ContextExpired,
    "Expired context must deny.");
clock.Now = now;

var edgeAuthorizer = new LiveResourceAuthorizer(store, memAcls, clock, TimeSpan.FromMinutes(15));
store.ReturnNull = true;
await ExpectThrowsAsync<InvalidOperationException>(
    () => edgeAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-role").AsTask(),
    "Null membership collection must throw.");
store.ReturnNull = false;

store.Memberships = [Membership(assignedRoles: [CustomerPolicies.Viewer])];
store.OnFind = () => clock.Now = liveCtx.ValidUntil;
var midFlightExpiry = await edgeAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-role");
Check(!midFlightExpiry.Allowed && midFlightExpiry.Denial == ResourceAccessDenial.ContextExpired,
    "Context expiring during lookup must deny.");
store.OnFind = null;
clock.Now = now;

store.Memberships = [Membership(tenant: otherId, assignedRoles: [CustomerPolicies.Viewer])];
var tenantMismatchMem = await edgeAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-role");
Check(!tenantMismatchMem.Allowed && tenantMismatchMem.Denial == ResourceAccessDenial.MembershipRevoked,
    "Tenant-mismatched live membership must deny.");

// Context or membership expiring during the ACL store await must fail closed even for a fresh ACL.
var aclStore = new TestResourceAclStore();
var aclEdgeAuthorizer = new LiveResourceAuthorizer(store, aclStore, clock, TimeSpan.FromMinutes(15));

store.Memberships = [Membership(until: now.AddMinutes(10), assignedRoles: [CustomerPolicies.Viewer])];
aclStore.Entry = new ResourceAclEntry(
    tenantId, "m365-graph", "doc-acl-race", "v1",
    [userId], [CustomerPolicies.Viewer], false, liveCtx.ValidUntil, liveCtx.ValidUntil.AddHours(1));
aclStore.OnGet = () => clock.Now = liveCtx.ValidUntil;
var ctxExpiredDuringAcl = await aclEdgeAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-acl-race", "v1");
Check(!ctxExpiredDuringAcl.Allowed && ctxExpiredDuringAcl.Denial == ResourceAccessDenial.ContextExpired,
    "Context expiring during ACL lookup must fail closed with ContextExpired.");
aclStore.OnGet = null;
clock.Now = now;

aclStore.Entry = new ResourceAclEntry(
    tenantId, "m365-graph", "doc-acl-race", "v1",
    [userId], [CustomerPolicies.Viewer], false, liveCtx.ValidFrom.AddSeconds(-5), now.AddHours(1));
aclStore.OnGet = () => clock.Now = liveCtx.ValidFrom.AddTicks(-1);
var ctxNotYetValidDuringAcl = await aclEdgeAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-acl-race", "v1");
Check(!ctxNotYetValidDuringAcl.Allowed && ctxNotYetValidDuringAcl.Denial == ResourceAccessDenial.ContextExpired,
    "Context becoming not-yet-valid during ACL lookup must fail closed with ContextExpired.");
aclStore.OnGet = null;
clock.Now = now;

var shorterMembershipUntil = now.AddSeconds(10);
store.Memberships = [Membership(from: now.AddSeconds(-5), until: shorterMembershipUntil, assignedRoles: [CustomerPolicies.Viewer])];
aclStore.Entry = new ResourceAclEntry(
    tenantId, "m365-graph", "doc-acl-race", "v1",
    [userId], [CustomerPolicies.Viewer], false, shorterMembershipUntil, shorterMembershipUntil.AddHours(1));
aclStore.OnGet = () => clock.Now = shorterMembershipUntil;
var membershipExpiredDuringAcl = await aclEdgeAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-acl-race", "v1");
Check(!membershipExpiredDuringAcl.Allowed && membershipExpiredDuringAcl.Denial == ResourceAccessDenial.MembershipRevoked,
    "Membership expiring during ACL lookup must fail closed with MembershipRevoked.");
aclStore.OnGet = null;
clock.Now = now;

aclStore.Entry = new ResourceAclEntry(
    tenantId, "m365-graph", "doc-acl-race", "v1",
    [userId], [CustomerPolicies.Viewer], false, now.AddSeconds(-10), now.AddHours(1));
aclStore.OnGet = () => clock.Now = now.AddSeconds(-6);
var membershipNotYetValidDuringAcl = await aclEdgeAuthorizer.AuthorizeResourceAsync(liveCtx, "m365-graph", "doc-acl-race", "v1");
Check(!membershipNotYetValidDuringAcl.Allowed && membershipNotYetValidDuringAcl.Denial == ResourceAccessDenial.MembershipRevoked,
    "Membership becoming not-yet-valid during ACL lookup must fail closed with MembershipRevoked.");
aclStore.OnGet = null;
clock.Now = now;

Console.WriteLine("Customer identity, membership, resource ACL, and authorization tests passed.");

internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class TestResourceAclStore : IResourceAclStore
{
    public ResourceAclEntry? Entry { get; set; }
    public Action? OnGet { get; set; }

    public ValueTask<ResourceAclEntry?> GetAclAsync(
        Guid tenantId,
        string providerId,
        string sourceId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OnGet?.Invoke();
        return ValueTask.FromResult(Entry);
    }
}

internal sealed class TestMembershipStore : ICustomerMembershipStore
{
    public IReadOnlyList<CustomerMembership> Memberships { get; set; } = [];
    public Exception? Failure { get; set; }
    public bool ReturnNull { get; set; }
    public Action? OnFind { get; set; }
    public TaskCompletionSource<IReadOnlyList<CustomerMembership>>? Pending { get; set; }
    public int Calls { get; private set; }
    public Guid LastDirectoryTenantId { get; private set; }
    public Guid LastDirectoryObjectId { get; private set; }

    public ValueTask<IReadOnlyList<CustomerMembership>> FindActiveAsync(
        Guid directoryTenantId,
        Guid directoryObjectId,
        CancellationToken cancellationToken)
    {
        Calls++;
        LastDirectoryTenantId = directoryTenantId;
        LastDirectoryObjectId = directoryObjectId;
        OnFind?.Invoke();
        if (Failure is not null) return ValueTask.FromException<IReadOnlyList<CustomerMembership>>(Failure);
        if (Pending is not null) return new ValueTask<IReadOnlyList<CustomerMembership>>(Pending.Task);
        return ValueTask.FromResult(ReturnNull ? null! : Memberships);
    }
}
