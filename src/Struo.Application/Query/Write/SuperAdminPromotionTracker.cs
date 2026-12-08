using Struo.Application.Security;

namespace Struo.Application.Query;

/// <summary>
/// For one write: which users became members of a super-admin role without having belonged to one, so
/// their sessions can be ended once the write is committed. A session was issued under the permissions the
/// user had then, and a super-admin's reach is wider than any other role's. The membership before the write
/// is read inside the transaction, after the super-admin role rows are locked; the membership after it is
/// read in the same transaction, once the rows are written.
/// </summary>
internal sealed class SuperAdminPromotionTracker(SuperAdminGuard guard, IUserSessionRevocationService sessionRevocation)
{
    private IReadOnlyCollection<Guid> notMembersBefore = [];
    private readonly HashSet<Guid> promoted = [];

    /// <summary>Notes which of <paramref name="userIds"/> belong to no super-admin role yet.</summary>
    internal async Task SnapshotBeforeAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        promoted.Clear();
        var members = await guard.SuperAdminMembersAsync(userIds, ct);
        notMembersBefore = [.. userIds.Where(id => !members.Contains(id))];
    }

    /// <summary>Records which of the users noted by <see cref="SnapshotBeforeAsync"/> belong to a
    /// super-admin role now.</summary>
    internal async Task RecordAfterAsync(CancellationToken ct)
    {
        if (notMembersBefore.Count == 0) return;

        promoted.UnionWith(await guard.SuperAdminMembersAsync(notMembersBefore, ct));
        notMembersBefore = [];
    }

    /// <summary>Revokes every session of each promoted user. The write stays committed whatever happens
    /// here; a failure surfaces as a distinct, client-safe error after every user was tried.</summary>
    internal async Task RevokeAsync(CancellationToken ct)
    {
        var users = promoted.ToList();
        promoted.Clear();
        Exception? failure = null;
        foreach (var userId in users)
        {
            try
            {
                await sessionRevocation.RevokeAllForUserAsync(userId, ct);
            }
            catch (Exception ex)
            {
                failure ??= ex;
            }
        }

        if (failure is not null)
            throw new SessionRevocationFailedException(
                "The change was committed, but revoking the existing sessions of a user who became a " +
                "super-admin failed. Some sessions may still be active.", failure);
    }
}
