using Struo.Application.Security;

namespace Struo.Application.Query;

/// <summary>
/// For one write: which users became members of a super-admin role without having belonged to one. Their
/// session generation moves and their API access token is cleared inside the write's transaction, which ends
/// every cookie session they hold, and their stored sessions are removed once the write is committed
/// (<see cref="ISuperAdminPromotionSessions"/>). The
/// membership before the write is read inside the transaction, after the super-admin role rows are locked;
/// the membership after it is read in the same transaction, once the rows are written.
/// </summary>
internal sealed class SuperAdminPromotionTracker(SuperAdminGuard guard, ISuperAdminPromotionSessions sessions)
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

    /// <summary>Finds which of the users noted by <see cref="SnapshotBeforeAsync"/> belong to a super-admin
    /// role now and increments the session generation of each.</summary>
    internal async Task RecordAfterAsync(CancellationToken ct)
    {
        if (notMembersBefore.Count == 0) return;

        var now = await guard.SuperAdminMembersAsync(notMembersBefore, ct);
        notMembersBefore = [];
        if (now.Count == 0) return;

        await sessions.InvalidateAsync([.. now], ct);
        promoted.UnionWith(now);
    }

    /// <summary>Removes the stored sessions of each promoted user, after the commit. A failure is logged by
    /// <see cref="ISuperAdminPromotionSessions.CleanUpAsync"/> and never reaches the caller.</summary>
    internal async Task CleanUpAsync(CancellationToken ct)
    {
        var users = promoted.ToList();
        promoted.Clear();
        if (users.Count > 0) await sessions.CleanUpAsync(users, ct);
    }
}
