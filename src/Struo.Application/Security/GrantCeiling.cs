using Struo.Domain.Query;

namespace Struo.Application.Security;

/// <summary>
/// The one place that limits what a caller who is not a super-admin may grant: a read, write or delete flag
/// can be turned on for a collection only when the caller's own effective permissions hold that flag on it.
/// The matrix endpoint and the <c>permission</c> item write both call it, and the role assignment check
/// applies it to the grants of a role a user joins (<see cref="RoleAssignmentCeiling"/>). A flag the grant
/// already had on may stay on, and turning a flag off or removing a grant is never refused.
/// </summary>
public sealed class GrantCeiling(ICurrentPermissions permissions)
{
    /// <summary>Throws <see cref="PermissionDeniedException"/> (403) when <paramref name="after"/> turns on a
    /// flag the caller does not hold. <paramref name="before"/> holds the grants as stored for the same role;
    /// a grant whose collection is not among them is new, so every flag it has on is checked. A caller
    /// moving a grant to another role passes no <paramref name="before"/>.</summary>
    public void Require(IReadOnlyCollection<PermissionGrant> before, IReadOnlyCollection<PermissionGrant> after)
    {
        var refused = Refused(before, after);
        if (refused.Count > 0)
            throw new PermissionDeniedException(
                $"Only a super-admin can grant permissions the caller does not hold on: {string.Join(", ", refused)}.");
    }

    /// <summary>Throws <see cref="PermissionDeniedException"/> (403) when <paramref name="roleGrants"/>, the
    /// grants of a role a user is about to join, turn on a flag the caller does not hold.</summary>
    public void RequireAssignable(IReadOnlyCollection<PermissionGrant> roleGrants)
    {
        var refused = Refused([], roleGrants);
        if (refused.Count > 0)
            throw new PermissionDeniedException(
                $"Only a super-admin can assign a role that grants permissions the caller does not hold on: {string.Join(", ", refused)}.");
    }

    private List<string> Refused(IReadOnlyCollection<PermissionGrant> before, IReadOnlyCollection<PermissionGrant> after)
    {
        var held = permissions.Current;
        if (held.IsSuperAdmin) return [];

        return after
            .Where(grant => TurnsOnUnheldFlag(held, before, grant))
            .Select(grant => grant.Collection)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool TurnsOnUnheldFlag(
        EffectivePermissions held, IReadOnlyCollection<PermissionGrant> before, PermissionGrant grant)
    {
        var stored = before.FirstOrDefault(b =>
            string.Equals(b.Collection, grant.Collection, StringComparison.OrdinalIgnoreCase));
        return (grant.CanRead && stored?.CanRead != true && !held.CanRead(grant.Collection))
               || (grant.CanWrite && stored?.CanWrite != true && !held.CanWrite(grant.Collection))
               || (grant.CanDelete && stored?.CanDelete != true && !held.CanDelete(grant.Collection));
    }
}
