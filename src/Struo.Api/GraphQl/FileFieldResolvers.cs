// src/Struo.Api/GraphQl/FileFieldResolvers.cs
using System.Collections;
using GreenDonut;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using HotChocolate.Types.Descriptors;
using HotChocolate.Types.Descriptors.Configurations;
using Struo.Application.Configuration;
using Struo.Application.Files;
using Struo.Application.Metadata;
using Struo.Domain.Query;

namespace Struo.Api.GraphQl;

/// <summary>
/// Resolves the synthetic <c>heroImage: File</c> / <c>galleryFiles: [File!]</c> fields
/// added next to a scalar Image/File id column or a Files id-list column. Every file id requested
/// across ALL sibling nodes in one GraphQL request is batched into a SINGLE
/// <see cref="IGraphQlDataSource.QueryAsync"/>("file", id _in keys) call via <see cref="FileByIdDataLoader"/>
/// — the N+1 regression this task closes. A missing/deleted id resolves to null.
/// </summary>
internal static class FileFieldResolvers
{
    // "<name>Id" (Image/File) -> "<name>": File, resolved by id via DataLoader.
    internal static ObjectFieldConfiguration ScalarFileField(string idFieldName)
    {
        var name = idFieldName.EndsWith("Id", StringComparison.Ordinal) ? idFieldName[..^2] : idFieldName + "File";
        return new ObjectFieldConfiguration(name, null, TypeReference.Parse("File"),
            resolver: ctx => ResolveScalar(ctx, idFieldName));
    }

    // "<name>" (Files) -> "<name>Files": [File!], resolved batched.
    internal static ObjectFieldConfiguration ListFileField(string listFieldName)
        => new(listFieldName + "Files", null, TypeReference.Parse("[File!]"),
            resolver: ctx => ResolveList(ctx, listFieldName));

    private static async ValueTask<object?> ResolveScalar(IResolverContext ctx, string idFieldName)
    {
        var raw = ctx.Parent<IReadOnlyDictionary<string, object?>>().GetValueOrDefault(idFieldName);
        var id = ToGuid(raw);
        if (id is null) return null;
        return await ctx.DataLoader<FileByIdDataLoader>().LoadAsync(KeyOf(ctx, id.Value), ctx.RequestAborted);
    }

    private static async ValueTask<object?> ResolveList(IResolverContext ctx, string listFieldName)
    {
        var parent = ctx.Parent<IReadOnlyDictionary<string, object?>>();
        if (ReducedItem.Is(parent)) return null;

        var raw = parent.GetValueOrDefault(listFieldName);
        if (raw is not IEnumerable seq) return Array.Empty<object>();

        var ids = seq.Cast<object?>().Select(ToGuid).Where(g => g is not null).Select(g => g!.Value).ToArray();
        if (ids.Length == 0) return Array.Empty<object>();

        var loaded = await ctx.DataLoader<FileByIdDataLoader>().LoadAsync(ids.Select(id => KeyOf(ctx, id)).ToArray(), ctx.RequestAborted);
        return loaded.Where(x => x is not null).Cast<object>().ToList(); // preserve order, drop missing
    }

    // A file is loaded in the shape the field asks for: the locale of the collection field above it and the
    // relations of the file the selection names, as the top-level files query resolves them.
    private static FileLoadKey KeyOf(IResolverContext ctx, Guid id)
    {
        var locale = ctx.ScopedContextData.TryGetValue(CollectionResolvers.LocaleScopeKey, out var scoped) ? scoped as string : null;
        var deep = CollectionResolvers.SelectionDeepSpec(ctx, FileCollection.Name, ctx.Service<IMetadataProvider>(), elementIsDirect: true);
        return new FileLoadKey(id, locale, deep);
    }

    private static Guid? ToGuid(object? v) => v switch
    {
        Guid g => g == Guid.Empty ? null : g,
        string s when Guid.TryParse(s, out var g) => g == Guid.Empty ? null : g,
        _ => null,
    };

