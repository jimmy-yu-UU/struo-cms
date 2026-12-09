using Struo.Infrastructure.Identity;

namespace Struo.Infrastructure.Query;

/// <summary>
/// Columns that only a dedicated store writes. The item repository leaves them out of every entity update, so
/// a save of a copy read earlier cannot write an older value back over a change made in between.
/// </summary>
internal static class ServerOwnedColumns
{
    private static readonly Dictionary<Type, string[]> ByEntity = new()
    {
        [typeof(User)] = [nameof(User.SessionGeneration)],
    };

    internal static string[] For(Type entity) => ByEntity.GetValueOrDefault(entity, []);
}
