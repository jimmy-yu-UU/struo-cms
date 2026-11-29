// src/Struo.Application/Query/IItemUseCases.cs
using System.Text.Json;
using Struo.Application.Revisions;
using Struo.Domain.Query;

namespace Struo.Application.Query;

/// <summary>
/// The item read/write use-case surface the Api layer depends on: REST controllers inject it, and
/// GraphQL reaches it through <c>IGraphQlDataSource</c>. Nothing in the Api layer names the concrete
/// service, so a replacement registered for this interface serves both. The shipped implementation is
/// <see cref="ItemService"/>. An implementation must require delete permission whenever
/// <see cref="QueryAsync"/> or <see cref="GetAsync"/> is given a <see cref="DeletedFilter"/> other than
/// <see cref="DeletedFilter.Exclude"/>. The write methods return the full projection of the item;
/// <see cref="WriteResponse"/> narrows it to the id and the version for a caller who cannot read the collection, and
/// the REST controller and the GraphQL mutations apply it to what they send.
/// </summary>
public interface IItemUseCases
{
    /// <summary>Reads a page of projected items for a collection. Requires read permission, and delete
    /// permission as well when <paramref name="deleted"/> is not <see cref="DeletedFilter.Exclude"/>.</summary>
    Task<PagedResult> QueryAsync(
        string collection, QueryModel raw, string? locale = null,
        DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default);

    /// <summary>Reads a single projected item by id, optionally expanding <paramref name="deep"/>
    /// relations. Requires read permission, and delete permission as well when <paramref name="deleted"/> is
    /// not <see cref="DeletedFilter.Exclude"/>. Null for an unknown id (→ 404).</summary>
    Task<IReadOnlyDictionary<string, object?>?> GetAsync(
        string collection, string id, DeepSpec? deep = null, string? locale = null,
        DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default);

    /// <summary>Creates an item (parent row + M2M junctions + translation sidecars committed
    /// atomically). Requires write permission.</summary>
    Task<IReadOnlyDictionary<string, object?>> CreateAsync(string collection, JsonElement body, CancellationToken ct = default);

    /// <summary>Merge-updates an item, overlaying only the fields the client actually sent, under
    /// optimistic-concurrency control. Requires write permission. Null for an unknown id (→ 404).</summary>
    Task<IReadOnlyDictionary<string, object?>?> UpdateAsync(string collection, string id, JsonElement body, CancellationToken ct = default);

    /// <summary>Deletes an item: soft-delete (trash) when the collection opts in and
    /// <paramref name="purge"/> is false, otherwise a permanent referential-integrity purge.
    /// Requires delete permission. Returns whether the row existed.</summary>
    Task<bool> DeleteAsync(string collection, string id, bool purge = false, CancellationToken ct = default);

    /// <summary>Restores a soft-deleted row and returns its re-read live projection. Requires delete
    /// permission. Null for an unknown id (→ 404); idempotent when already live.</summary>
    Task<IReadOnlyDictionary<string, object?>?> RestoreAsync(string collection, string id, CancellationToken ct = default);

    /// <summary>Newest-first revision metadata for an item. Requires read permission. Empty for a
    /// non-revisioned collection; null (→ 404) for an unknown item or a trashed item the caller lacks
    /// delete permission to see.</summary>
    Task<IReadOnlyList<RevisionInfo>?> ListRevisionsAsync(string collection, string id, CancellationToken ct = default);

    /// <summary>A single revision including its (hidden-field-redacted) snapshot. Requires read
    /// permission. Null for an unknown revision or a non-revisioned collection (→ 404).</summary>
    Task<RevisionRecord?> GetRevisionAsync(string collection, string id, long revisionNumber, CancellationToken ct = default);

    /// <summary>Reverts an item to a past revision by re-applying its snapshot as a normal update
    /// (append-only). Requires write permission. Null for an unknown revision/item (→ 404). A non-null
    /// <paramref name="expectedVersion"/> must equal the item's current version, otherwise the call fails with
    /// a version conflict (→ 409).</summary>
    Task<IReadOnlyDictionary<string, object?>?> RevertAsync(string collection, string id, long revisionNumber, long? expectedVersion = null, CancellationToken ct = default);
}
