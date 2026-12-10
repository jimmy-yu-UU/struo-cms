namespace Struo.Application.Security;

/// <summary>
/// Ends the cookie sessions a user holds and clears their API access token when a write makes them a member of
/// a super-admin role they did not belong to. A session or token was issued under the permissions the user had
/// then, and a super-admin's reach is wider.
/// <see cref="InvalidateAsync"/> runs inside the write's transaction. It moves the user's session generation,
/// which is what ends every cookie session: a ticket carries the generation it was issued under and every
/// cookie request compares it with the stored one, so the sessions end even if the cleanup after the commit
/// fails. In the same statement it clears the access token and its timestamps, so a bearer request with the
/// old token is refused.
/// <see cref="CleanUpAsync"/> then removes the tickets themselves; its failure is logged, never thrown.
/// </summary>
public interface ISuperAdminPromotionSessions
{
    /// <summary>Increments the session generation of each user and clears their API access token. Called inside
    /// the write transaction, so a write that rolls back leaves both as they were.</summary>
    Task InvalidateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    /// <summary>Removes every stored session of each user, once the write is committed. Never throws: a
    /// failure is logged, and the sessions it missed are already refused by their generation.</summary>
    Task CleanUpAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);
}
