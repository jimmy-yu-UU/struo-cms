using System.Reflection;
using SqlSugar;
using Struo.Application.Metadata;
using Struo.Domain.Metadata;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;

namespace Struo.Infrastructure.Metadata;

/// <summary>
/// Infrastructure-only richer descriptor that carries SqlSugar-specific data
/// (junction Type, FK property names) for the expander and junction-sync.
/// Application-layer code only sees <see cref="IRelationshipGraph"/> which
/// exposes the serialisable <see cref="RelationMetadata"/> surface.
/// </summary>
public sealed record RelationDescriptor(
    RelationMetadata Meta,
    Type? JunctionType,
    string? JunctionParentFk,
    string? JunctionTargetFk,
    string? JunctionSort,
    string? ReverseForeignKeyProperty,
    string? JunctionCollection = null,
    IReadOnlyList<JunctionPayloadField>? JunctionPayload = null);

/// <summary>
/// Singleton graph of all collection relations, built once at startup.
/// Registered as both <see cref="IRelationshipGraph"/> and the concrete
/// <see cref="RelationshipGraph"/> so Infrastructure peers can access descriptors.
/// </summary>
public sealed class RelationshipGraph : IRelationshipGraph, IM2MDescriptorSource
{
    private readonly IReadOnlyList<CollectionMetadata> _collections;
    private readonly Dictionary<string, IReadOnlyList<RelationDescriptor>> _byCollection;
    private readonly Dictionary<string, string> _idProperty;
    private readonly Dictionary<string, IReadOnlyList<JunctionKeyLink>> _junctionLinks;
    private readonly Dictionary<string, IReadOnlyList<(string, string)>> _inboundRestrict;
    private readonly Dictionary<string, IReadOnlyList<(string, string)>> _inboundSetNull;
    private readonly Dictionary<string, IReadOnlyList<(string, string)>> _inboundCascade;

