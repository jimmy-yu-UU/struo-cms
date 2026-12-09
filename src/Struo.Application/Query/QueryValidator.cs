// src/Struo.Application/Query/QueryValidator.cs
using Struo.Application.Configuration;
using Struo.Application.Metadata;
using Struo.Application.Security;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;
using Struo.Domain.Query;

namespace Struo.Application.Query;

/// <summary>Filter conditions and `_in`/`_nin` values counted so far; shared by the root filter and every nested deep filter of one request.</summary>
public sealed class FilterBudget
{
    public int Used { get; set; }

    public int InValues { get; set; }
}

public static class QueryValidator
{
    public static QueryModel Validate(
        QueryModel q, CollectionMetadata meta, StruoQueryOptions opts,
        IRelationshipGraph graph, IMetadataProvider metadata, IPermissionService permissions,
        FilterBudget? budget = null)
    {
        NulCharacterQueryCheck.Require(q);
        var ctx = new ValidationContext(opts, graph, metadata, permissions, budget ?? new FilterBudget());
        if (q.Sort.Count > opts.MaxSortFields)
            throw new QueryException($"Too many sort fields (max {opts.MaxSortFields}).");
        ctx.ValidateFilter(q.Filter, meta, hopsUsed: 0, logicalDepth: 1);

        foreach (var s in q.Sort) ctx.CheckField(s.Field, meta, forSort: true);
        if (q.Fields is not null) foreach (var f in q.Fields) ctx.CheckField(f, meta, allowRelation: false, selection: true);
        var facets = ctx.ValidateFacets(q.Facets, meta);
        ctx.ValidateAggregate(q.Aggregate, meta);

        var limit = q.Limit <= 0 ? opts.DefaultLimit : Math.Min(q.Limit, opts.MaxLimit);
        var offset = Math.Max(0, q.Offset);
        if (offset > opts.MaxOffset)
            throw new QueryException(
                $"Offset {offset} exceeds the maximum of {opts.MaxOffset}; narrow the result set with filters instead of paging deeper.");

        // Defence in depth: no parser sets QueryModel.SearchCandidates today, but a future
        // JSON-bound request surface must not be able to smuggle one in — SearchCandidateResolver
        // (which FilterTranslator trusts to have already parsed every id to the PK CLR type) must
        // stay the ONLY writer of this field.
        return q with { Limit = limit, Offset = offset, Facets = facets, SearchCandidates = null };
    }

    public static IReadOnlyList<string> SearchableFields(CollectionMetadata meta) =>
        meta.Fields.Where(f => f.Searchable && !f.IsNeverSent() && !f.Ignored).Select(f => f.Name).ToList();

    /// <summary>
    /// Resolves each of a validated QueryModel's facet paths against the same collection metadata
    /// <see cref="Validate"/> already checked them under, without re-checking permissions. Used by
    /// ItemService after Validate has returned, once it needs the target rows' facet buckets computed.
    /// </summary>
    public static IReadOnlyList<ResolvedFacetPath> ResolveFacets(
        QueryModel q, CollectionMetadata meta, IRelationshipGraph graph, IMetadataProvider metadata) =>
        (q.Facets ?? []).Select(f => FacetPathResolver.Resolve(meta, f, graph, metadata)).ToList();

