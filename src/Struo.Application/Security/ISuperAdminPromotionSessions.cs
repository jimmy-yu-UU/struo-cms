namespace Struo.Application.Security;

/// <summary>
/// Ends the sessions a user holds when a write makes them a member of a super-admin role they did not belong
/// to. A session was issued under the permissions the user had then, and a super-admin's reach is wider.
/// <see cref="InvalidateAsync"/> moves the user's session generation inside the write's transaction, which is
/// what ends every session: a ticket carries the generation it was issued under and every cookie request
/// compares it with the stored one, so the sessions end even if the cleanup after the commit fails.
/// <see cref="CleanUpAsync"/> then removes the tickets themselves; its failure is logged, never thrown.
/// </summary>
public interface ISuperAdminPromotionSessions
{
    /// <summary>Increments the session generation of each user. Called inside the write transaction, so a write
    /// that rolls back leaves the generation as it was.</summary>
    Task InvalidateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    /// <summary>Removes every stored session of each user, once the write is committed. Never throws: a
    /// failure is logged, and the sessions it missed are already refused by their generation.</summary>
    Task CleanUpAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);
}
