// src/Struo.Api/GraphQl/CollectionResolvers.cs
using HotChocolate.Execution;
using HotChocolate.Execution.Processing;
using HotChocolate.Language;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using HotChocolate.Types.Descriptors;
using HotChocolate.Types.Descriptors.Configurations;
using Struo.Application.Metadata;
using Struo.Application.Query;
using Struo.Application.Security;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;
using Struo.Domain.Query;

namespace Struo.Api.GraphQl;

internal static class CollectionResolvers
{
    private const string LocaleArgument = "locale";

    /// <summary>The scoped-context key under which a collection field passes its <c>locale</c> argument down to the fields beneath it.</summary>
    internal const string LocaleScopeKey = "struo:locale";

    // The locale argument of a collection field applies to every field resolved beneath it.
    internal static void ScopeLocale(IResolverContext ctx, string? locale) =>
        ctx.ScopedContextData = ctx.ScopedContextData.SetItem(LocaleScopeKey, locale);

    internal static ObjectFieldConfiguration SingleField(string collection, IMetadataProvider metadata)
    {
        var config = new ObjectFieldConfiguration(
            SchemaTypeMapper.SingleFieldName(collection), null,
            TypeReference.Parse(SchemaTypeMapper.TypeName(collection)),
            resolver: ctx => ResolveSingle(ctx, collection));
        config.Arguments.Add(new ArgumentConfiguration("id", null, TypeReference.Parse("ID!")));
        config.Arguments.Add(new ArgumentConfiguration(LocaleArgument, null, TypeReference.Parse("String")));
        return config;
    }

    internal static ObjectFieldConfiguration ListField(string collection, IMetadataProvider metadata)
    {
        var config = new ObjectFieldConfiguration(
            SchemaTypeMapper.ListFieldName(collection), null,
            TypeReference.Parse(SchemaTypeMapper.ListTypeName(collection) + "!"),
            resolver: ctx => ResolveList(ctx, collection, metadata));
        config.Arguments.Add(new ArgumentConfiguration("filter", null, TypeReference.Parse(SchemaTypeMapper.FilterInputName(collection))));
        config.Arguments.Add(new ArgumentConfiguration("sort", null, TypeReference.Parse("[String!]")));
        config.Arguments.Add(new ArgumentConfiguration("limit", null, TypeReference.Parse("Int")));
        config.Arguments.Add(new ArgumentConfiguration("offset", null, TypeReference.Parse("Int")));
        config.Arguments.Add(new ArgumentConfiguration("search", null, TypeReference.Parse("String")));
        config.Arguments.Add(new ArgumentConfiguration(LocaleArgument, null, TypeReference.Parse("String")));
        config.Arguments.Add(new ArgumentConfiguration("deleted", null, TypeReference.Parse("DeletedFilter")));
        config.Arguments.Add(new ArgumentConfiguration("facets", null, TypeReference.Parse("[String!]")));
        config.Arguments.Add(new ArgumentConfiguration("aggregate", null, TypeReference.Parse("AggregateInput")));
        return config;
    }

    private static async ValueTask<object?> ResolveSingle(IResolverContext ctx, string collection)
    {
        var id = ctx.ArgumentValue<string>("id");
        var locale = ctx.ArgumentValue<string?>(LocaleArgument);
        ScopeLocale(ctx, locale);
        var metadata = ctx.Service<IMetadataProvider>();
        var deep = SelectionDeepSpec(ctx, collection, metadata, elementIsDirect: true);
        var data = await ctx.Service<IGraphQlDataSource>().GetAsync(collection, id, deep, locale, ctx.RequestAborted);
        return data;
    }

