using Struo.Application.Query;
using Struo.Application.Query.Write;
using Struo.Domain.Query;

namespace Struo.Tests.Support;

/// <summary>
/// Forwards to a real <see cref="IItemRepository"/> and counts the batched follow-up queries
/// the deep expander issues (<see cref="QueryWhereInAsync"/> + <see cref="QueryEntityWhereInAsync"/>).
/// For asserting the N+1 batching invariant.
/// </summary>
public sealed class CountingItemRepository(IItemRepository inner) : IItemRepository
{
    private int _whereInCalls;
    public int WhereInCalls => _whereInCalls;
    private int _rootReads;

    /// <summary>Translation-sidecar loads (<see cref="LoadTranslationsAsync"/>) since the last reset.</summary>
    public int TranslationLoads => _translationLoads;
    private int _translationLoads;

    // Root-row reads (QueryAsync and GetByIdAsync); WhereIn expansion lookups are counted apart.
    public int RootReads => _rootReads;
    public void ResetCount() { _whereInCalls = 0; _rootReads = 0; _translationLoads = 0; _lockedReads.Clear(); }

    private readonly System.Collections.Concurrent.ConcurrentQueue<(string Collection, string Id)> _lockedReads = [];

    /// <summary>Every locking read, in order, as (collection, id).</summary>
    public IReadOnlyList<(string Collection, string Id)> LockedReads => [.. _lockedReads];

    public Task<IReadOnlyList<object>> QueryWhereInAsync(
        string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default)
    {
        System.Threading.Interlocked.Increment(ref _whereInCalls);
        return inner.QueryWhereInAsync(collection, property, values, ct);
    }

    public Task<IReadOnlyList<object>> QueryEntityWhereInAsync(
        Type entityType, string propertyName, IReadOnlyList<object> values,
        int? maxRows = null, CancellationToken ct = default)
    {
        System.Threading.Interlocked.Increment(ref _whereInCalls);
        return inner.QueryEntityWhereInAsync(entityType, propertyName, values, maxRows, ct);
    }

    public Task<IReadOnlyList<object>> QueryWhereInFilteredAsync(
        string collection, string property, IReadOnlyList<object> values,
        FilterNode? extraFilter, string? queryLocale, int? maxRows = null, CancellationToken ct = default)
    {
        System.Threading.Interlocked.Increment(ref _whereInCalls);
        return inner.QueryWhereInFilteredAsync(collection, property, values, extraFilter, queryLocale, maxRows, ct);
    }

    public Task<IReadOnlyList<object>?> QueryWhereInWindowAsync(
        WhereInWindowRequest request, CancellationToken ct = default)
    {
        System.Threading.Interlocked.Increment(ref _whereInCalls);
        return inner.QueryWhereInWindowAsync(request, ct);
    }

    // Delegate every other member straight through (no counting).
    public Task<QueryResult> QueryAsync(
        string collection, QueryModel query, IReadOnlyList<string> searchableFields,
        string? queryLocale = null, DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default)
    {
        System.Threading.Interlocked.Increment(ref _rootReads);
        return inner.QueryAsync(collection, query, searchableFields, queryLocale, deleted, ct);
    }

    public Task<object?> GetByIdAsync(string collection, string id,
        DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default)
    {
        System.Threading.Interlocked.Increment(ref _rootReads);
        return inner.GetByIdAsync(collection, id, deleted, ct);
    }

    public Task<object?> GetByIdLockedAsync(string collection, string id,
        DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default)
    {
        System.Threading.Interlocked.Increment(ref _rootReads);
        _lockedReads.Enqueue((collection, id));
        return inner.GetByIdLockedAsync(collection, id, deleted, ct);
    }

    public Task<object> CreateAsync(string collection, object entity, CancellationToken ct = default) =>
        inner.CreateAsync(collection, entity, ct);

    public Task<object?> UpdateAsync(string collection, string id, object entity, CancellationToken ct = default) =>
        inner.UpdateAsync(collection, id, entity, ct);

