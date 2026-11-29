// src/Struo.Application/Query/WriteResponse.cs
using Struo.Application.Security;

namespace Struo.Application.Query;

/// <summary>
/// Decides what the response of an item write carries. A write needs only the write (or delete) grant,
/// so its result is the item's content only for a caller who can also read the collection; any other
/// caller gets the id and the version. The write itself, its revision and its change notification
/// always see the full item: this applies to what is returned to the caller, not to what
/// <see cref="IItemUseCases"/> hands to its consumers.
/// Why: docs/ai/decisions/a-write-response-needs-read-on-the-collection.md
/// </summary>
public static class WriteResponse
{
    private static readonly string[] IdentityKeys = ["id", "version"];

    /// <summary>
    /// <paramref name="written"/> itself when the caller can read <paramref name="collection"/>, otherwise
    /// a new dictionary holding only its <c>id</c> and <c>version</c> (an entity without a version has no
    /// <c>version</c> key, so only the id).
    /// </summary>
    public static IReadOnlyDictionary<string, object?> ForCaller(
        IPermissionService permissions, string collection, IReadOnlyDictionary<string, object?> written) =>
        permissions.CanRead(collection) ? written : Identity(written);

    /// <summary>
    /// A new dictionary holding only the <c>id</c> and the <c>version</c> of <paramref name="written"/>: what a
    /// caller who cannot read the collection is answered.
    /// </summary>
    public static IReadOnlyDictionary<string, object?> Identity(IReadOnlyDictionary<string, object?> written) =>
        IdentityKeys.Where(written.ContainsKey).ToDictionary(key => key, key => written[key]);
}