    private static async ValueTask<object?> ResolveList(IResolverContext ctx, string collection, IMetadataProvider metadata)
    {
        var filter = ctx.ArgumentValue<IReadOnlyDictionary<string, object?>?>("filter");
        var sort = ctx.ArgumentValue<IReadOnlyList<string>?>("sort");
        var limit = ctx.ArgumentValue<int?>("limit");
        var offset = ctx.ArgumentValue<int?>("offset");
        var search = ctx.ArgumentValue<string?>("search");
        var locale = ctx.ArgumentValue<string?>(LocaleArgument);
        var deleted = ctx.ArgumentValue<DeletedFilter?>("deleted") ?? DeletedFilter.Exclude;
        ScopeLocale(ctx, locale);
        var facets = ctx.ArgumentValue<IReadOnlyList<string>?>("facets");
        var aggregate = ctx.ArgumentValue<IReadOnlyDictionary<string, object?>?>("aggregate");
        // Checked here as well as behind IItemUseCases.QueryAsync so a denied soft-delete view fails before
        // the query is built; the permission service is resolved only when one is requested. The rule and its
        // message live in DeletedAccessGuard.
        if (deleted != DeletedFilter.Exclude)
            DeletedAccessGuard.EnsureCanViewDeleted(ctx.Service<IPermissionService>(), collection, deleted);
        var deep = SelectionDeepSpec(ctx, collection, metadata, elementIsDirect: false);
        var query = GraphQlQueryBuilder.BuildQuery(
            new GraphQlQueryArgs(filter, sort, limit, offset, search, deep, facets, aggregate),
            collection, RelationTargets(metadata));
        var page = await ctx.Service<IGraphQlDataSource>().QueryAsync(collection, query, locale, deleted, ctx.RequestAborted);
        return new PagedResultView(page.Data.Cast<object>().ToList(), page.Total, page.Facets ?? [], Http.MetaWire.Aggregate(page.Aggregate));
    }

    /// <summary>
    /// Delegate for FilterInputTranslator: returns the target collection name when <paramref name="key"/>
    /// is a filterable relation of <paramref name="coll"/> (so a nested filter descends into a dotted
    /// path), else null. M2O participates only with a foreign key (its engine hop dereferences it);
    /// O2M and M2M participate unconditionally (they resolve via the reverse FK / junction) — to-many
    /// paths carry ANY/EXISTS semantics.
    /// </summary>
    private static Func<string, string, string?> RelationTargets(IMetadataProvider metadata) =>
        (coll, key) => metadata.GetCollection(coll)?.Relations
            .FirstOrDefault(r => string.Equals(r.Name, key, StringComparison.OrdinalIgnoreCase)
                && ((r.Kind == RelationKind.ManyToOne && r.ForeignKey is not null)
                    || r.Kind is RelationKind.OneToMany or RelationKind.ManyToMany))
            ?.TargetCollection;

    /// <summary>
    /// Builds a nested <see cref="DeepSpec"/> from the client's selection tree: each selected field
    /// that is a relation of the collection contributes a <see cref="DeepRelationSpec"/> whose nested
    /// <c>Deep</c> is built recursively from that relation's own sub-selection. Depth is bounded by
    /// ItemService's MaxRelationDepth validation and HotChocolate's max-execution-depth.
    /// </summary>
    internal static DeepSpec? SelectionDeepSpec(
        IResolverContext ctx, string collection, IMetadataProvider metadata, bool elementIsDirect)
    {
        if (elementIsDirect)
        {
            var elementType = (ObjectType)ctx.Selection.Field.Type.NamedType();
            return BuildDeep(ctx, collection, ctx.GetSelections(elementType), metadata);
        }

        // Every `items` selection of the list (aliases) contributes its child selections.
        var listType = (ObjectType)ctx.Selection.Field.Type.NamedType();              // XList
        var itemsSelections = ctx.GetSelections(listType).Where(s => s.Field.Name == "items").ToList();
        if (itemsSelections.Count == 0) return null;
        var itemType = (ObjectType)itemsSelections[0].Field.Type.NamedType();          // X
        return BuildDeep(ctx, collection, itemsSelections.SelectMany(s => ctx.GetSelections(itemType, s)), metadata);
    }

