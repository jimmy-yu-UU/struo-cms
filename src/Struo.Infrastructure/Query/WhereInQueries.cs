// src/Struo.Infrastructure/Query/WhereInQueries.cs
using System.Linq.Expressions;
using System.Reflection;
using SqlSugar;
using Struo.Application.Metadata;
using Struo.Domain.Auditing;
using Struo.Domain.Query;

namespace Struo.Infrastructure.Query;

/// <summary>
/// The batched "column IN (values)" reads. A value list longer than one chunk is split into chunks, one
/// statement each, so no statement carries more IN-list expressions than the smallest backend accepts
/// (Oracle: 1000). A row cap is global: the chunks share it and no further chunk is read once it is met.
/// The windowed single-parent fetch (<see cref="WhereInWindowQueries"/>) sorts and pages across the whole
/// set in SQL, so it takes one IN list and is not chunked.
/// </summary>
internal sealed class WhereInQueries(
    ISqlSugarClient db, IEntityRegistry registry, FilterTranslator filters, int chunkSize = WhereInQueries.DefaultChunkSize)
{
    public const int DefaultChunkSize = 900;

    private static readonly GenericDispatcher<Func<WhereInQueries, List<IConditionalModel>, int?, CancellationToken, Task<IReadOnlyList<object>>>> WhereInFilteredDispatcher =
        new(typeof(WhereInQueries), nameof(WhereInFilteredGenericAsync), [typeof(List<IConditionalModel>), typeof(int?), typeof(CancellationToken)]);

    private static readonly GenericDispatcher<Func<WhereInQueries, List<IConditionalModel>, CancellationToken, Task<IReadOnlyList<object>>>> WhereInWithDeletedDispatcher =
        new(typeof(WhereInQueries), nameof(WhereInWithDeletedGenericAsync), [typeof(List<IConditionalModel>), typeof(CancellationToken)]);

    private static readonly GenericDispatcher<Func<WhereInQueries, List<IConditionalModel>, CancellationToken, Task<int>>> CountTrashedDispatcher =
        new(typeof(WhereInQueries), nameof(CountTrashedGenericAsync), [typeof(List<IConditionalModel>), typeof(CancellationToken)]);

    private static readonly BiGenericDispatcher<Func<WhereInQueries, List<IConditionalModel>, DeletedFilter, string, CancellationToken, Task<IReadOnlyList<object>>>> ColumnDispatcher =
        new(typeof(WhereInQueries), nameof(ColumnGenericAsync),
            [typeof(List<IConditionalModel>), typeof(DeletedFilter), typeof(string), typeof(CancellationToken)]);

    public Task<IReadOnlyList<object>> QueryWhereInAsync(
        string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default)
    {
        var d = RepositoryHelpers.Descriptor(registry, collection);
        var clrProperty = ClrPropertyOf(d, property);
        return QueryEntityWhereInAsync(d.EntityType, clrProperty, values, ct: ct);
    }

    public async Task<IReadOnlyList<object>> QueryEntityWhereInAsync(
        Type entityType, string propertyName, IReadOnlyList<object> values,
        int? maxRows = null, CancellationToken ct = default)
    {
        // Empty value set -> never emit an "IN ()"; return empty.
        if (values.Count == 0) return [];

        // The typed In primitive (not Equal, which binds FieldValue as text and fails as
        // "bigint = text" 42883 on PostgreSQL); the values are checked against the column's CLR type.
        var target = TargetOf(db, entityType, propertyName);
        return await ChunkedAsync(values, maxRows, (chunk, cap) =>
        {
            var conditionals = new List<IConditionalModel> { InCondition(target, chunk) };
            return WhereInFilteredDispatcher.For(entityType)(this, conditionals, cap, ct);
        }, PrimaryKeyOf(entityType));
    }

    // Reads `values` in chunks of at most chunkSize and concatenates the rows. A non-null cap bounds the
    // rows of the whole call, and reading stops once it is met. A list that fits one chunk is passed on as
    // it is. A longer one is de-duplicated first, and when `rowKey` is given a row whose key an earlier
    // chunk already returned is dropped: on a case-insensitive collation two values that differ only by
    // case match one row from two chunks. With a `rowKey` every chunk is asked for the full cap, since some
    // of what it returns may be dropped, and the result is trimmed to the cap; without one a chunk is asked
    // only for what is left of the cap.
    internal async Task<IReadOnlyList<object>> ChunkedAsync(
        IReadOnlyList<object> values, int? maxRows,
        Func<IReadOnlyList<object>, int?, Task<IReadOnlyList<object>>> fetch,
        Func<object, object>? rowKey = null)
    {
        if (values.Count <= chunkSize) return await fetch(values, maxRows);

        var rows = new List<object>();
        var seen = new HashSet<object>();
        foreach (var chunk in values.Distinct().Chunk(chunkSize))
        {
            if (maxRows is { } cap && rows.Count >= cap) break;
            int? ask = rowKey is null && maxRows is { } limit ? limit - rows.Count : maxRows;
            var fetched = await fetch(chunk, ask);
            rows.AddRange(rowKey is null ? fetched : fetched.Where(row => seen.Add(rowKey(row))));
        }
        if (maxRows is { } max && rows.Count > max) rows.RemoveRange(max, rows.Count - max);
        return rows;
    }

    // The primary key of a row of `entityType`, as one comparable value; null when the type has no key.
    private Func<object, object>? PrimaryKeyOf(Type entityType)
    {
        var keys = db.EntityMaintenance.GetEntityInfo(entityType).Columns
            .Where(c => c.IsPrimarykey && !c.IsIgnore)
            .Select(c => entityType.GetProperty(c.PropertyName)!).ToArray();
        return keys.Length switch
        {
            0 => null,
            1 => row => keys[0].GetValue(row)!,
            _ => row => string.Join('\u001F', keys.Select(k => k.GetValue(row))),
        };
    }

    // Typed Take; SqlSugar emits the backend's own row-limit form (LIMIT / TOP / FETCH FIRST).
    private static ISugarQueryable<T> Capped<T>(ISugarQueryable<T> query, int? maxRows) =>
        maxRows is { } n ? query.Take(n) : query;

    // The collection's descriptor and the column of one of its fields (a camelCase field name,
    // falling back to the raw name, e.g. "id") with the CLR type values are checked against.
    internal static (EntityDescriptor Descriptor, ValueTarget Target) ResolveColumn(
        ISqlSugarClient db, IEntityRegistry registry, string collection, string property)
    {
        var d = RepositoryHelpers.Descriptor(registry, collection);
        return (d, TargetOf(db, d.EntityType, ClrPropertyOf(d, property)));
    }

    // A camelCase field name maps to its CLR property; the wire name "id" is the declared primary key,
    // whatever its property is called; any other name is taken as a CLR property name.
    private static string ClrPropertyOf(EntityDescriptor d, string property)
    {
        if (string.Equals(property, "id", StringComparison.OrdinalIgnoreCase))
            return d.IdProperty;
        return d.FieldToProperty.TryGetValue(property, out var p) ? p : property;
    }

    internal static ValueTarget TargetOf(ISqlSugarClient db, Type entityType, string clrProperty)
    {
        var info = entityType.GetProperty(clrProperty, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
            ?? throw new InvalidOperationException($"'{entityType.Name}' has no property '{clrProperty}'.");
        return ValueTarget.Of(db, entityType, info);
    }

    // `column IN (values)`; shared by the filtered and the windowed fetch. Every value must already be of
    // the column's CLR type: callers pass ids read from the database or parsed to the key type.
    internal static IConditionalModel InCondition(ValueTarget target, IReadOnlyList<object> values) =>
        ValueConditions.BuildInternal(target, QueryOperator.In, values)!;

    public async Task<IReadOnlyList<object>> QueryWhereInFilteredAsync(
        string collection, string property, IReadOnlyList<object> values,
        FilterNode? extraFilter, string? queryLocale, int? maxRows = null, CancellationToken ct = default)
    {
        if (values.Count == 0) return [];
        var (d, target) = ResolveColumn(db, registry, collection, property);

        return await ChunkedAsync(values, maxRows, (chunk, cap) =>
        {
            var conditionals = new List<IConditionalModel> { InCondition(target, chunk) };
            // AND the extra filter — relation paths/predicates and translatable leaves are pushed down as
            // subqueries by FilterTranslator. SqlSugar ANDs consecutive IConditionalModel entries. It is
            // translated once per chunk: SqlSugar may rewrite a condition while it renders it.
            if (extraFilter is not null)
                conditionals.AddRange(filters.Translate(collection, extraFilter, null, null, [], queryLocale));
            ParameterNames.EnsureDistinct(db, () => d.EntityType, conditionals);
            return WhereInFilteredDispatcher.For(d.EntityType)(this, conditionals, cap, ct);
        }, PrimaryKeyOf(d.EntityType));
    }

    private async Task<IReadOnlyList<object>> WhereInFilteredGenericAsync<T>(
        List<IConditionalModel> conditionals, int? maxRows, CancellationToken ct) where T : class, new()
    {
        var rows = await Capped(db.Queryable<T>().Where(conditionals), maxRows).ToListAsync(ct);
        return rows.Cast<object>().ToList();
    }

    // A typed COUNT over the trashed rows only; no entity is loaded. A collection without soft delete has
    // no trashed rows. A list longer than one chunk is counted chunk by chunk and the counts are added, so
    // the count is exact when the list fits one chunk or the collation tells every listed value apart; on
    // a case-insensitive collation, values that differ only by case and fall in different chunks count
    // their row once per chunk.
    public async Task<int> CountTrashedWhereInAsync(
        string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default)
    {
        if (values.Count == 0) return 0;
        var (d, target) = ResolveColumn(db, registry, collection, property);
        if (!typeof(ISoftDeletable).IsAssignableFrom(d.EntityType)) return 0;
        var total = 0;
        foreach (var chunk in DistinctChunks(values))
        {
            var conditionals = new List<IConditionalModel> { InCondition(target, chunk) };
            total += await CountTrashedDispatcher.For(d.EntityType)(this, conditionals, ct);
        }
        return total;
    }

    private async Task<int> CountTrashedGenericAsync<T>(List<IConditionalModel> conditionals, CancellationToken ct)
        where T : class, new() =>
        await DeletedScope.Root<T>(db, conditionals, DeletedFilter.Only).CountAsync(ct);

    public async Task<IReadOnlyList<object>> QueryWhereInWithDeletedAsync(
        string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default)
    {
        if (values.Count == 0) return [];
        var (d, target) = ResolveColumn(db, registry, collection, property);
        return await ChunkedAsync(values, null, (chunk, _) =>
        {
            var conditionals = new List<IConditionalModel> { InCondition(target, chunk) };
            return WhereInWithDeletedDispatcher.For(d.EntityType)(this, conditionals, ct);
        }, PrimaryKeyOf(d.EntityType));
    }

    private async Task<IReadOnlyList<object>> WhereInWithDeletedGenericAsync<T>(
        List<IConditionalModel> conditionals, CancellationToken ct) where T : class, new()
    {
        var q = db.Queryable<T>();
        if (typeof(ISoftDeletable).IsAssignableFrom(typeof(T)))
            q = q.ClearFilter<ISoftDeletable>();  // include trashed rows — Cascade must still find/recurse into them
        var rows = await q.Where(conditionals).ToListAsync(ct);
        return rows.Cast<object>().ToList();
    }

    // The same read over a collection's rows, trashed ones included.
    public Task<IReadOnlyList<object>> QueryColumnWhereInWithDeletedAsync(
        string collection, string property, IReadOnlyList<object> values, string selectProperty,
        CancellationToken ct = default)
    {
        var d = RepositoryHelpers.Descriptor(registry, collection);
        var clrProperty = d.FieldToProperty.TryGetValue(property, out var p) ? p : property;
        return QueryColumnWhereInAsync(d.EntityType, clrProperty, values, selectProperty, DeletedFilter.With, ct);
    }

    // The values of one column of the rows whose filter column is in `values`; one column is selected and
    // no entity is loaded. A list longer than one chunk returns each value once (typed equality), so a row
    // matched from two chunks does not repeat its value.
    public async Task<IReadOnlyList<object>> QueryColumnWhereInAsync(
        Type entityType, string filterProperty, IReadOnlyList<object> values, string selectProperty,
        DeletedFilter deleted, CancellationToken ct)
    {
        if (values.Count == 0) return [];
        var target = TargetOf(db, entityType, filterProperty);
        var selectType = ColumnSelectorFactory.PropertyType(entityType, selectProperty);
        return await ChunkedAsync(values, null, (chunk, _) =>
        {
            var conditionals = new List<IConditionalModel> { InCondition(target, chunk) };
            return ColumnDispatcher.For(entityType, selectType)(this, conditionals, deleted, selectProperty, ct);
        }, value => value);
    }

    private async Task<IReadOnlyList<object>> ColumnGenericAsync<T, TValue>(
        List<IConditionalModel> conditionals, DeletedFilter deleted, string selectProperty, CancellationToken ct)
        where T : class, new()
    {
        var projection = (Expression<Func<T, TValue>>)ColumnSelectorFactory.TypedSelector(typeof(T), selectProperty);
        var rows = await DeletedScope.Root<T>(db, conditionals, deleted).Select(projection).ToListAsync(ct);
        return rows.Where(v => v is not null).Select(v => (object)v!).ToList();
    }

    private IEnumerable<IReadOnlyList<object>> DistinctChunks(IReadOnlyList<object> values) =>
        values.Count <= chunkSize ? [values] : values.Distinct().Chunk(chunkSize);
}
