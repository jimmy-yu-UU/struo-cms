// src/Struo.Infrastructure/Query/RelationExpander.cs
using Struo.Application.Configuration;
using Struo.Application.Query;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Query;
using Struo.Infrastructure.Metadata;

namespace Struo.Infrastructure.Query;

/// <summary>
/// Expands <c>deep</c> relations for a page of already-fetched parent entities using
/// batched follow-up queries (stitching) — one query per relation per page, so it is
/// N+1-safe. Deliberately does NOT use SqlSugar <c>.Includes()</c>; relation rows are
/// projected through <see cref="EntityAccessors.ProjectTarget"/> so target rows
/// honour the same metadata projection (field whitelist, hidden/readable rules) as
/// top-level rows.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>M2O: collect parent FK values, query target where id IN, map FK -> target.</item>
/// <item>O2M: query target where reverseFk IN parentIds, group by reverseFk.</item>
/// <item>M2M: query junction where parentFk IN parentIds, collect targetIds, query
///   target where id IN, group per parent ordered by the junction sort column.</item>
/// </list>
/// </remarks>
public sealed class RelationExpander(
    IItemRepository repository, RelationshipGraph graph, StruoQueryOptions options)
    : IRelationExpander
{
    // The per-call context ExpandAsync threads through its relation expansion, bundled so
    // ExpandManyToManyAsync (and any future per-relation helper) takes one value instead of five
    // separate parameters. Built once per ExpandAsync call.
    private readonly record struct ExpandContext(
        Func<string, object, IReadOnlyList<string>?, IReadOnlyDictionary<string, object?>> ProjectTarget,
        Func<object, object> ParentId,
        Func<object, string, object?> ReadProp,
        string? Locale,
        Func<string, bool>? CanReadJunction);

    /// <summary>
    /// Builds, per parent id, a map of <c>relationName -&gt; (object?|list)</c> of projected
    /// target rows for every relation named in <paramref name="deep"/>.
    /// </summary>
    /// <param name="accessors">
    /// The projection and entity-reading delegates; <see cref="EntityAccessors.ProjectTarget"/>
    /// reuses the item-service metadata projection for the target collection.
    /// </param>
    public async Task<Dictionary<object, Dictionary<string, object?>>> ExpandAsync(
        string collection, IReadOnlyList<object> parents, DeepSpec deep,
        EntityAccessors accessors,
        string? locale = null, Func<string, bool>? canReadJunction = null, CancellationToken ct = default)
    {
        // options.MaxLimit is consumed for the per-parent sort/limit/offset windowing (see
        // ApplyListArgs below, and FetchOneToManyAsync for the single-parent window run in SQL).
        // Guarded here so a null DI registration fails fast. Nested-filter push-down (O2M/M2M
        // target-side) goes straight through the FilterTranslator behind
        // IItemRepository.QueryWhereInFilteredAsync and QueryWhereInWindowAsync.
        ArgumentNullException.ThrowIfNull(options);

        var (projectTarget, parentId, readProp) = accessors;
        var ctx = new ExpandContext(projectTarget, parentId, readProp, locale, canReadJunction);
        var levelRows = new List<(string Collection, object Entity, Dictionary<string, object?> Dict)>();
        var result = new Dictionary<object, Dictionary<string, object?>>();
        foreach (var p in parents) result[parentId(p)] = new Dictionary<string, object?>();

        foreach (var (relName, spec) in deep.Relations)
        {
            var desc = graph.Descriptors(collection).FirstOrDefault(d =>
                           string.Equals(d.Meta.Name, relName, StringComparison.OrdinalIgnoreCase))
                       ?? throw new QueryException($"Unknown relation '{relName}' on '{collection}'.");
            var rel = desc.Meta;

            // (target entity, its projected mutable dict) pairs produced for this relation, so a
            // nested spec can recurse on the entities and merge sub-relations into the dicts.
            var expanded = new List<(object Entity, Dictionary<string, object?> Dict)>();

            switch (rel.Kind)
            {
                case RelationKind.ManyToOne:
                {
                    var fkValues = parents
                        .Select(p => readProp(p, rel.ForeignKey!))
                        .Where(v => v is not null)
                        .Distinct()
                        .ToList()!;
                    var targetId = graph.IdProperty(rel.TargetCollection);
                    var targets = await repository.QueryWhereInAsync(rel.TargetCollection, targetId, fkValues!, ct);
                    var byId = targets.ToDictionary(t => readProp(t, targetId)!, t => t);
                    foreach (var p in parents)
                    {
                        var fk = readProp(p, rel.ForeignKey!);
                        if (fk is not null && byId.TryGetValue(fk, out var tr))
                        {
                            var d = (Dictionary<string, object?>)projectTarget(rel.TargetCollection, tr, spec.Fields);
                            result[parentId(p)][relName] = d;
                            expanded.Add((tr, d));
                        }
                        else result[parentId(p)][relName] = null;
                    }
                    break;
                }
                case RelationKind.OneToMany:
                {
                    var ids = parents.Select(parentId).ToList();
                    TranslatableSortGuard.EnsureLocale(rel.TargetCollection, graph.Translation(rel.TargetCollection), spec.Sort, locale);
                    var (children, windowed) = await FetchOneToManyAsync(relName, desc, spec, ids, locale, ct);
                    var childId = graph.IdProperty(rel.TargetCollection);
                    var sortRead = windowed ? readProp : await SortReaderAsync(rel.TargetCollection, spec, children, readProp, locale, ct);
                    var grouped = children
                        .GroupBy(ch => readProp(ch, desc.ReverseForeignKeyProperty!)!)
                        .ToDictionary(g => g.Key, g => g.ToList());
                    foreach (var p in parents)
                    {
                        var pid = parentId(p);
                        var rows = new List<IReadOnlyDictionary<string, object?>>();
                        if (grouped.TryGetValue(pid, out var lst))
                            foreach (var ch in windowed ? lst : ApplyListArgs(lst, spec, sortRead, ch => readProp(ch, childId), tieBreakOnId: true))
                            {
                                var d = (Dictionary<string, object?>)projectTarget(rel.TargetCollection, ch, spec.Fields);
                                rows.Add(d);
                                expanded.Add((ch, d));
                            }
                        result[pid][relName] = rows;
                    }
                    break;
                }
                case RelationKind.ManyToMany:
                    expanded = await ExpandManyToManyAsync(desc, relName, spec, parents, ctx, result, ct);
                    break;
                default:
                    throw new QueryException($"Unsupported relation kind '{rel.Kind}' for '{relName}'.");
            }

            // Recurse ONCE per relation-node: expand the target's own relations over the DISTINCT
            // target entities (batched, breadth-first per level — N+1-safe), then merge each nested
            // relation value into the corresponding target dict by target id.
            if (spec.Deep is not null && expanded.Count > 0)
            {
                var distinct = expanded.Select(e => e.Entity).Distinct().ToList();
                var targetIdProperty = graph.IdProperty(rel.TargetCollection);
                var sub = await ExpandAsync(
                    rel.TargetCollection, distinct, spec.Deep,
                    accessors with { ParentId = e => readProp(e, targetIdProperty)! },
                    locale, canReadJunction, ct);
                foreach (var (entity, dict) in expanded)
                    if (sub.TryGetValue(readProp(entity, targetIdProperty)!, out var subMap))
                        foreach (var (k, v) in subMap) dict[k] = v;
            }

            levelRows.AddRange(expanded.Select(e => (rel.TargetCollection, e.Entity, e.Dict)));
        }

        await AttachTranslationsAsync(accessors, levelRows, ct);
        return result;
    }

    // One call per target collection for the rows this ExpandAsync call expanded; relations expanded
    // on the same parent rows share it, and a nested deep recurses into its own call.
    private static async Task AttachTranslationsAsync(
        EntityAccessors accessors,
        List<(string Collection, object Entity, Dictionary<string, object?> Dict)> levelRows,
        CancellationToken ct)
    {
        if (accessors.AttachTranslations is not { } attach) return;
        foreach (var byCollection in levelRows.GroupBy(r => r.Collection))
            await attach(
                byCollection.Key,
                byCollection.Select(r => r.Entity).ToList(),
                byCollection.Select(r => (IReadOnlyDictionary<string, object?>)r.Dict).ToList(),
                ct);
    }

    // Fetches the O2M children for the expanded parents. With exactly one parent and a nested limit
    // the nested filter, sort, offset and limit run in SQL and the row cap does not apply, because
    // only the requested window is read; Windowed is then true and the rows need no further
    // windowing. Every other shape fetches all matching rows, capped at MaxExpandRows, for the
    // in-memory per-parent window.
    private async Task<(IReadOnlyList<object> Rows, bool Windowed)> FetchOneToManyAsync(
        string relName, RelationDescriptor desc, DeepRelationSpec spec, List<object> ids,
        string? locale, CancellationToken ct)
    {
        var rel = desc.Meta;
        if (ids.Count == 1 && spec.Limit is > 0)
        {
            var window = await repository.QueryWhereInWindowAsync(
                new WhereInWindowRequest(
                    rel.TargetCollection, desc.ReverseForeignKeyProperty!, ids, spec.Filter,
                    spec.Sort ?? [], spec.Offset.GetValueOrDefault(),
                    Math.Min(spec.Limit.Value, options.MaxLimit), locale), ct);
            if (window is not null) return (window, true);
        }

        var rows = EnsureWithinCap(relName, await repository.QueryWhereInFilteredAsync(
            rel.TargetCollection, desc.ReverseForeignKeyProperty!, ids, spec.Filter, locale,
            options.MaxExpandRows + 1, ct), OneToManyCapHint);
        return (rows, false);
    }

    // A relation fetch is requested with MaxExpandRows + 1 rows, so one extra row proves the cap is
    // exceeded; the request fails rather than returning a truncated relation.
    private IReadOnlyList<object> EnsureWithinCap(string relName, IReadOnlyList<object> rows, string hint) =>
        rows.Count > options.MaxExpandRows
            ? throw new QueryException(
                $"Relation '{relName}' has more than {options.MaxExpandRows} rows to expand; {hint}")
            : rows;

    private const string OneToManyCapHint = "narrow the nested filter or expand fewer parent rows.";

    // A many-to-many fetch counts junction rows, which a nested filter on the targets does not reduce.
    private const string ManyToManyCapHint =
        "the count is junction rows linking this page's parents to their targets; a nested filter does not lower it, so request fewer parent rows.";

    // ManyToMany case of ExpandAsync's per-relation switch, extracted verbatim (same conditions,
    // order, and semantics) to keep ExpandAsync's cognitive complexity in check. Queries the
    // junction rows for this page's parents, resolves + filters the target rows, then for each
    // parent pairs its junction rows with their resolved targets (ordered by the junction sort
    // column, windowed by ApplyListArgs), attaching the junction payload dict when the caller may
    // read it. Populates <paramref name="result"/> in place and returns the (target entity,
    // projected dict) pairs for the caller's recursion step.
    private async Task<List<(object Entity, Dictionary<string, object?> Dict)>> ExpandManyToManyAsync(
        RelationDescriptor desc, string relName, DeepRelationSpec spec, IReadOnlyList<object> parents,
        ExpandContext ctx, Dictionary<object, Dictionary<string, object?>> result, CancellationToken ct)
    {
        var rel = desc.Meta;
        TranslatableSortGuard.EnsureLocale(rel.TargetCollection, graph.Translation(rel.TargetCollection), spec.Sort, ctx.Locale);
        var targetIdProperty = graph.IdProperty(rel.TargetCollection);
        var expanded = new List<(object Entity, Dictionary<string, object?> Dict)>();
        var ids = parents.Select(ctx.ParentId).ToList();
        var junctions = EnsureWithinCap(relName, await repository.QueryEntityWhereInAsync(
            desc.JunctionType!, desc.JunctionParentFk!, ids, options.MaxExpandRows + 1, ct), ManyToManyCapHint);
        var junctionsByParent = junctions.ToLookup(j => ctx.ReadProp(j, desc.JunctionParentFk!)!);
        var targetIds = junctions
            .Select(j => ctx.ReadProp(j, desc.JunctionTargetFk!)!)
            .Distinct()
            .ToList();
        var targets = (await repository.QueryWhereInFilteredAsync(
                rel.TargetCollection, targetIdProperty, targetIds, spec.Filter, ctx.Locale, ct: ct))
            .ToDictionary(t => ctx.ReadProp(t, targetIdProperty)!, t => t);
        var sortRead = await SortReaderAsync(rel.TargetCollection, spec, [.. targets.Values], ctx.ReadProp, ctx.Locale, ct);
        var includeJunction = desc.JunctionPayload is { Count: > 0 }
            && desc.JunctionCollection is not null
            && (ctx.CanReadJunction is null || ctx.CanReadJunction(desc.JunctionCollection));
        foreach (var p in parents)
        {
            var pid = ctx.ParentId(p);
            var rows = new List<IReadOnlyDictionary<string, object?>>();
            var linkedPairs = junctionsByParent[pid]
                .OrderBy(j => JunctionSortKey(desc.JunctionSort, ctx.ReadProp, j))
                .Select(j => (Junction: j, TargetId: ctx.ReadProp(j, desc.JunctionTargetFk!)!))
                .Where(jt => targets.ContainsKey(jt.TargetId))
                .Select(jt => (jt.Junction, Target: targets[jt.TargetId]))
                .ToList();
            foreach (var pair in ApplyListArgs(
                         linkedPairs, spec, (jt, field) => sortRead(jt.Target, field), jt => ctx.ReadProp(jt.Target, targetIdProperty), tieBreakOnId: false))
            {
                var d = (Dictionary<string, object?>)ctx.ProjectTarget(rel.TargetCollection, pair.Target, spec.Fields);
                if (includeJunction)
                    d["_junction"] = BuildJunctionPayload(desc, ctx.ReadProp, pair.Junction);
                rows.Add(d);
                expanded.Add((pair.Target, d));
            }
            result[pid][relName] = rows;
        }
        return expanded;
    }

    // Projects a junction row's non-hidden payload fields into the "_junction" dict attached to a
    // ManyToMany target row (see the ExpandAsync M2M case above), keyed by f.Name (the camelCase API
    // field name), not the junction's CLR property name.
    private static Dictionary<string, object?> BuildJunctionPayload(
        RelationDescriptor desc, Func<object, string, object?> readProp, object junction)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var f in desc.JunctionPayload!)
            if (!f.Hidden) payload[f.Name] = readProp(junction, f.Property);
        return payload;
    }

    /// <summary>
    /// Applies the nested-list <c>sort</c> (own-field, multi-key, asc/desc) then <c>offset</c>/<c>limit</c>
    /// to a single parent's group of target entities, in memory. When <c>Sort</c> is null the caller's
    /// existing order is preserved (O2M: fetch order; M2M: junction order). An omitted <c>Limit</c>
    /// returns all rows for backward compatibility; an explicit <c>Limit</c> is clamped to
    /// <c>options.MaxLimit</c>. This is the per-parent windowing that keeps the batched fetch N+1-safe.
    /// Instance method: reads <c>options.MaxLimit</c> off the injected <see cref="StruoQueryOptions"/>.
    /// </summary>
    private IEnumerable<T> ApplyListArgs<T>(
        List<T> entities, DeepRelationSpec spec, Func<T, string, object?> readField, Func<T, object?> readId,
        bool tieBreakOnId)
    {
        IEnumerable<T> seq = entities;

        if (spec.Sort is { Count: > 0 } sorts)
        {
            IOrderedEnumerable<T>? ordered = null;
            foreach (var s in sorts)
                ordered = ApplySortKey(seq, ordered, s, IsIdField(s.Field) ? readId : e => readField(e, s.Field));
            // A one-to-many list breaks ties ascending by id, as the SQL window does; a many-to-many list
            // keeps the junction order the editor arranged.
            if (tieBreakOnId && !sorts.Any(s => IsIdField(s.Field)))
                ordered = ordered!.ThenBy(readId, RelationSortComparer.Instance);
            seq = ordered!;
        }

        var offset = spec.Offset.GetValueOrDefault();
        if (offset > 0) seq = seq.Skip(offset);
        if (spec.Limit is > 0) seq = seq.Take(Math.Min(spec.Limit.Value, options.MaxLimit));
        return seq;
    }

    // The wire name of the primary key; the entity property it reads is the declared one.
    private static bool IsIdField(string field) => string.Equals(field, "id", StringComparison.OrdinalIgnoreCase);

    // The reader of the sort keys for one relation's candidate rows: a translatable key reads the sidecar
    // value at the query locale (null when the row has no translation there), loaded for all candidates
    // in one query; every other key reads the entity.
    private async Task<Func<object, string, object?>> SortReaderAsync(
        string target, DeepRelationSpec spec, IReadOnlyList<object> candidates,
        Func<object, string, object?> readProp, string? locale, CancellationToken ct)
    {
        var translation = graph.Translation(target);
        if (locale is null || candidates.Count == 0 || !TranslatableSortGuard.SortsTranslatable(translation, spec.Sort))
            return readProp;

        var idProperty = graph.IdProperty(target);
        var ids = candidates.Select(c => readProp(c, idProperty)).Where(v => v is not null).Distinct().Select(v => v!).ToList();
        var rows = await repository.LoadTranslationsAsync(
            translation!.TranslationEntityType, translation.ForeignKeyProperty, translation.LocaleProperty, ids, locale, ct);
        var byParent = rows
            .GroupBy(r => readProp(r, translation.ForeignKeyProperty)!.ToString()!)
            .ToDictionary(g => g.Key, g => g.First());
        return (entity, field) =>
        {
            if (!TranslatableSortGuard.IsTranslatable(translation, field)) return readProp(entity, field);
            return byParent.TryGetValue(readProp(entity, idProperty)!.ToString()!, out var row) ? readProp(row, field) : null;
        };
    }

    // One step of ApplyListArgs multi-key sort ladder, extracted verbatim (same comparer, same
    // null handling, same stable-sort semantics) to keep ApplyListArgs cognitive complexity in
    // check. The first key starts the ordering via OrderBy/OrderByDescending; every subsequent
    // key refines it via ThenBy/ThenByDescending without disturbing the earlier keys ordering.
    private static IOrderedEnumerable<T> ApplySortKey<T>(
        IEnumerable<T> seq, IOrderedEnumerable<T>? ordered, SortField s, Func<T, object?> key) =>
        ordered is null
            ? (s.Descending
                ? seq.OrderByDescending(key, RelationSortComparer.Instance)
                : seq.OrderBy(key, RelationSortComparer.Instance))
            : (s.Descending
                ? ordered.ThenByDescending(key, RelationSortComparer.Instance)
                : ordered.ThenBy(key, RelationSortComparer.Instance));

    /// <summary>
    /// Null-safe comparer for boxed own-field values (nulls sort first). Values on the same field
    /// share a CLR type, so <see cref="IComparable"/> ordering is well-defined; a non-comparable
    /// value degrades to equal (stable order preserved).
    /// </summary>
    private sealed class RelationSortComparer : IComparer<object?>
    {
        public static readonly RelationSortComparer Instance = new();
        public int Compare(object? x, object? y)
        {
            if (x is null && y is null) return 0;
            if (x is null) return -1;
            if (y is null) return 1;
            return x is IComparable c ? c.CompareTo(y) : 0;
        }
    }

    /// <summary>
    /// Computes a stable, total-ordering sort key for a junction row. When no sort column is
    /// configured (or the value is null/non-numeric) it falls back to 0 so ordering degrades
    /// gracefully to insertion order instead of throwing.
    /// </summary>
    private static int JunctionSortKey(
        string? sortProperty, Func<object, string, object?> readProp, object junction)
    {
        if (sortProperty is null) return 0;
        var value = readProp(junction, sortProperty);
        return value switch
        {
            null => 0,
            int i => i,
            long l => (int)l,
            IConvertible conv => SafeToInt(conv),
            _ => 0
        };
    }

    private static int SafeToInt(IConvertible value)
    {
        try { return value.ToInt32(System.Globalization.CultureInfo.InvariantCulture); }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }
}
