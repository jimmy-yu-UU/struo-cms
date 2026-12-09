namespace Struo.Application.Security;

/// <summary>
/// Limits which roles a caller who is not a super-admin may make a user a member of: only a role whose grants
/// are all flags the caller holds (<see cref="GrantCeiling"/>; the public floor counts as held). A role without
/// grants is open to anyone who may write <c>user</c>. A super-admin is unrestricted. Only a membership the user
/// does not already have is checked; ending one is never refused. Every write that can produce a
/// <c>userRole</c> row calls it: the <c>userRole</c> item write and the <c>roles</c> of a <c>user</c> write.
/// </summary>
public sealed class RoleAssignmentCeiling(
    GrantCeiling ceiling, ICurrentPermissions permissions, IRolePermissionStore store)
{
    /// <summary>Checks the roles in <paramref name="roleIds"/>, each a membership the user is about to gain.</summary>
    public async Task RequireAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default)
    {
        if (permissions.Current.IsSuperAdmin || roleIds.Count == 0) return;

        var data = await store.LoadForRolesAsync([.. roleIds], ct);
        var grants = data.Permissions
            .Where(p => roleIds.Contains(p.RoleId))
            .Select(p => new PermissionGrant(p.Collection, p.CanRead, p.CanWrite, p.CanDelete))
            .ToList();
        ceiling.RequireAssignable(grants);
    }

    /// <summary>Checks the roles among <paramref name="requestedRoleIds"/> that <paramref name="userId"/> does
    /// not belong to yet; a new user (null) gains all of them.</summary>
    public async Task RequireNewAsync(
        Guid? userId, IReadOnlyCollection<Guid> requestedRoleIds, CancellationToken ct = default)
    {
        if (permissions.Current.IsSuperAdmin || requestedRoleIds.Count == 0) return;

        var current = userId is null
            ? new HashSet<Guid>()
            : (await store.LoadForUserAsync(userId, ct)).Roles.Select(r => r.Id).ToHashSet();
        await RequireAsync([.. requestedRoleIds.Where(id => !current.Contains(id)).Distinct()], ct);
    }
}