    private static DeepSpec? BuildDeep(
        IResolverContext ctx, string collection, IEnumerable<Selection> childSelections, IMetadataProvider metadata)
    {
        var relByName = metadata.GetCollection(collection)?.Relations
            .ToDictionary(r => r.Name, r => r, StringComparer.OrdinalIgnoreCase);
        if (relByName is null || relByName.Count == 0) return null;

        // `<rel>Links` (M2M relations exposing junction payload — CollectionSchemaBuilder) is a
        // second selectable name for the SAME relation: it must drive the SAME DeepSpec entry as
        // `<rel>` itself, or the server never asks ItemService to expand the relation at all and
        // `childrenLinks` resolves to null whenever the client didn't ALSO select `children`. Only
        // ManyToMany relations can ever have such a field.
        var relByLinksName = relByName.Values
            .Where(r => r.Kind == RelationKind.ManyToMany)
            .ToDictionary(r => SchemaTypeMapper.LinksFieldName(r.Name), r => r, StringComparer.OrdinalIgnoreCase);

        var map = new Dictionary<string, DeepRelationSpec>(StringComparer.OrdinalIgnoreCase);
        // The `<rel>` selection whose arguments a relation's entry carries (`<rel>Links` has none).
        var argumentSources = new Dictionary<string, Selection>(StringComparer.OrdinalIgnoreCase);
        foreach (var sel in childSelections)
        {
            var resolved = ResolveRelationSelection(ctx, sel, relByName, relByLinksName, metadata);
            if (resolved is null) continue;
            var (rel, nested) = resolved.Value;
            var carriesArguments = relByName.ContainsKey(sel.Field.Name);

            // A relation is answered from one set of rows per parent, however often it is selected.
            // `<rel>` and `<rel>Links` selections (aliases included) merge their nested relations; the
            // arguments come from the `<rel>` selections, which must all agree.
            map.TryGetValue(rel.Name, out var existing);
            argumentSources.TryGetValue(rel.Name, out var source);
            if (carriesArguments && source is not null) EnsureSameArguments(ctx, rel, source, sel);

            var takesArguments = carriesArguments && source is null;
            var deep = MergeDeep(existing?.Deep, nested);
            map[rel.Name] = takesArguments || existing is null
                ? ReadListArgs(ctx, sel, rel, metadata, deep)
                : existing with { Deep = deep };
            if (takesArguments) argumentSources[rel.Name] = sel;
        }
        return map.Count == 0 ? null : new DeepSpec(map);
    }

    private static void EnsureSameArguments(IResolverContext ctx, RelationMetadata rel, Selection first, Selection other)
    {
        if (ArgumentsKey(ctx, first) != ArgumentsKey(ctx, other))
            throw new QueryException(
                $"The relation '{rel.Name}' can be selected once per parent with arguments: select it once, or give every selection the same arguments.");
    }

    // Resolves a single child selection to the relation it targets — either the relation's own
    // field name, or (for a ManyToMany relation with an exposable junction payload) its additive
    // `<rel>Links` name — and recurses into that relation's own nested Deep tree. Returns null when
    // the selection is neither (a field unrelated to any relation, e.g. a plain scalar).
    private static (RelationMetadata Rel, DeepSpec? Nested)? ResolveRelationSelection(
        IResolverContext ctx, Selection sel, Dictionary<string, RelationMetadata> relByName,
        Dictionary<string, RelationMetadata> relByLinksName, IMetadataProvider metadata)
    {
        if (relByName.TryGetValue(sel.Field.Name, out var directRel))
        {
            var targetType = (ObjectType)sel.Field.Type.NamedType();
            var nested = BuildDeep(ctx, directRel.TargetCollection, ctx.GetSelections(targetType, sel), metadata);
            return (directRel, nested);
        }

        if (relByLinksName.TryGetValue(sel.Field.Name, out var linksRel))
        {
            // `<rel>Links`' own selection set is `{ node junction }`, not the target
            // collection's fields — recurse into `node`'s own sub-selection instead, so a
            // nested relation under `childrenLinks { node { tags { ... } } }` still expands.
            // A selection with no `node` sub-selection at all (e.g.
            // `childrenLinks { junction { note } }`) must still expand the relation itself —
            // it just has nothing to recurse into, so `nested` stays null rather than
            // dropping the relation from the DeepSpec entirely.
            var linkType = (ObjectType)sel.Field.Type.NamedType();
            var nodeSel = ctx.GetSelections(linkType, sel).FirstOrDefault(s => s.Field.Name == "node");
            var nested = nodeSel is null
                ? null
                : BuildDeep(ctx, linksRel.TargetCollection,
                    ctx.GetSelections((ObjectType)nodeSel.Field.Type.NamedType(), nodeSel), metadata);
            return (linksRel, nested);
        }

        return null;
    }