    /// <summary>
    /// Manual GreenDonut <see cref="BatchDataLoader{TKey,TValue}"/> — constructed ad-hoc per request
    /// by HotChocolate (<c>ctx.DataLoader&lt;T&gt;()</c>); no DI registration is required for a
    /// manually-written subclass (verified against HotChocolate/GreenDonut 16.4.0; not re-verified
    /// against the currently pinned 16.6.0 — the inline registration-free
    /// <c>ctx.BatchDataLoader&lt;TKey,TValue&gt;(fetch)</c> helper from v13-15 was removed in v15; v16's
    /// replacement is this class shape + <c>ctx.DataLoader&lt;T&gt;()</c>).
    /// One batched <see cref="IGraphQlDataSource.QueryAsync"/>("file", id _in keys) call per locale and
    /// selection for the common case; ids absent from the result are simply omitted from the batch's returned
    /// dictionary, which GreenDonut surfaces as a null <c>LoadAsync</c> result (no throw).
    /// <para>
    /// <see cref="ItemService.QueryAsync"/> routes every query through <c>QueryValidator</c>, which
    /// clamps <c>limit</c> to <see cref="StruoQueryOptions.MaxLimit"/> (default 100) — passing the
    /// full key count as <c>limit</c> is therefore only safe up to that cap. A single GraphQL request
    /// can legitimately request more distinct file ids than that (e.g. a 25-item page where each item
    /// has several gallery/hero files), so the keys are split into <see cref="StruoQueryOptions.MaxLimit"/>
    /// -sized chunks and one query is issued per chunk — silently dropping the tail past MaxLimit is
    /// not acceptable. For <c>keys.Count &lt;= MaxLimit</c> (the common case) this still issues exactly
    /// ONE query, preserving the existing single-query batching guarantee/test.
    /// </para>
    /// </summary>
    internal sealed class FileByIdDataLoader(
        IGraphQlDataSource dataSource,
        IBatchScheduler batchScheduler,
        DataLoaderOptions options,
        StruoQueryOptions queryOptions)
        : BatchDataLoader<FileLoadKey, IReadOnlyDictionary<string, object?>>(batchScheduler, options)
    {
        protected override async Task<IReadOnlyDictionary<FileLoadKey, IReadOnlyDictionary<string, object?>>> LoadBatchAsync(
            IReadOnlyList<FileLoadKey> keys, CancellationToken cancellationToken)
        {
            var map = new Dictionary<FileLoadKey, IReadOnlyDictionary<string, object?>>();
            var chunkSize = Math.Max(1, queryOptions.MaxLimit);
            // Keys of one locale and selection share a query; each shape gets its own.
            foreach (var shape in keys.GroupBy(k => k.Shape))
            foreach (var chunk in shape.Chunk(chunkSize))
            {
                var first = chunk[0];
                var filter = new Dictionary<string, object?>
                {
                    ["id"] = new Dictionary<string, object?> { ["in"] = chunk.Select(k => (object?)k.Id).ToList() },
                };
                var query = GraphQlQueryBuilder.BuildQuery(
                    new GraphQlQueryArgs(filter, null, chunk.Length, 0, null, first.Deep));
                var page = await dataSource.QueryAsync(
                    FileCollection.Name, query, first.Locale, DeletedFilter.Exclude, cancellationToken);

                var rows = page.Data
                    .Where(row => ToGuid(row.GetValueOrDefault("id")) is not null)
                    .ToDictionary(row => ToGuid(row.GetValueOrDefault("id"))!.Value);
                foreach (var key in chunk)
                    if (rows.TryGetValue(key.Id, out var row)) map[key] = row;
            }
            return map;
        }
    }

    /// <summary>
    /// What one file load asks for: the file id, the locale its translations are read at and the relations
    /// selected under it. Equality is on the id and the shape (<see cref="Shape"/>), not on the
    /// <see cref="Deep"/> instance, so keys of equal shape share a load and keys of different shape never do.
    /// </summary>
    internal sealed class FileLoadKey(Guid id, string? locale, DeepSpec? deep) : IEquatable<FileLoadKey>
    {
        public Guid Id { get; } = id;

        public string? Locale { get; } = locale;

        public DeepSpec? Deep { get; } = deep;

        /// <summary>The locale and the selected relations, as one comparable text.</summary>
        public string Shape { get; } = $"{locale}{Describe(deep)}";

        public bool Equals(FileLoadKey? other) => other is not null && Id == other.Id && Shape == other.Shape;

        public override bool Equals(object? obj) => Equals(obj as FileLoadKey);

        public override int GetHashCode() => HashCode.Combine(Id, Shape);

        private static string Describe(DeepSpec? deep) =>
            deep is null
                ? ""
                : string.Join(",", deep.Relations.OrderBy(r => r.Key, StringComparer.OrdinalIgnoreCase).Select(r =>
                    $"{r.Key}[{string.Join("|", r.Value.Fields ?? [])};{r.Value.Limit};{r.Value.Offset};{r.Value.Filter};{string.Join("|", r.Value.Sort ?? [])}]{{{Describe(r.Value.Deep)}}}"));
    }
}
