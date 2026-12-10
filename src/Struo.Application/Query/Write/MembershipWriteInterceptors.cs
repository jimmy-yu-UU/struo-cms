// src/Struo.Application/Query/Write/MembershipWriteInterceptors.cs
using Struo.Application.Metadata;
using Struo.Application.Security;
using Struo.Domain.Query;

namespace Struo.Application.Query;

/// <summary>Reads the id properties of a junction row, before and after a write.</summary>
internal static class JunctionRowReader
{
    /// <summary>The value of <paramref name="property"/> on the row as stored before the write (the
    /// pre-merge copy of an update, else the entity itself), and on the entity the write produced.</summary>
    internal static IReadOnlyCollection<Guid> Ids(
        IEntityRegistry registry, ItemWriteContext context, string property)
    {
        var descriptor = registry.Get(context.Meta.Name)!;
        var accessor = descriptor.Properties.GetValueOrDefault(property);
        var ids = new HashSet<Guid>();
        foreach (var row in new[] { context.Existing, context.Entity })
            if (row is not null && accessor?.GetValue(row) is Guid id && id != Guid.Empty) ids.Add(id);
        return ids;
    }

    internal static Guid? Value(IEntityRegistry registry, object row, string collection, string property) =>
        registry.Get(collection)!.Properties.GetValueOrDefault(property)?.GetValue(row) as Guid?;

    internal static Guid? Before(IEntityRegistry registry, ItemWriteContext context, string property)
    {
        var accessor = registry.Get(context.Meta.Name)!.Properties.GetValueOrDefault(property);
        return accessor?.GetValue(context.Existing ?? context.Entity) as Guid?;
    }
}

/// <summary>
/// Writes to the hidden <c>userRole</c> junction, which the item API reaches without the user form. Like
/// the form's role field it is governed by write on <c>user</c>; only a super-admin can touch a membership
/// of a super-admin role or of a super-admin account, and the last active super-admin account cannot lose
/// its membership (a conflict that rolls the write back). A write that makes a user a member of a
/// super-admin role they did not belong to ends that user's cookie sessions and clears their API access token
/// (<see cref="ISuperAdminPromotionSessions"/>). A caller who is not a super-admin creates a membership (a new row, or a row moved to another role or user) only in a role
/// whose grants it holds itself (<see cref="RoleAssignmentCeiling"/>).
/// </summary>
public sealed class UserRoleWriteInterceptor(
    IEntityRegistry registry, SuperAdminGuard guard, ISuperAdminPromotionSessions promotionSessions,
    RoleAssignmentCeiling ceiling)
    : IItemWriteInterceptor, IInTransactionPreWrite
{
    private const string RoleId = "RoleId";
    private const string UserId = "UserId";

    // A user who becomes a member of a super-admin role loses their sessions with the write.
    private readonly SuperAdminPromotionTracker promotions = new(guard, promotionSessions);

    // The users of the write in flight that belonged to a super-admin role before it; read inside the
    // transaction, after the super-admin role rows are locked.
    private IReadOnlySet<Guid> superAdminBefore = new HashSet<Guid>();

    public bool AppliesTo(string collection) =>
        string.Equals(collection, RbacCollections.UserRole, StringComparison.OrdinalIgnoreCase);

    public async Task BeforeWriteAsync(ItemWriteContext context, CancellationToken ct)
    {
        await guard.RequireForRolesAsync(
            JunctionRowReader.Ids(registry, context, RoleId), "change the members of a super-admin role", ct);
        foreach (var userId in JunctionRowReader.Ids(registry, context, UserId))
            await guard.RequireForUserAsync(userId, "change a super-admin account", ct);
        await RequireCeilingForNewMembershipAsync(context, ct);
    }

    // A row that names a role or user it did not name before is a new membership.
    private async Task RequireCeilingForNewMembershipAsync(ItemWriteContext context, CancellationToken ct)
    {
        if (context.Operation is not (ItemWriteOperation.Create or ItemWriteOperation.Update or ItemWriteOperation.Revert))
            return;

        var role = JunctionRowReader.Value(registry, context.Entity, context.Meta.Name, RoleId);
        var user = JunctionRowReader.Value(registry, context.Entity, context.Meta.Name, UserId);
        var isNew = context.Existing is null
                    || JunctionRowReader.Value(registry, context.Existing, context.Meta.Name, RoleId) != role
                    || JunctionRowReader.Value(registry, context.Existing, context.Meta.Name, UserId) != user;
        if (isNew && role is { } roleId && roleId != Guid.Empty) await ceiling.RequireAsync([roleId], ct);
    }

    async Task IInTransactionPreWrite.BeforeWriteInTransactionAsync(ItemWriteContext context, CancellationToken ct)
    {
        await guard.LockSuperAdminRolesAsync(ct);
        await guard.RequireForRolesAsync(
            JunctionRowReader.Ids(registry, context, RoleId), "change the members of a super-admin role", ct);
        var users = JunctionRowReader.Ids(registry, context, UserId);
        foreach (var userId in users)
            await guard.RequireForUserAsync(userId, "change a super-admin account", ct);
        superAdminBefore = await guard.SuperAdminStatusBeforeAsync(users, ct);
        await promotions.SnapshotBeforeAsync([.. users], ct);
    }

    public async Task InTransactionAsync(ItemWriteContext context, CancellationToken ct)
    {
        await guard.EnsureSuperAdminStatusUnchangedAsync(
            superAdminBefore, JunctionRowReader.Ids(registry, context, UserId), ct);
        await promotions.RecordAfterAsync(ct);
        if (context.Operation == ItemWriteOperation.Create) return;
        if (JunctionRowReader.Before(registry, context, RoleId) is not { } roleId
            || !await guard.IsSuperAdminRoleAsync(roleId, ct)) return;

        await guard.EnsureActiveSuperAdminAsync(ct);
    }

    public Task AfterCommitAsync(ItemWriteContext context, CancellationToken ct) => promotions.CleanUpAsync(ct);
}

