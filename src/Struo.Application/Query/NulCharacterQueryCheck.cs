// src/Struo.Application/Query/NulCharacterQueryCheck.cs
using System.Collections;
using Struo.Domain.Query;

namespace Struo.Application.Query;

/// <summary>
/// Refuses a query whose strings hold U+0000 (<see cref="NulCharacter"/>) before any step reads them: the
/// filter paths and values, the search term, the sort, field, facet and aggregate names, and the whole deep
/// tree. The refusal names the part of the query and never carries the text.
/// </summary>
internal static class NulCharacterQueryCheck
{
    public static void Require(QueryModel query)
    {
        RequireFilter(query.Filter);
        NulCharacter.RequireNone("search", query.Search);
        RequireNames("sort", query.Sort.Select(s => s.Field));
        RequireNames("fields", query.Fields);
        RequireNames("facets", query.Facets);
        RequireNames("aggregate", query.Aggregate?.Fields.Values.SelectMany(names => names));
        RequireDeep(query.Deep);
    }

    private static void RequireNames(string part, IEnumerable<string>? names)
    {
        if (names is null) return;
        foreach (var name in names) NulCharacter.RequireNone(part, name);
    }

    private static void RequireFilter(FilterNode? node)
    {
        switch (node)
        {
            case ComparisonFilter comparison:
                NulCharacter.RequireNone("filter", comparison.FieldPath);
                if (HoldsNul(comparison.Value)) throw NulCharacter.Refusal("filter");
                break;
            case LogicalFilter logical:
                foreach (var child in logical.Children) RequireFilter(child);
                break;
            case RelationPredicateFilter predicate:
                NulCharacter.RequireNone("filter", predicate.RelationPath);
                RequireFilter(predicate.Inner);
                break;
        }
    }

    private static bool HoldsNul(object? value) => value switch
    {
        string text => NulCharacter.In(text),
        IEnumerable list => list.Cast<object?>().Any(HoldsNul),
        _ => false,
    };

    public static void RequireDeep(DeepSpec? deep)
    {
        if (deep is null) return;
        foreach (var (relation, spec) in deep.Relations)
        {
            NulCharacter.RequireNone("deep", relation);
            RequireNames("fields", spec.Fields);
            RequireNames("sort", spec.Sort?.Select(s => s.Field));
            RequireFilter(spec.Filter);
            RequireDeep(spec.Deep);
        }
    }
}
