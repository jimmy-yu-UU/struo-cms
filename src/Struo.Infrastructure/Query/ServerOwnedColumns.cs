using Struo.Infrastructure.Identity;

namespace Struo.Infrastructure.Query;

/// <summary>
/// Columns that only a dedicated store writes. The item repository leaves them out of every entity update, so
/// a save of a copy read earlier cannot write an older value back over a change made in between. Inserts write
/// every column. For <c>User</c> these are the session generation and the API access token with its two
/// timestamps; the account store, the credential store and the promotion store write them with typed column updates.
/// </summary>
internal static class ServerOwnedColumns
{
    private static readonly Dictionary<Type, string[]> ByEntity = new()
    {
        [typeof(User)] =
        [
            nameof(User.SessionGeneration),
            nameof(User.AccessToken),
            nameof(User.AccessTokenCreatedAt),
            nameof(User.AccessTokenLastUsedAt),
        ],
    };

    internal static string[] For(Type entity) => ByEntity.GetValueOrDefault(entity, []);
}