    /// <summary>
    /// <paramref name="collections"/> must come from <see cref="MetadataScanner.ScanTypes"/> /
    /// <see cref="MetadataScanner.Scan"/> — their post-pass is what populates each relation's
    /// <see cref="RelationMetadata.JunctionPayloadFields"/> in the first place, by matching the
    /// junction entity's own property names to <paramref name="collections"/>' field names.
    /// <see cref="JunctionPayloadOf"/> below only resolves names <c>JunctionPayloadFields</c>
    /// already lists; it never derives them itself. Hand-built <see cref="CollectionMetadata"/> that
    /// bypasses the scanner therefore leaves <c>JunctionPayloadFields</c> unset, and every such
    /// relation silently resolves to no junction payload rather than throwing.
    /// </summary>
    public RelationshipGraph(
        IReadOnlyList<CollectionMetadata> collections,
        IReadOnlyDictionary<string, Type> collectionTypes)
    {
        _collections = collections;
        _idProperty = collections.ToDictionary(
            c => c.Name, c => MetadataScanner.PrimaryKeyName(collectionTypes[c.Name]), StringComparer.OrdinalIgnoreCase);
        var known = collections.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var map = new Dictionary<string, IReadOnlyList<RelationDescriptor>>(StringComparer.OrdinalIgnoreCase);
        var inboundRestrict = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);
        var inboundSetNull = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);
        var inboundCascade = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);

        foreach (var c in collections)
        {
            var entityType = collectionTypes[c.Name];
            var descriptors = new List<RelationDescriptor>();

            foreach (var r in c.Relations)
            {
                // Consistency validation: target must be a known CmsCollection
                if (!known.Contains(r.TargetCollection))
                    throw new MetadataException(
                        $"Relation '{c.Name}.{r.Name}' targets unknown collection '{r.TargetCollection}'.");

                // Consistency validation: M2O must have a non-empty foreign key
                if (r.Kind == RelationKind.ManyToOne && string.IsNullOrEmpty(r.ForeignKey))
                    throw new MetadataException(
                        $"M2O relation '{c.Name}.{r.Name}' has no foreign key.");

                descriptors.Add(BuildDescriptor(entityType, r));

                // Build the inbound OnDelete indexes (Restrict/SetNull/Cascade) for delete-guard /
                // purge. Only M2O relations carry a real FK on the source side.
                if (r.Kind == RelationKind.ManyToOne)
                {
                    var bucket = r.OnDelete switch
                    {
                        OnDelete.SetNull => inboundSetNull,
                        OnDelete.Cascade => inboundCascade,
                        _ => inboundRestrict
                    };
                    AppendInbound(bucket, r.TargetCollection, (c.Name, r.ForeignKey!));
                }
            }

            map[c.Name] = descriptors;
        }

        _byCollection = map;
        _junctionLinks = BuildJunctionKeyLinks(map);
        _inboundRestrict = Freeze(inboundRestrict);
        _inboundSetNull = Freeze(inboundSetNull);
        _inboundCascade = Freeze(inboundCascade);
    }

    private static void AppendInbound(
        Dictionary<string, List<(string, string)>> bucket, string key, (string, string) item)
    {
        if (bucket.TryGetValue(key, out var list))
            list.Add(item);
        else
            bucket[key] = [item];
    }

    private static Dictionary<string, IReadOnlyList<(string, string)>> Freeze(
        Dictionary<string, List<(string, string)>> source) =>
        source.ToDictionary(
            k => k.Key,
            v => (IReadOnlyList<(string, string)>)v.Value,
            StringComparer.OrdinalIgnoreCase);

    // ── IRelationshipGraph ───────────────────────────────────────────────────

    public IReadOnlyList<RelationMetadata> Relations(string collection) =>
        _byCollection.TryGetValue(collection, out var d)
            ? d.Select(x => x.Meta).ToList()
            : [];

    public RelationMetadata? Resolve(string collection, string relationName) =>
        Relations(collection).FirstOrDefault(r =>
            string.Equals(r.Name, relationName, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<(string SourceCollection, string ForeignKey)> InboundRestrict(
        string targetCollection) =>
        _inboundRestrict.TryGetValue(targetCollection, out var l) ? l : [];

    public IReadOnlyList<(string SourceCollection, string ForeignKey)> InboundSetNull(
        string targetCollection) =>
        _inboundSetNull.TryGetValue(targetCollection, out var l) ? l : [];

    public IReadOnlyList<(string SourceCollection, string ForeignKey)> InboundCascade(
        string targetCollection) =>
        _inboundCascade.TryGetValue(targetCollection, out var l) ? l : [];

    // ── Infrastructure-only descriptor access ────────────────────────────────

    public IReadOnlyList<RelationDescriptor> Descriptors(string collection) =>
        _byCollection.TryGetValue(collection, out var d) ? d : [];

    /// <summary>The CLR name of the primary-key property of <paramref name="collection"/>'s entity.</summary>
    internal string IdProperty(string collection) =>
        _idProperty.TryGetValue(collection, out var name)
            ? name
            : throw new InvalidOperationException($"Unknown collection '{collection}'.");

    /// <summary>The translation sidecar declaration of <paramref name="collection"/>, or null when it has none.</summary>
    internal TranslationMetadata? Translation(string collection) =>
        _collections.FirstOrDefault(c => string.Equals(c.Name, collection, StringComparison.OrdinalIgnoreCase))?.Translation;

    // ── IM2MDescriptorSource ─────────────────────────────────────────────────

    public IReadOnlyList<M2MDescriptor> M2MDescriptors(string collection) =>
        Descriptors(collection)
            .Where(d => d.Meta.Kind == RelationKind.ManyToMany
                        && d.JunctionType is not null
                        && d.JunctionParentFk is not null
                        && d.JunctionTargetFk is not null)
            .Select(d => new M2MDescriptor(
                d.Meta.Name,
                d.Meta.TargetCollection,
                d.JunctionType!,
                d.JunctionParentFk!,
                d.JunctionTargetFk!,
                d.JunctionSort,
                d.JunctionCollection,
                d.JunctionPayload))
            .ToList();

    /// <summary>
    /// Walks every known collection's own M2M descriptors and keeps the ones whose
    /// <see cref="M2MDescriptor.TargetCollection"/> matches <paramref name="targetCollection"/> —
    /// i.e. the junction rows purging <paramref name="targetCollection"/> must also clean up, even
    /// though the relation is declared on a DIFFERENT ("owning") collection.
    /// </summary>
    public IReadOnlyList<InboundM2MDescriptor> InboundM2MDescriptors(string targetCollection) =>
        _byCollection
            .SelectMany(kv => kv.Value
                .Where(d => d.Meta.Kind == RelationKind.ManyToMany
                            && d.JunctionType is not null
                            && d.JunctionParentFk is not null
                            && d.JunctionTargetFk is not null
                            && string.Equals(d.Meta.TargetCollection, targetCollection, StringComparison.OrdinalIgnoreCase))
                .Select(d => new InboundM2MDescriptor(kv.Key, new M2MDescriptor(
                    d.Meta.Name,
                    d.Meta.TargetCollection,
                    d.JunctionType!,
                    d.JunctionParentFk!,
                    d.JunctionTargetFk!,
                    d.JunctionSort,
                    d.JunctionCollection,
                    d.JunctionPayload))))
            .ToList();

    public IReadOnlyList<JunctionKeyLink> JunctionKeyLinks(string junctionCollection) =>
        _junctionLinks.TryGetValue(junctionCollection, out var links) ? links : [];

    // ── Helpers ─────────────────────────────────────────────────────────────

    // Keyed by the junction collection; the owner of each many-to-many is the collection that declares it.
    private static Dictionary<string, IReadOnlyList<JunctionKeyLink>> BuildJunctionKeyLinks(
        Dictionary<string, IReadOnlyList<RelationDescriptor>> byCollection) =>
        byCollection
            .SelectMany(kv => kv.Value
                .Where(d => d.JunctionCollection is not null && d.JunctionParentFk is not null && d.JunctionTargetFk is not null)
                .Select(d => (
                    Junction: d.JunctionCollection!,
                    Link: new JunctionKeyLink(d.JunctionParentFk!, kv.Key, d.JunctionTargetFk!, d.Meta.TargetCollection))))
            .GroupBy(x => x.Junction, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<JunctionKeyLink>)g.Select(x => x.Link).ToList(),
                StringComparer.OrdinalIgnoreCase);

    private RelationDescriptor BuildDescriptor(Type entityType, RelationMetadata r)
    {
        // Find the nav property by matching camelCase name
        var prop = entityType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .First(p => string.Equals(
                System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(p.Name),
                r.Name,
                StringComparison.OrdinalIgnoreCase));

        var nav = NavigateShape.Of(prop)
            ?? throw new MetadataException($"Relation '{r.Name}' has no [Navigate] on '{entityType.Name}.{prop.Name}'.");

        if (r.Kind == RelationKind.ManyToMany)
        {
            var junctionType = nav.JunctionType!;
            var parentFk = nav.ParentKey;
            var targetFk = nav.TargetKey;
            var sort = prop.GetCustomAttribute<Struo.Domain.Metadata.Attributes.CmsRelationAttribute>()?.SortField;
            var (junctionCollection, payload) = JunctionPayloadOf(r, junctionType);
            return new RelationDescriptor(r, junctionType, parentFk, targetFk, sort, null, junctionCollection, payload);
        }

        if (r.Kind == RelationKind.OneToMany)
        {
            // ReverseForeignKeyProperty = the FK property name on the child entity
            return new RelationDescriptor(
                r,
                JunctionType: null,
                JunctionParentFk: null,
                JunctionTargetFk: null,
                JunctionSort: null,
                ReverseForeignKeyProperty: nav.ForeignKey);
        }

        // ManyToOne — FK is already captured in Meta.ForeignKey
        return new RelationDescriptor(r, null, null, null, null, null);
    }

    // Resolves RelationMetadata.JunctionPayloadFields (the single source, computed by MetadataScanner)
    // into CLR property names + Hidden flags for the expander, the write-side binder and revisions.
    // Never filters on its own: a name the scanner listed is a payload field, full stop.
    private (string? Collection, IReadOnlyList<JunctionPayloadField>? Payload) JunctionPayloadOf(
        RelationMetadata r, Type junctionType)
    {
        if (r.JunctionCollection is null) return (null, null);
        var meta = _collections.FirstOrDefault(c => string.Equals(c.Name, r.JunctionCollection, StringComparison.OrdinalIgnoreCase));
        if (meta is null) return (null, null);

        var props = junctionType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var notNull = NotNullColumns.WithStartsNull(junctionType, props);
        var payload = (r.JunctionPayloadFields ?? [])
            .Select(name => (
                Field: meta.Fields.First(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)),
                Prop: props.First(p => string.Equals(System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(p.Name), name, StringComparison.OrdinalIgnoreCase))))
            .Select(x => new JunctionPayloadField(x.Field.Name, x.Prop.Name, x.Field.IsNeverSent())
            {
                NotNull = notNull.ContainsKey(x.Prop),
                StartsNull = notNull.GetValueOrDefault(x.Prop),
            })
            .ToList();
        return (meta.Name, payload);
    }
}
