using Microsoft.Extensions.Logging;
using SqlSugar;
using Struo.Application.Security;

namespace Struo.Infrastructure.Identity;

public sealed class SqlSugarSuperAdminPromotionSessions(
    ISqlSugarClient db, IUserSessionRevocationService revocation, ILogger<SqlSugarSuperAdminPromotionSessions> logger)
    : ISuperAdminPromotionSessions
{
    // One typed update: the session generation moves and the API access token is cleared; the row's version
    // and its other columns stay as they are. The member-init form types the nulls for every backend.
    public async Task InvalidateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0) return;
        var ids = userIds.ToList();
        await db.Updateable<User>()
            .SetColumns(u => new User
            {
                SessionGeneration = u.SessionGeneration + 1,
                AccessToken = null,
                AccessTokenCreatedAt = null,
                AccessTokenLastUsedAt = null,
            })
            .Where(u => ids.Contains(u.Id))
            .ExecuteCommandAsync(ct);
    }

    public async Task CleanUpAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        foreach (var userId in userIds)
        {
            try
            {
                await revocation.RevokeAllForUserAsync(userId, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex,
                    "Removing the stored sessions of user {UserId} after a super-admin promotion failed; " +
                    "their tickets are refused by the session generation.", userId);
            }
        }
    }
}