    /// <summary>
    /// Holds the per-request state (per-collection field allowlist cache, the shared condition budget)
    /// threaded through <see cref="Validate"/>. Recursion into a quantified relation predicate's
    /// inner filter keeps counting toward the same caps through these fields.
    /// </summary>
    private sealed class ValidationContext(
        StruoQueryOptions opts, IRelationshipGraph graph, IMetadataProvider metadata, IPermissionService permissions,
        FilterBudget budget)
    {
        private readonly Dictionary<string, HashSet<string>> knownCache = new(StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<FieldInterface> Numeric =
            new() { FieldInterface.Number, FieldInterface.Slider, FieldInterface.Rating };
        private static readonly HashSet<FieldInterface> Temporal =
            new() { FieldInterface.Date, FieldInterface.DateTime };

        /// <summary>
        /// Validates and deduplicates (Ordinal, preserving first occurrence) the requested facet
        /// paths, returning the deduplicated list to be stored back on the returned QueryModel. Each
        /// path's relation target (if any) is permission-checked BEFORE its shape is resolved — same
        /// reason as <see cref="DenyUnreadableHops"/>: an unresolvable path on an unreadable
        /// collection must fail the same way a resolvable one would, so a caller cannot use the error
        /// to learn whether a hidden field/relation exists.
        /// </summary>
        public List<string>? ValidateFacets(IReadOnlyList<string>? facets, CollectionMetadata meta)
        {
            if (facets is null) return null;
            var distinct = facets.Distinct(StringComparer.Ordinal).ToList();
            if (distinct.Count > opts.MaxFacets) throw new QueryException($"Too many facets (max {opts.MaxFacets}).");
            foreach (var raw in distinct)
            {
                if (string.IsNullOrWhiteSpace(raw)) throw new QueryException("Facet path must not be empty.");
                DenyUnreadableFacetTarget(meta, raw);
                FacetPathResolver.Resolve(meta, raw, graph, metadata);
            }
            return distinct;
        }

        // Only the head segment can name a relation (facet paths cap at one hop), so unlike
        // DenyUnreadableHops this checks a single segment rather than walking a chain.
        private void DenyUnreadableFacetTarget(CollectionMetadata meta, string raw)
        {
            var head = raw.Split('.')[0];
            if (meta.Fields.Any(f => string.Equals(f.Name, head, StringComparison.OrdinalIgnoreCase))) return;
            // The FK fallback must only ever match a ManyToOne relation: its ForeignKey is the only
            // kind that names a column on THIS root. A OneToMany's ForeignKey instead names a column
            // on the CHILD collection (see MetadataScanner), so without the Kind guard a root FK
            // column whose name happens to be shared by an unrelated OneToMany relation (e.g. a
            // ManyToOne "parent" with ForeignKey "parentId" alongside a OneToMany "children" whose
            // ForeignKey is also "parentId") would be permission-checked against the wrong target
            // collection. Mirrors the same guard in FacetPathResolver.ResolveSingle.
            var rel = graph.Resolve(meta.Name, head)
                ?? meta.Relations.FirstOrDefault(r => r.Kind == RelationKind.ManyToOne
                    && string.Equals(r.ForeignKey, head, StringComparison.OrdinalIgnoreCase));
            if (rel is null) return;
            if (!permissions.CanRead(rel.TargetCollection))
                throw RelationTargetReadGuard.ReadDenied(rel.TargetCollection);
        }

        public void ValidateAggregate(AggregateSpec? spec, CollectionMetadata meta)
        {
            if (spec is null) return;
            var total = spec.Fields.Sum(kv => kv.Value.Count);
            if (total > opts.MaxAggregates) throw new QueryException($"Too many aggregate fields (max {opts.MaxAggregates}).");
            foreach (var (op, fields) in spec.Fields)
                foreach (var field in fields) ValidateAggregateField(op, field, meta);
        }

        private void ValidateAggregateField(AggregateOp op, string field, CollectionMetadata meta)
        {
            if (!Known(meta, selection: false).Contains(field))
                throw new QueryException($"Unknown field '{field}' on collection '{meta.Name}'.");
            DenyUnreadableForeignKey(meta, field);
            var fm = meta.Fields.FirstOrDefault(f => string.Equals(f.Name, field, StringComparison.OrdinalIgnoreCase));
            if (fm is { Translatable: true })
                throw new QueryException($"Field '{fm.Name}' on collection '{meta.Name}' is translatable and cannot be aggregated.");
            if (op == AggregateOp.Count) return;
            // `field` can also be a many-to-one FK column (see Known/CheckField) which carries no
            // [CmsField] and so has no FieldMetadata entry — fm is null in that case. Falling back to
            // Uuid is deliberate: Uuid is absent from both Numeric and Temporal below, so every
            // non-Count aggregate op on an FK column is rejected, which is correct — an FK scalar
            // (an id) is never a meaningful sum/avg/min/max target.
            var iface = fm?.Interface ?? FieldInterface.Uuid;
            var ok = op switch
            {
                AggregateOp.Sum or AggregateOp.Avg => Numeric.Contains(iface),
                AggregateOp.Min or AggregateOp.Max => Numeric.Contains(iface) || Temporal.Contains(iface),
                _ => false,
            };
            if (!ok) throw new QueryException($"Aggregate '{op.ToString().ToLowerInvariant()}' is not supported on field '{field}' ({iface}).");
        }

        // predicateRelation: the enclosing RelationPredicateFilter's OWN last hop relation, threaded
        // through so a "_junction.<field>" leaf reached DIRECTLY in that predicate's inner (see
        // ValidateJunctionLeaf) can be validated against it — a predicate's inner has already consumed
        // every relation hop leading to `meta`, so "_junction" there can never be resolved by walking
        // hops from `meta` the way an ordinary dotted field path (e.g. "labels._junction.note") is.
        // Null outside any predicate's inner (the top-level call, and every non-predicate recursion).
        public void ValidateFilter(
            FilterNode? node, CollectionMetadata meta, int hopsUsed, int logicalDepth,
            RelationMetadata? predicateRelation = null)
        {
            switch (node)
            {
                case null:
                    return;
                case ComparisonFilter c:
                    CountCondition();
                    CountInValues(c);
                    if (IsJunctionLeaf(c.FieldPath)) ValidateJunctionLeaf(c.FieldPath, predicateRelation);
                    else CheckField(c.FieldPath, meta, hopsUsed: hopsUsed);
                    return;
                case LogicalFilter l:
                    if (logicalDepth >= 2)
                        throw new QueryException(
                            "Nested logical groups are not supported; " +
                            "use a single level of _and/_or over field conditions.");
                    foreach (var child in l.Children)
                        ValidateFilter(child, meta, hopsUsed, logicalDepth + 1, predicateRelation);
                    return;
                case RelationPredicateFilter p:
                    ValidatePredicate(p, meta, hopsUsed);
                    return;
                default:
                    throw new QueryException($"Unsupported filter node '{node.GetType().Name}'.");
            }
        }

        private static bool IsJunctionLeaf(string fieldPath) =>
            fieldPath.StartsWith(FilterReservedTokens.Junction + ".", StringComparison.Ordinal);

        private void ValidatePredicate(RelationPredicateFilter p, CollectionMetadata meta, int hopsUsed)
        {
            // Same permission gate as a dotted field path: every collection the predicate's relation
            // prefix traverses needs its own read grant, checked before the prefix is even parsed (a
            // denied caller must not learn whether an unresolvable relation name would have failed
            // for a different reason). The prefix has no leaf, so the walk is given a trailing "."
            // to make its (parts.Length - 1)-hop loop cover every segment.
            DenyUnreadableHops(meta.Name, p.RelationPath + ".");
            var rp = RelationPath.ParseRelationOnly(
                meta.Name, p.RelationPath, graph, metadata, opts.MaxRelationDepth - hopsUsed, opts.MaxRelationDepth);
            var target = metadata.GetCollection(rp.TerminalCollection)
                ?? throw new QueryException($"Unknown collection '{rp.TerminalCollection}'.");
            ValidateFilter(p.Inner, target, hopsUsed + rp.Segments.Count, logicalDepth: 1, rp.Segments[^1].Relation);
        }

        // Validates a "_junction.<field>" leaf reached directly in a predicate's inner filter (see the
        // ValidateFilter/ValidatePredicate doc comments). Read-grant on the junction collection is
        // checked BEFORE the field name is looked up — resolving an unknown field first would let a
        // caller without read on the junction collection distinguish a real payload field from an
        // invented one by response code (400 vs 403), the same oracle DenyUnreadableHops exists to
        // prevent for ordinary hops.
        private void ValidateJunctionLeaf(string fieldPath, RelationMetadata? predicateRelation)
        {
            if (predicateRelation is null)
                throw new QueryException($"'_junction' is only valid inside a relation predicate's inner filter: '{fieldPath}'.");
            if (predicateRelation.Kind != RelationKind.ManyToMany || predicateRelation.JunctionCollection is null)
                throw new QueryException($"'{fieldPath}': '_junction' is only valid after a many-to-many relation with a junction collection.");

            var junctionCollection = predicateRelation.JunctionCollection;
            if (!permissions.CanRead(junctionCollection))
                throw RelationTargetReadGuard.ReadDenied(junctionCollection);

            var remainder = fieldPath[(FilterReservedTokens.Junction.Length + 1)..];
            if (remainder.Length == 0 || remainder.Contains('.'))
                throw new QueryException($"'{fieldPath}': '_junction' must be followed by exactly one junction field.");

            var junctionMeta = metadata.GetCollection(junctionCollection)
                ?? throw new QueryException($"Unknown collection '{junctionCollection}' in path '{fieldPath}'.");
            var known = junctionMeta.Fields.Any(f => !f.IsNeverSent() && !f.Ignored && string.Equals(f.Name, remainder, StringComparison.OrdinalIgnoreCase));
            if (!known)
                throw new QueryException($"Unknown field '{remainder}' on collection '{junctionCollection}' in path '{fieldPath}'.");
        }

        public void CheckField(
            string path, CollectionMetadata meta, bool forSort = false, bool allowRelation = true, int hopsUsed = 0,
            bool selection = false)
        {
            if (RelationPath.IsRelationPath(path))
            {
                if (!allowRelation)
                    throw new QueryException($"Relation paths are not supported in field selection: '{path}'.");
                // The caller's read grant on the root collection does not extend across a relation
                // hop: every collection the path traverses needs its own. Without this, a caller
                // granted only 'article' could read 'user' rows through article.author, and
                // meta.total on filter[author.email][_starts_with] would enumerate them one
                // character at a time.
                //
                // This runs BEFORE RelationPath.Parse, not after, and resolves hops itself to do
                // so. Parse validates the leaf against the terminal collection's metadata and names
                // the collection and field in its QueryException, which DomainErrorMap returns
                // verbatim; letting it run first would let an anonymous caller with one public-read
                // collection enumerate the field names of every collection reachable from it. An
                // unresolvable hop breaks out rather than throwing, so Parse still owns that
                // message — the collection it names is one the caller has already been cleared for.
                // A "_junction.<field>" segment is handled inside the same walk (see
                // DenyUnreadableHops): checking the junction collection's read grant only after Parse
                // returns would let a caller without read on the junction collection distinguish a
                // real payload field from an invented one by response code (400 vs 403) — the same
                // oracle this walk exists to prevent for ordinary hops.
                DenyUnreadableHops(meta.Name, path);
                var rp = RelationPath.Parse(
                    meta.Name, path, graph, metadata, opts.MaxRelationDepth - hopsUsed, opts.MaxRelationDepth);
                if (forSort && !rp.IsSortable)
                    throw new QueryException($"Sort across to-many relations is not supported: '{path}'.");
                return;
            }
            // "id" is always projected (PK); it is not in meta.Fields but is always valid.
            if (string.Equals(path, "id", StringComparison.OrdinalIgnoreCase)) return;
            if (!Known(meta, selection).Contains(path))
                throw new QueryException($"Unknown field '{path}' on collection '{meta.Name}'.");
            if (!selection) DenyUnreadableForeignKey(meta, path);
        }

        // A many-to-one foreign key that is not a declared field is filterable, sortable and aggregatable
        // although an item read never returns it, so a caller who cannot read the relation's target could
        // probe the target's ids through it. It needs the same read grant on the target as the facet path
        // (DenyUnreadableFacetTarget). A declared field is returned by a read, so it needs none, and a
        // relation to the collection itself is covered by the grant the request already holds.
        private void DenyUnreadableForeignKey(CollectionMetadata meta, string name)
        {
            if (meta.Fields.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))) return;
            var target = meta.Relations
                .Where(r => meta.OffersForeignKey(r) && string.Equals(r.ForeignKey, name, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.TargetCollection)
                .FirstOrDefault(t => !string.Equals(t, meta.Name, StringComparison.OrdinalIgnoreCase) && !permissions.CanRead(t));
            if (target is not null) throw RelationTargetReadGuard.ReadDenied(target);
        }

        // Allowlist: a collection's own fields, plus its declared many-to-one relation foreign keys
        // (e.g. "categoryId" on article) so callers (incl. the frontend RelatedList) can filter/sort
        // by the FK column even though it carries no [CmsField]. Never widened to arbitrary
        // non-relation columns. A key whose own field sets Hidden = true is left out like any hidden field
        // (CollectionMetadata.OffersForeignKey).
        //
        // Hidden fields are excluded on purpose: they hold credentials (User.Password /
        // User.AccessToken) that projection already refuses to serialize. If they stayed
        // filterable/sortable, meta.total would become a blind-extraction oracle
        // (?filter[password][_startsWith]=...) that leaks the value one character at a time.
        //
        // A field without a column (Ignored) is known only to field selection, which projects in memory.
        //
        // Computed lazily per collection and cached: a quantified predicate's inner filter runs
        // against the target collection's metadata, which differs from the root's on every recursion.
        private HashSet<string> Known(CollectionMetadata meta, bool selection)
        {
            var key = selection ? "select:" + meta.Name : meta.Name;
            if (knownCache.TryGetValue(key, out var cached)) return cached;
            var known = meta.Fields.Where(f => !f.IsNeverSent() && (selection || !f.Ignored)).Select(f => f.Name)
                .Concat(meta.Relations.Where(meta.OffersForeignKey).Select(r => r.ForeignKey!))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            knownCache[key] = known;
            return known;
        }

        private void CountCondition()
        {
            budget.Used++;
            if (budget.Used > opts.MaxFilterConditions)
                throw new QueryException($"Too many filter conditions (max {opts.MaxFilterConditions}).");
        }

        private void CountInValues(ComparisonFilter c)
        {
            if (c.Op is not (QueryOperator.In or QueryOperator.Nin)) return;
            budget.InValues += FilterValueList.Elements(c.Value).Count;
            if (budget.InValues > opts.MaxInValues)
                throw new QueryException($"Too many values in _in/_nin filters (max {opts.MaxInValues}, Query:MaxInValues).");
        }

        /// <summary>
        /// Walks a dotted path hop by hop, refusing the first whose target collection the caller
        /// cannot read. Stops at an unresolvable hop so <see cref="RelationPath.Parse"/> or
        /// <see cref="RelationPath.ParseRelationOnly"/> keeps ownership of that error — every
        /// collection reached before it is one the caller is cleared to know about.
        /// <para>
        /// A <c>_junction</c> segment is not itself a relation hop — it names the M2M relation
        /// resolved one segment earlier's junction collection. Its read grant is checked here, against
        /// that relation's <c>JunctionCollection</c>, before the walk returns; checking it only after
        /// <see cref="RelationPath.Parse"/> resolves the leaf would let an unreadable-junction caller
        /// distinguish a real payload field from an invented one by response code.
        /// </para>
        /// </summary>
        private void DenyUnreadableHops(string rootCollection, string path)
        {
            var parts = path.Split('.');
            var current = rootCollection;
            RelationMetadata? previousRel = null;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                if (parts[i] == FilterReservedTokens.Junction)
                {
                    if (previousRel?.JunctionCollection is null) return; // misuse: Parse owns the error
                    if (!permissions.CanRead(previousRel.JunctionCollection))
                        throw RelationTargetReadGuard.ReadDenied(previousRel.JunctionCollection);
                    return; // the one field after "_junction" is the leaf; no further hop to check
                }

                var rel = graph.Resolve(current, parts[i]);
                if (rel is null) return;
                if (!permissions.CanRead(rel.TargetCollection))
                    throw RelationTargetReadGuard.ReadDenied(rel.TargetCollection);
                current = rel.TargetCollection;
                previousRel = rel;
            }
        }
    }
}