    // To-many list fields may carry filter/sort/limit/offset arguments. M2O has no args declared
    // on its field (CollectionSchemaBuilder), so this only ever fires for OneToMany/ManyToMany
    // relations. `<rel>Links` itself declares no such arguments, so this is always empty when
    // `sel` is a `<rel>Links` selection.
    private static DeepRelationSpec ReadListArgs(
        IResolverContext ctx, Selection sel, RelationMetadata rel, IMetadataProvider metadata, DeepSpec? nested)
    {
        FilterNode? filter = null;
        IReadOnlyList<SortField>? sort = null;
        int? limit = null, offset = null;
        if (rel.Kind is RelationKind.OneToMany or RelationKind.ManyToMany)
        {
            var args = ReadSelectionArgs(ctx, sel);
            if (args.TryGetValue("filter", out var fv) && fv is IReadOnlyDictionary<string, object?> fd)
                filter = FilterInputTranslator.Translate(fd, rel.TargetCollection, RelationTargets(metadata));
            if (args.TryGetValue("sort", out var sv) && sv is IEnumerable<object?> st)
                sort = GraphQlQueryBuilder.ParseSort(st.Select(x => x?.ToString() ?? "").ToList());
            if (args.TryGetValue("limit", out var lv) && lv is not null)
                limit = Convert.ToInt32(lv);
            if (args.TryGetValue("offset", out var ov) && ov is not null)
                offset = Convert.ToInt32(ov);
        }

        return new DeepRelationSpec(null, limit, nested)
        {
            Filter = filter,
            Sort = sort,
            Offset = offset
        };
    }

    // Merges two DeepSpecs' relation maps: the union of keys, recursively merging the nested Deep
    // tree for any key present in both (rather than either side silently discarding the other's
    // nested selections). Either side may be null (no relations selected there).
    private static DeepSpec? MergeDeep(DeepSpec? a, DeepSpec? b)
    {
        if (a is null) return b;
        if (b is null) return a;

        var merged = new Dictionary<string, DeepRelationSpec>(a.Relations, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, bSpec) in b.Relations)
        {
            merged[key] = merged.TryGetValue(key, out var aSpec)
                ? aSpec with { Deep = MergeDeep(aSpec.Deep, bSpec.Deep) }
                : bSpec;
        }
        return new DeepSpec(merged);
    }

    // HotChocolate's InputParser is stateless/reusable (mirrors how the runtime itself owns one
    // per schema); this static instance turns a selection's raw argument literal into a runtime value below.
    private static readonly InputParser InputParser = new();

    /// <summary>
    /// Reads the argument values of a child selection that BuildDeep walks ahead of execution:
    /// <c>ctx.ArgumentValue&lt;T&gt;</c> only serves the selection being resolved, and
    /// <see cref="Selection.Arguments"/> is not coerced for a child until its own resolver runs. Each
    /// literal goes through <c>VariableRewriter.Rewrite</c>, which replaces every variable in it (a whole
    /// argument, or one inside an object or list literal) with the request's value or the variable's
    /// default, and drops what the request leaves unsupplied. The result is parsed against the argument's
    /// declared type, as HotChocolate parses any literal. An argument that ends up null or absent is
    /// not supplied.
    /// </summary>
    private static Dictionary<string, object?> ReadSelectionArgs(IResolverContext ctx, Selection sel)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, argValue) in sel.Arguments)
        {
            var literal = SuppliedLiteral(ctx, argValue);
            if (literal is not null) result[name] = InputParser.ParseLiteral(literal, argValue.Type, HotChocolate.Path.Root);
        }
        return result;
    }

    // The argument's literal with its variables replaced, or null when the argument is not supplied.
    private static IValueNode? SuppliedLiteral(IResolverContext ctx, ArgumentValue argValue)
    {
        var literal = argValue.ValueLiteral is { } node
            ? VariableRewriter.Rewrite(node, argValue.Type, argValue.DefaultValue, ctx.Variables)
            : null;
        return literal is NullValueNode ? null : literal;
    }

    // The supplied arguments of a selection as one text, independent of the order they are written in.
    private static string ArgumentsKey(IResolverContext ctx, Selection sel) =>
        string.Join('\n', sel.Arguments
            .Select(a => (Name: a.Key.ToLowerInvariant(), Literal: SuppliedLiteral(ctx, a.Value)))
            .Where(a => a.Literal is not null)
            .OrderBy(a => a.Name, StringComparer.Ordinal)
            .Select(a => $"{a.Name}={a.Literal}"));
}