    public Task<bool> DeleteAsync(string collection, string id, CancellationToken ct = default) =>
        inner.DeleteAsync(collection, id, ct);

    public Task<bool> SoftDeleteAsync(string collection, string id, DateTime deletedAt, Guid? deletedBy, CancellationToken ct = default) =>
        inner.SoftDeleteAsync(collection, id, deletedAt, deletedBy, ct);

    public Task<bool> RestoreAsync(string collection, string id, CancellationToken ct = default) =>
        inner.RestoreAsync(collection, id, ct);

    public Task InTransactionAsync(Func<Task> body, CancellationToken ct = default) =>
        inner.InTransactionAsync(body, ct);

    public Task<T> InTransactionAsync<T>(Func<Task<T>> body, CancellationToken ct = default) =>
        inner.InTransactionAsync(body, ct);

    public Task SyncManyToManyAsync(
        Type junctionType, string parentFkProperty, string targetFkProperty, string? sortProperty,
        object parentId, IReadOnlyList<JunctionLink> links, CancellationToken ct = default) =>
        inner.SyncManyToManyAsync(junctionType, parentFkProperty, targetFkProperty, sortProperty, parentId, links, ct);

    public Task<IReadOnlyList<object>> LoadTranslationsAsync(
        Type translationType, string fkProperty, string localeProperty,
        IReadOnlyList<object> parentIds, string? locale, CancellationToken ct = default)
    {
        System.Threading.Interlocked.Increment(ref _translationLoads);
        return inner.LoadTranslationsAsync(translationType, fkProperty, localeProperty, parentIds, locale, ct);
    }

    public Task InsertTranslationsAsync(
        Type translationType, string fkProperty, string localeProperty,
        IReadOnlyList<string> fieldProperties, object parentId,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> perLocale,
        CancellationToken ct = default) =>
        inner.InsertTranslationsAsync(translationType, fkProperty, localeProperty, fieldProperties, parentId, perLocale, ct);

    public Task SyncTranslationsAsync(TranslationSyncRequest request, CancellationToken ct = default) =>
        inner.SyncTranslationsAsync(request, ct);

    public Task SetForeignKeyNullAsync(
        string sourceCollection, string foreignKeyProperty, object typedId, CancellationToken ct = default) =>
        inner.SetForeignKeyNullAsync(sourceCollection, foreignKeyProperty, typedId, ct);

    public Task<int> CountTrashedWhereInAsync(
        string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default) =>
        inner.CountTrashedWhereInAsync(collection, property, values, ct);

    public Task SetForeignKeyNullForTrashedAsync(
        string sourceCollection, string foreignKeyProperty, object typedId, CancellationToken ct = default) =>
        inner.SetForeignKeyNullForTrashedAsync(sourceCollection, foreignKeyProperty, typedId, ct);

    public bool IsForeignKeyNullable(string collection, string property) =>
        inner.IsForeignKeyNullable(collection, property);

    public Task DeleteByPropertyAsync(Type entityType, string property, object value, CancellationToken ct = default) =>
        inner.DeleteByPropertyAsync(entityType, property, value, ct);

    public Task<IReadOnlyList<object>> QueryWhereInWithDeletedAsync(
        string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default) =>
        inner.QueryWhereInWithDeletedAsync(collection, property, values, ct);

    public Task<IReadOnlyList<object>> QueryColumnWhereInAsync(
        Type entityType, string filterProperty, IReadOnlyList<object> values, string selectProperty,
        CancellationToken ct = default) =>
        inner.QueryColumnWhereInAsync(entityType, filterProperty, values, selectProperty, ct);

    public Task<IReadOnlyList<object>> QueryColumnWhereInWithDeletedAsync(
        string collection, string property, IReadOnlyList<object> values, string selectProperty,
        CancellationToken ct = default) =>
        inner.QueryColumnWhereInWithDeletedAsync(collection, property, values, selectProperty, ct);
}