/// <summary>Writes to the hidden <c>permission</c> junction, governed by write on <c>role</c>; the grants
/// of a super-admin role and of the <c>public</c> role are a super-admin's to change. A write names a
/// known collection and stores it in the casing the metadata reports, as the role permission matrix does;
/// an update that leaves the stored collection as it is keeps it. A caller who is not a super-admin turns
/// a flag on only for a collection on which it holds that flag (<see cref="GrantCeiling"/>); a row moved
/// to another role or collection counts as a new grant.</summary>
public sealed class PermissionWriteInterceptor(
    IEntityRegistry registry, SuperAdminGuard guard, IMetadataProvider metadata, GrantCeiling ceiling)
    : IItemWriteInterceptor
{
    private const string CollectionProperty = "Collection";
    private const string RoleIdProperty = "RoleId";

    public bool AppliesTo(string collection) =>
        string.Equals(collection, RbacCollections.Permission, StringComparison.OrdinalIgnoreCase);

    public async Task BeforeWriteAsync(ItemWriteContext context, CancellationToken ct)
    {
        await guard.RequireToChangeRolesAsync(JunctionRowReader.Ids(registry, context, RoleIdProperty), grants: true, ct);
        if (context.Operation is not (ItemWriteOperation.Create or ItemWriteOperation.Update or ItemWriteOperation.Revert))
            return;

        CanonicalizeCollection(context);
        ceiling.Require(StoredGrant(context), [ToGrant(context.Entity)]);
    }

    // The row as stored before the write, when it still names the same role and collection; a moved row has
    // no before-state.
    private PermissionGrant[] StoredGrant(ItemWriteContext context)
    {
        if (context.Existing is null) return [];
        var before = ToGrant(context.Existing);
        var after = ToGrant(context.Entity);
        var sameRole = Equals(Property(context.Existing, RoleIdProperty), Property(context.Entity, RoleIdProperty));
        return sameRole && string.Equals(before.Collection, after.Collection, StringComparison.OrdinalIgnoreCase)
            ? [before]
            : [];
    }

    private PermissionGrant ToGrant(object row) =>
        new(Property(row, CollectionProperty) as string ?? "",
            Property(row, "CanRead") is true, Property(row, "CanWrite") is true, Property(row, "CanDelete") is true);

    private object? Property(object row, string name) =>
        registry.Get(RbacCollections.Permission)!.Properties.GetValueOrDefault(name)?.GetValue(row);

    private void CanonicalizeCollection(ItemWriteContext context)
    {
        var accessor = registry.Get(context.Meta.Name)!.Properties.GetValueOrDefault(CollectionProperty);
        if (accessor is not { CanWrite: true } || accessor.GetValue(context.Entity) is not string name) return;

        if (metadata.GetCollection(name) is { } known)
        {
            accessor.SetValue(context.Entity, known.Name);
            return;
        }
        var stored = context.Existing is null ? null : accessor.GetValue(context.Existing) as string;
        if (!string.Equals(stored, name, StringComparison.Ordinal))
            throw new QueryException($"Unknown collection: {name}.");
    }
}
