// src/Struo.Api/GraphQl/ReducedItem.cs
using System.Collections;
using Struo.Application.Query;
using Struo.Application.Security;

namespace Struo.Api.GraphQl;

/// <summary>
/// The node a write mutation answers a caller who cannot read the collection: it holds the id and the
/// version only (<see cref="WriteResponse.Identity"/>). Every other field resolves to null, a list field
/// included, and no resolver queries for it. A resolver that would otherwise answer an empty list for a
/// parent without the key asks <see cref="Is"/> first.
/// Why: docs/ai/decisions/a-write-response-needs-read-on-the-collection.md
/// </summary>
internal sealed class ReducedItem(IReadOnlyDictionary<string, object?> identity) : IReadOnlyDictionary<string, object?>
{
    /// <summary>True when <paramref name="parent"/> is the node of a write answered without read access.</summary>
    internal static bool Is(object? parent) => parent is ReducedItem;

    /// <summary>
    /// <paramref name="written"/> itself when the caller can read <paramref name="collection"/>, otherwise
    /// the reduced node of its id and version.
    /// </summary>
    internal static IReadOnlyDictionary<string, object?> ForCaller(
        IPermissionService permissions, string collection, IReadOnlyDictionary<string, object?> written) =>
        permissions.CanRead(collection) ? written : Of(written);

    /// <summary>The reduced node of <paramref name="written"/>: its id and version.</summary>
    internal static ReducedItem Of(IReadOnlyDictionary<string, object?> written) => new(WriteResponse.Identity(written));

    public object? this[string key] => identity[key];

    public IEnumerable<string> Keys => identity.Keys;

    public IEnumerable<object?> Values => identity.Values;

    public int Count => identity.Count;

    public bool ContainsKey(string key) => identity.ContainsKey(key);

    public bool TryGetValue(string key, out object? value) => identity.TryGetValue(key, out value);

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => identity.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
