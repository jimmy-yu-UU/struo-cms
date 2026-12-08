using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using SqlSugar;
using Struo.Application.Metadata;
using Struo.Domain.Auditing;
using Struo.Domain.Metadata;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;
namespace Struo.Infrastructure.Metadata;

public static class MetadataScanner
{
    private static readonly HashSet<FieldInterface> OptionInterfaces =
    [
        FieldInterface.Select, FieldInterface.MultiSelect, FieldInterface.Radio,
        FieldInterface.CheckboxGroup, FieldInterface.Tags
    ];

    // Sub-field interfaces allowed inside a Repeater child object (the lean scalar set).
    // Everything else — RichText, File/Image/Files, multi-value, Json/KeyValue, nested Repeater,
    // Password/Hidden/Uuid/Divider — fail-fasts at scan.
    private static readonly HashSet<FieldInterface> RepeaterAllowedInterfaces =
    [
        FieldInterface.Text, FieldInterface.Textarea, FieldInterface.Markdown, FieldInterface.Code,
        FieldInterface.Slug, FieldInterface.Email, FieldInterface.Url, FieldInterface.Color,
        FieldInterface.Phone,
        FieldInterface.Number, FieldInterface.Slider, FieldInterface.Rating,
        FieldInterface.Boolean, FieldInterface.Checkbox,
        FieldInterface.Date, FieldInterface.Time, FieldInterface.DateTime,
        FieldInterface.Select, FieldInterface.Radio
    ];

    private static readonly string[] AuditFieldNames =
        [nameof(IAuditable.CreatedAt), nameof(IAuditable.CreatedBy),
         nameof(IAuditable.UpdatedAt), nameof(IAuditable.UpdatedBy)];

    public static IReadOnlyList<CollectionMetadata> Scan(params Assembly[] assemblies) =>
        ScanTypes(assemblies.SelectMany(LoadTypes));

    /// <summary>
    /// Every type of <paramref name="assembly"/>. A type that cannot load (a missing or mismatched
    /// dependency) throws a <see cref="MetadataException"/> naming the assembly and the loader errors,
    /// because skipping the type would drop its collection from the API without a trace.
    /// </summary>
    public static IEnumerable<Type> LoadTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            throw AssemblyLoadFailure.ForAssembly(assembly, ex);
        }
    }

    public static IReadOnlyList<CollectionMetadata> ScanTypes(IEnumerable<Type> types)
    {
        var typeList = types as IReadOnlyList<Type> ?? types.ToList();
        var collections = new List<CollectionMetadata>();
        var seen = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        foreach (var type in typeList)
        {
            var collectionAttr = CollectionAttributeOf(type);
            if (collectionAttr is null) continue;

            var meta = AssemblyLoadFailure.Inspect(type, () => BuildCollection(type, collectionAttr));
            if (!seen.TryAdd(meta.Name, type))
                throw new MetadataException(
                    $"Duplicate collection name '{meta.Name}' (types '{seen[meta.Name].FullName}' and '{type.FullName}').");
            collections.Add(meta);
        }

        ValidateReservedNames(collections);
        ValidateJunctionColumnOverrides(typeList);
        ValidateJunctionKeyProperties(typeList);
        ValidateJunctionCollections(collections, typeList);
        ValidateJunctionPrimaryKeys(collections, typeList);
        ValidateCollectionPrimaryKeys(typeList);
        var collectionByName = CollectionTypeMap(typeList);
        RelationDeclarationCheck.Require(collectionByName);
        ValidateRelationKeyTypes(collectionByName);
        return ResolveJunctionPayloadFields(collections, typeList);
    }

    /// <summary>
    /// Fail-fast: a field or relation named like a reserved filter token (<c>_and</c>/<c>_or</c>/
    /// <c>_some</c>/<c>_none</c>/<c>_junction</c>, in either spelling) would be unreachable through the
    /// query-string filter grammar — the parser folds it as the token, not as a field name — and would
    /// silently shadow the real query semantics for any predicate mentioning it. Caught at scan time
    /// instead of surfacing as a confusing "unknown field" or mis-parsed query at request time.
    /// </summary>
    private static void ValidateReservedNames(List<CollectionMetadata> collections)
    {
        foreach (var c in collections)
        {
            var names = c.Fields.Select(f => f.Name).Concat(c.Relations.Select(r => r.Name));
            var clash = names.FirstOrDefault(n => Struo.Application.Query.FilterReservedTokens.All.Contains(n));
            if (clash is not null)
                throw new MetadataException(
                    $"Collection '{c.Name}' declares a field or relation named '{clash}', which is a reserved filter token " +
                    $"({string.Join(", ", Struo.Application.Query.FilterReservedTokens.All)}).");
        }
    }

    /// <summary>
    /// Fail-fast: a M2M junction that is itself a [CmsCollection] must expose both of its foreign keys
    /// as keys a request body sets (<see cref="CollectionMetadata.ServerOwnedKeyNames()"/> lists the ones it
    /// never sets: <c>ReadOnly</c> and audit fields, soft-delete columns), as [CmsField]s or as the FK of a
    /// many-to-one relation, or items created through the generic-CRUD API would store empty junction keys.
    /// A key whose field sets <c>Hidden = true</c> is refused too: the GraphQL inputs do not list it. Runs for both <see cref="ScanTypes"/> and the
    /// assembly-based <see cref="Scan"/> (which delegates to it).
    /// </summary>
    private static void ValidateJunctionCollections(List<CollectionMetadata> collections, IEnumerable<Type> types)
    {
        var byName = collections.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var type in types)
        {
            var owner = byName.GetValueOrDefault(CollectionNameOf(type));
            if (owner is null) continue;
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (NavigateShape.TryOf(prop) is not { IsJunction: true } nav) continue;
                ValidateOneJunctionCollection(owner, prop, nav, byName);
            }
        }
    }

    // Per-relation body of ValidateJunctionCollections.
    private static void ValidateOneJunctionCollection(
        CollectionMetadata owner, PropertyInfo prop, NavigateShape nav,
        Dictionary<string, CollectionMetadata> byName)
    {
        var junctionType = nav.JunctionType!;
        var junction = byName.GetValueOrDefault(CollectionNameOf(junctionType));
        if (junction is null) return; // plain junction: nothing to validate

        var serverOwned = junction.ServerOwnedKeyNames();
        var writable = junction.Fields.Select(f => f.Name)
            .Concat(junction.Relations.Where(r => r.Kind == RelationKind.ManyToOne && r.ForeignKey is not null).Select(r => r.ForeignKey!))
            .Where(name => !serverOwned.Contains(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hidden = junction.Fields.Where(f => f.Hidden).Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fkA = nav.ParentKey;
        var fkB = nav.TargetKey;
        var keys = new[] { fkA, fkB };
        if (writable.Contains(Camel(fkA)) && writable.Contains(Camel(fkB)) && !keys.Any(key => hidden.Contains(Camel(key)))) return;

        var owned = keys.Where(key => serverOwned.Contains(Camel(key))).ToList();
        var listed = keys.Where(key => hidden.Contains(Camel(key)) && !serverOwned.Contains(Camel(key))).ToList();
        throw new MetadataException(
            $"Junction collection '{junction.Name}' (used by '{owner.Name}.{Camel(prop.Name)}') must declare its foreign keys " +
            $"'{fkA}' and '{fkB}' as writable [CmsField]s (e.g. Interface = FieldInterface.Uuid); otherwise items created " +
            "through the API store empty keys." + ServerOwnedKeyReason(junctionType, owned) + HiddenKeyReason(junctionType, listed));
    }

    // Names the junction keys a request body never sets; empty when the keys are only undeclared.
    private static string ServerOwnedKeyReason(Type junctionType, List<string> owned)
    {
        if (owned.Count == 0) return "";
        var verb = owned.Count == 1 ? "is" : "are";
        return $" {KeyNames(junctionType, owned)} {verb} ReadOnly, an audit field or a soft-delete column, which a request body never sets; " +
               "use a property a body can set as the key.";
    }

    // Names the junction keys whose field sets Hidden = true, which the GraphQL inputs do not list.
    private static string HiddenKeyReason(Type junctionType, List<string> hidden)
    {
        if (hidden.Count == 0) return "";
        var verb = hidden.Count == 1 ? "is" : "are";
        return $" {KeyNames(junctionType, hidden)} {verb} Hidden = true, so the GraphQL inputs do not list {(hidden.Count == 1 ? "it" : "them")} " +
               "and a GraphQL create stores an empty key; remove Hidden = true from the key " +
               "(a junction collection is hidden from the sidebar with [CmsCollection(Hidden = true)]).";
    }

    private static string KeyNames(Type junctionType, List<string> keys) =>
        string.Join(" and ", keys.Select(key => $"'{junctionType.Name}.{key}'"));

    /// <summary>
    /// Fail-fast: every M2M junction type — whether it is itself a <c>[CmsCollection]</c> (an exposed
    /// payload junction) or a plain POCO (membership-only) — must declare exactly one
    /// <c>[SugarColumn(IsPrimaryKey = true)]</c> property. <c>ManyToManySync.SyncM2MGenericAsync</c>
    /// resolves the junction's primary key via <c>Columns.Single(c => c.IsPrimarykey)</c> and updates
    /// existing junction rows by that key; a junction with no primary key or a composite one otherwise
    /// throws <see cref="InvalidOperationException"/> at the first M2M write instead of at scan time,
    /// with no startup diagnostic. Runs for both <see cref="ScanTypes"/> and the assembly-based
    /// <see cref="Scan"/> (which delegates to it).
    /// </summary>
    private static void ValidateJunctionPrimaryKeys(List<CollectionMetadata> collections, IEnumerable<Type> types)
    {
        var byName = collections.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var checkedJunctions = new HashSet<Type>();
        foreach (var type in types)
        {
            var owner = byName.GetValueOrDefault(CollectionNameOf(type));
            if (owner is null) continue;
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (NavigateShape.TryOf(prop) is not { IsJunction: true } nav) continue;
                ValidateOneJunctionPrimaryKey(owner, prop, nav, checkedJunctions);
            }
        }
    }

    // Per-relation body of ValidateJunctionPrimaryKeys, extracted verbatim (same conditions, order,
    // and exception message) to keep the caller's cognitive complexity in check.
    private static void ValidateOneJunctionPrimaryKey(
        CollectionMetadata owner, PropertyInfo prop, NavigateShape nav, HashSet<Type> checkedJunctions)
    {
        var junctionType = nav.JunctionType!;
        if (!checkedJunctions.Add(junctionType)) return; // already validated via another owner/relation

        if (KeyLookup.PrimaryKeyProperties(junctionType).Count == 1) return;

        throw new MetadataException(
            $"Junction type '{junctionType.Name}' (used by '{owner.Name}.{Camel(prop.Name)}') must declare exactly one " +
            "[SugarColumn(IsPrimaryKey = true)] property; the M2M sync updates junction rows by primary key.");
    }

    /// <summary>
    /// Fail-fast: a property of a many-to-many junction type that overrides a base property carrying
    /// <c>[SugarColumn]</c> repeats the attribute (<see cref="ColumnOverrideCheck"/>). Runs for both
    /// <see cref="ScanTypes"/> and the assembly-based <see cref="Scan"/> (which delegates to it).
    /// </summary>
    private static void ValidateJunctionColumnOverrides(IEnumerable<Type> types)
    {
        var junctions = types.Where(t => CollectionAttributeOf(t) is not null)
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Select(NavigateShape.TryOf)
            .Where(nav => nav is { IsJunction: true })
            .Select(nav => nav!.JunctionType!)
            .Distinct();
        foreach (var junction in junctions) ColumnOverrideCheck.Require(junction, primaryKeyRuleReports: true);
    }

    /// <summary>
    /// Fail-fast: both keys a many-to-many <c>[Navigate]</c> names must be properties of the junction
    /// type, spelled exactly as the property is. A key that matches no property throws when a link is
    /// written; a key that differs only in case does the same. Runs for both <see cref="ScanTypes"/>
    /// and the assembly-based <see cref="Scan"/> (which delegates to it).
    /// </summary>
    private static void ValidateJunctionKeyProperties(IEnumerable<Type> types)
    {
        foreach (var type in types.Where(t => CollectionAttributeOf(t) is not null))
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                ValidateOneJunctionKeyProperties(prop);
    }

    // Per-property body of ValidateJunctionKeyProperties.
    private static void ValidateOneJunctionKeyProperties(PropertyInfo prop)
    {
        if (prop.GetCustomAttribute<CmsRelationAttribute>() is null || NavigateShape.Of(prop) is not { IsJunction: true } nav) return;
        RequireJunctionKeyProperty(prop, nav.JunctionType!, "parent", nav.ParentKey);
        RequireJunctionKeyProperty(prop, nav.JunctionType!, "target", nav.TargetKey);
    }

    private static void RequireJunctionKeyProperty(PropertyInfo relation, Type junction, string side, string key) =>
        RelationDeclarationCheck.RequireProperty(
            relation, junction, $"the junction {side} key '{key}' in [Navigate]", key);

    /// <summary>
    /// Fail-fast: every <c>[CmsCollection]</c> type has exactly one property marked
    /// <c>[SugarColumn(IsPrimaryKey = true)]</c>, the way SqlSugar reads the mark
    /// (<see cref="KeyLookup.PrimaryKeyProperties"/>). An <c>Id</c> property without the mark is not a
    /// primary key: a create works and every read, update and delete by id throws. Runs for both
    /// <see cref="ScanTypes"/> and the assembly-based <see cref="Scan"/> (which delegates to it).
    /// </summary>
    private static void ValidateCollectionPrimaryKeys(IEnumerable<Type> types)
    {
        foreach (var type in types.Where(t => CollectionAttributeOf(t) is not null))
            RequireOnePrimaryKey(type);
    }

    private static void RequireOnePrimaryKey(Type type)
    {
        var marked = KeyLookup.PrimaryKeyProperties(type);
        if (marked.Count == 1) return;
        if (marked.Count > 1)
            throw new MetadataException(
                $"Collection class '{type.Name}' marks {marked.Count} properties with [SugarColumn(IsPrimaryKey = true)]: " +
                $"{string.Join(", ", marked.Select(p => $"{p.DeclaringType!.Name}.{p.Name}"))}. A collection has one primary key property; " +
                "keep the attribute on one of them.");

        throw new MetadataException(
            $"Collection class '{type.Name}' ({CollectionNameOf(type)}) has no primary key property. " +
            $"Mark one property of {type.Name} with [SugarColumn(IsPrimaryKey = true)]." +
            UnmarkedIdHint(type));
    }

    // An Id that exists without the mark is the likely intent, so the message says why it does not count.
    private static string UnmarkedIdHint(Type type)
    {
        if (KeyLookup.Find(type, KeyLookup.DefaultPrimaryKeyName) is not { } id) return "";

        var declaring = id.DeclaringType!.Name;
        var advice = OverridesMarkedProperty(id)
            ? $"an override of '{id.Name}' must repeat [SugarColumn(IsPrimaryKey = true)]."
            : $"mark '{id.Name}' on '{declaring}' with [SugarColumn(IsPrimaryKey = true)].";
        return $" '{id.Name}' is declared on '{declaring}' but not marked, and an unmarked '{id.Name}' is not a primary key; {advice}";
    }

    // True when a base class marks the property of this name as the primary key.
    private static bool OverridesMarkedProperty(PropertyInfo property) =>
        property.DeclaringType!.BaseType is { } baseType
        && KeyLookup.PrimaryKeyProperties(baseType).Exists(p => p.Name == property.Name);

    /// <summary>
    /// Fail-fast: the key a <c>[CmsRelation]</c> names must have the type of the primary key it points at
    /// (each without <c>Nullable&lt;&gt;</c>): the many-to-one key, the one-to-many child key and both
    /// junction keys. Every path that reads or writes the key handles it as the type of that primary key,
    /// so a key of another type makes an expansion read back empty or an empty list, or throws when the
    /// relation is expanded, a link is written or a target is deleted. The run time resolves a target by
    /// collection name, so a key is compared with the primary key of the scanned collection class the
    /// target's collection name resolves to, and a one-to-many child key is read off that class; a target
    /// whose name is no scanned collection is not compared. Runs for both <see cref="ScanTypes"/> and the
    /// assembly-based <see cref="Scan"/> (which delegates to it).
    /// </summary>
    private static void ValidateRelationKeyTypes(Dictionary<string, Type> collections)
    {
        foreach (var type in collections.Values)
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                ValidateOneRelationKeyTypes(type, prop, collections);
    }

    // Per-property body of ValidateRelationKeyTypes.
    private static void ValidateOneRelationKeyTypes(Type type, PropertyInfo prop, Dictionary<string, Type> collections)
    {
        if (prop.GetCustomAttribute<CmsRelationAttribute>() is null || NavigateShape.Of(prop) is not { } nav) return;
        foreach (var pair in RelationKeyPairs(type, prop, nav, collections))
            RequireKeyType(prop, pair);
    }

    // Target is the scanned collection class whose primary key the key holds. Resolution says how a one-to-many
    // element type led to KeyOwner, or is null.
    private readonly record struct RelationKeyPair(Type KeyOwner, string Key, Type Target, string? Resolution = null);

    // The key holder, the key name and the collection class whose primary key it holds, for each key a
    // relation declares and whose target is a scanned collection.
    private static IEnumerable<RelationKeyPair> RelationKeyPairs(
        Type owner, PropertyInfo prop, NavigateShape nav, Dictionary<string, Type> collections)
    {
        if (!NavigateShape.IsListProperty(prop))
        {
            var target = RelationDeclarationCheck.CollectionClassOf(SingleRelationTarget(prop), collections);
            if (target is not null) yield return new RelationKeyPair(owner, nav.ForeignKey, target);
            yield break;
        }

        var element = prop.PropertyType.GetGenericArguments()[0];
        var elementClass = RelationDeclarationCheck.CollectionClassOf(element, collections);
        if (nav.IsJunction)
        {
            yield return new RelationKeyPair(nav.JunctionType!, nav.ParentKey, owner);
            if (elementClass is not null)
                yield return new RelationKeyPair(nav.JunctionType!, nav.TargetKey, elementClass);
        }
        else
        {
            var resolution = RelationDeclarationCheck.ResolutionNote(element, elementClass);
            yield return new RelationKeyPair(elementClass ?? element, nav.ForeignKey, owner, resolution);
        }
    }

    // The entity a single-entity relation property points at: the property type, or the first generic
    // argument of a generic wrapper, without Nullable<>.
    private static Type SingleRelationTarget(PropertyInfo prop)
    {
        var target = prop.PropertyType.IsGenericType ? prop.PropertyType.GetGenericArguments()[0] : prop.PropertyType;
        return Nullable.GetUnderlyingType(target) ?? target;
    }

    // The key names were checked before this runs, and a scanned collection class has its one primary key.
    private static void RequireKeyType(PropertyInfo relation, RelationKeyPair pair)
    {
        var relationName = RelationDeclarationCheck.RelationName(relation);
        var key = KeyLookup.Require(pair.KeyOwner, pair.Key);
        var primaryKey = KeyLookup.PrimaryKeyProperties(pair.Target)[0];

        var keyType = Nullable.GetUnderlyingType(key.PropertyType) ?? key.PropertyType;
        var primaryKeyType = Nullable.GetUnderlyingType(primaryKey.PropertyType) ?? primaryKey.PropertyType;
        if (keyType == primaryKeyType) return;

        // Named by the type that declares the property: that is the declaration to change.
        var keyName = $"{key.DeclaringType!.Name}.{key.Name}";
        throw new MetadataException(
            $"Relation '{relationName}' uses the key '{keyName}', " +
            $"{ColumnDeclarationCheck.WithArticle(ColumnDeclarationCheck.TypeName(key.PropertyType))} property, " +
            $"but it points at the primary key '{primaryKey.DeclaringType!.Name}.{primaryKey.Name}', " +
            $"{ColumnDeclarationCheck.WithArticle(ColumnDeclarationCheck.TypeName(primaryKey.PropertyType))} property. " +
            (pair.Resolution is null ? "" : $"{pair.KeyOwner.Name} is {pair.Resolution}. ") +
            $"Declare '{keyName}' as {ColumnDeclarationCheck.TypeName(SuggestedKeyType(key.PropertyType, primaryKeyType))}: " +
            "a relation key is read and written as the type of the primary key it points at. " +
            "A column that already exists with another type needs a migration.");
    }

    // The primary key type, kept nullable when the key is, so an optional key stays optional.
    private static Type SuggestedKeyType(Type keyPropertyType, Type primaryKeyType) =>
        Nullable.GetUnderlyingType(keyPropertyType) is not null && primaryKeyType.IsValueType
            ? typeof(Nullable<>).MakeGenericType(primaryKeyType)
            : primaryKeyType;

    // The property marked [SugarColumn(IsPrimaryKey = true)] (the last when several do), else "Id".
    internal static string PrimaryKeyName(Type type) =>
        KeyLookup.PrimaryKeyProperties(type).LastOrDefault()?.Name ?? KeyLookup.DefaultPrimaryKeyName;

    /// <summary>
    /// Single source of every M2M relation's junction payload field list (spec U2b §3.1): once all
    /// collections are known, each relation whose junction is itself a [CmsCollection] gets
    /// <see cref="RelationMetadata.JunctionPayloadFields"/> = the junction's non-system, non-readonly fields
    /// minus the two FKs and the SortField property, in field order, hidden ones included.
    /// <c>RelationshipGraph.JunctionPayloadOf</c> consumes this list instead of re-deriving it. Returns new
    /// records (CollectionMetadata/RelationMetadata are immutable) — collections without any junction
    /// collection relation are returned as-is.
    /// </summary>
    private static List<CollectionMetadata> ResolveJunctionPayloadFields(
        List<CollectionMetadata> collections, IReadOnlyList<Type> types)
    {
        var byName = collections.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var typeByName = types
            .Where(t => CollectionAttributeOf(t) is not null)
            .ToDictionary(CollectionNameOf, StringComparer.OrdinalIgnoreCase);
        return collections
            .Select(c => c.Relations.Any(r => r.JunctionCollection is not null)
                ? c with { Relations = c.Relations.Select(r => WithJunctionPayloadFields(r, typeByName[c.Name], byName)).ToList() }
                : c)
            .ToList();
    }

    private static RelationMetadata WithJunctionPayloadFields(
        RelationMetadata r, Type ownerType, Dictionary<string, CollectionMetadata> byName)
    {
        if (r.JunctionCollection is null || !byName.TryGetValue(r.JunctionCollection, out var junction)) return r;
        var prop = ownerType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .First(p => string.Equals(Camel(p.Name), r.Name, StringComparison.OrdinalIgnoreCase));
        var nav = NavigateShape.Of(prop)!;
        var junctionType = nav.JunctionType!;
        var excluded = new HashSet<string>(StringComparer.Ordinal) { nav.ParentKey, nav.TargetKey };
        if (prop.GetCustomAttribute<CmsRelationAttribute>()?.SortField is { } sortProperty) excluded.Add(sortProperty);
        var props = junctionType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var names = junction.Fields
            .Where(f => !f.IsSystem && !f.ReadOnly)
            .Select(f => (Field: f, Prop: props.FirstOrDefault(p => string.Equals(Camel(p.Name), f.Name, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Prop is not null && !excluded.Contains(x.Prop.Name))
            .Select(x => x.Field.Name)
            .ToList();
        return r with { JunctionPayloadFields = names.Count > 0 ? names : null };
    }

    public static IReadOnlyDictionary<string, EntityDescriptor> ScanDescriptors(IEnumerable<Type> types)
    {
        var map = new Dictionary<string, EntityDescriptor>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in types)
        {
            if (CollectionAttributeOf(type) is null) continue;

            map[CollectionNameOf(type)] = AssemblyLoadFailure.Inspect(type, () => DescribeEntity(type));
        }
        return map;
    }

    private static EntityDescriptor DescribeEntity(Type type)
    {
        var fieldToProp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(prop => prop.Name))
            fieldToProp[Camel(name)] = name;

        // Also map each declared many-to-one relation's local FK (camelCase -> CLR
        // property name) so the WHERE/sort column resolver (ConditionalModelTranslator.Column)
        // can resolve filters like "categoryId" even though the FK carries no [CmsField]
        // (it must NOT be added to meta.Fields: not projected/writable/required).
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.GetCustomAttribute<CmsRelationAttribute>() is null) continue;
            if (NavigateShape.Of(prop) is not { } nav) continue;
            if (NavigateShape.IsListProperty(prop)) continue; // only many-to-one relations have a local FK

            fieldToProp[Camel(nav.ForeignKey)] = nav.ForeignKey;
        }

        return new EntityDescriptor(type, fieldToProp, PrimaryKeyName(type)) { NotNullProperties = NotNullColumns.PropertyNames(type) };
    }

    // The [CmsCollection] lookup runs on every type of a scanned assembly, so an attribute that cannot be
    // resolved is reported with the type and assembly instead of surfacing as a bare loader exception.
    private static CmsCollectionAttribute? CollectionAttributeOf(Type type) =>
        AssemblyLoadFailure.Inspect(type, type.GetCustomAttribute<CmsCollectionAttribute>);

    private static string Camel(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);

    private static readonly Regex ExplicitNamePattern =
        new(@"\A[a-z][A-Za-z0-9]*\z", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// Collection name to CLR type for every <c>[CmsCollection]</c> type in <paramref name="types"/>;
    /// the map <see cref="RelationshipGraph"/> is built from.
    /// </summary>
    public static Dictionary<string, Type> CollectionTypeMap(IEnumerable<Type> types) =>
        types
            .Where(t => CollectionAttributeOf(t) is not null)
            .ToDictionary(CollectionNameOf, t => t, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The collection name of a <c>[CmsCollection]</c> type: the attribute's explicit
    /// <c>Name</c> when set (validated), otherwise the camel-cased CLR type name. Every place that maps a
    /// type to its collection goes through here.
    /// </summary>
    public static string CollectionNameOf(Type type)
    {
        var explicitName = type.GetCustomAttribute<CmsCollectionAttribute>()?.Name;
        if (explicitName is null) return Camel(type.Name);
        if (!ExplicitNamePattern.IsMatch(explicitName))
            throw new MetadataException(
                $"Collection type '{type.Name}' declares the invalid name '{explicitName}'; " +
                "a collection name must match ^[a-z][A-Za-z0-9]*$.");
        return explicitName;
    }

    private static CollectionMetadata BuildCollection(Type type, CmsCollectionAttribute attr)
    {
        FieldDeclarationCheck.RequirePublicInstanceFields(type);
        RelationDeclarationCheck.RequirePublicInstanceRelations(type);
        RelationInheritanceCheck.Require(type);
        ColumnOverrideCheck.Require(type, primaryKeyRuleReports: true);
        FieldInheritanceCheck.Require(type);
        FieldSetterCheck.RequirePublicSetters(type);
        SoftDeleteFieldCheck.Require(type);
        var groups = type.GetCustomAttributes<CmsFieldGroupAttribute>()
            .Select(g => new FieldGroupMetadata(g.Name, g.Label, g.Sort))
            .ToList();

        var isAuditable = typeof(IAuditable).IsAssignableFrom(type);
        var fields = new List<(int order, FieldMetadata field)>();
        var order = 0;
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            order++;
            var fieldAttr = prop.GetCustomAttribute<CmsFieldAttribute>();
            var isAudit = isAuditable && AuditFieldNames.Contains(prop.Name);

            if (fieldAttr is not null)
                fields.Add((order, BuildField(prop, fieldAttr, isColumn: true)));
            else if (isAudit)
                fields.Add((order, BuildSystemField(prop)));
            // properties with neither [CmsField] nor audit convention are ignored
        }

        var (translation, translatableFields) = ScanTranslations(type);
        foreach (var tf in translatableFields) fields.Add((++order, tf));

        foreach (var (_, field) in fields)
            // A JSON-column aggregate lives on the parent entity; translating it is not supported.
            if (field.Translatable && FieldInterfaceSets.JsonColumnInterfaces.Contains(field.Interface))
                throw new MetadataException(
                    $"Field '{field.Name}' uses interface '{field.Interface}', which cannot be translatable.");

        var ordered = fields
            .OrderBy(f => f.field.Sort)
            .ThenBy(f => f.order)
            .Select(f => f.field)
            .ToList();

        var name = CollectionNameOf(type);
        var defaultDisplay = attr.DefaultDisplayField is null ? null : Camel(attr.DefaultDisplayField);
        if (defaultDisplay is not null && ordered.All(f => f.Name != defaultDisplay))
            throw new MetadataException(
                $"Collection '{name}' DefaultDisplayField '{attr.DefaultDisplayField}' is not a known field.");

        var softDelete = typeof(Struo.Domain.Auditing.ISoftDeletable).IsAssignableFrom(type);
        return new CollectionMetadata
        {
            Name = name,
            Label = attr.Label,
            Icon = attr.Icon,
            Group = attr.Group,
            DefaultDisplayField = defaultDisplay,
            AdminOnly = attr.AdminOnly,
            Hidden = attr.Hidden,
            Creatable = attr.Creatable,
            Revisions = attr.Revisions,
            SoftDelete = softDelete,
            FieldGroups = groups,
            Fields = ordered,
            Relations = WithServerOwnedKeysLocked(ScanRelations(type), ordered, softDelete),
            Translation = translation
        };
    }

    // A ManyToOne relation whose foreign key is a ReadOnly or audit field, or a soft-delete column, is never
    // written by the server, so it is reported as not editable.
    private static List<RelationMetadata> WithServerOwnedKeysLocked(
        IReadOnlyList<RelationMetadata> relations, IReadOnlyList<FieldMetadata> fields, bool softDelete)
    {
        var serverOwned = CollectionMetadata.ServerOwnedKeyNames(fields, softDelete);
        return relations
            .Select(r => r is { Kind: RelationKind.ManyToOne, ForeignKey: { } fk } && serverOwned.Contains(fk)
                ? r with { Editable = false }
                : r)
            .ToList();
    }

    /// <summary>
    /// Scans <paramref name="type"/> for a <c>[CmsTranslations(typeof(T))]</c> property. When present,
    /// validates the sidecar translation entity (Id PK, <c>{Parent}Id</c> FK, string <c>Locale</c>,
    /// at least one <c>[CmsField]</c>) and returns its <see cref="TranslationMetadata"/> together with
    /// the translatable fields (built from T's <c>[CmsField]</c>s, marked <c>Translatable=true</c>)
    /// to be merged into the parent collection's field list. Throws <see cref="MetadataException"/>
    /// on any violation (fail-fast at scan).
    /// </summary>
    private static (TranslationMetadata? meta, List<FieldMetadata> translatableFields) ScanTranslations(Type type)
    {
        var prop = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(p => p.GetCustomAttribute<CmsTranslationsAttribute>() is not null);
        if (prop is null) return (null, []);

        var tType = prop.GetCustomAttribute<CmsTranslationsAttribute>()!.TranslationEntityType;
        FieldDeclarationCheck.RequirePublicInstanceFields(tType);
        ColumnOverrideCheck.Require(tType, primaryKeyRuleReports: false);
        FieldInheritanceCheck.Require(tType);
        TranslationReadOnlyCheck.Require(tType);
        FieldSetterCheck.RequireSetters(tType);
        var tProps = tType.GetProperties(BindingFlags.Public | BindingFlags.Instance);

        var hasId = tProps.Any(p => string.Equals(p.Name, "Id", StringComparison.Ordinal));
        var fkName = type.Name + "Id";   // convention {Parent}Id
        var fkProp = tProps.FirstOrDefault(p => string.Equals(p.Name, fkName, StringComparison.Ordinal));
        var localeProp = tProps.FirstOrDefault(p =>
            string.Equals(p.Name, "Locale", StringComparison.Ordinal) && p.PropertyType == typeof(string));
        var fieldProps = tProps.Where(p => p.GetCustomAttribute<CmsFieldAttribute>() is not null).ToList();

        if (!hasId)
            throw new MetadataException($"Translation entity '{tType.Name}' must have an 'Id' primary key.");
        if (fkProp is null)
            throw new MetadataException($"Translation entity '{tType.Name}' must have foreign key '{fkName}'.");
        if (localeProp is null)
            throw new MetadataException($"Translation entity '{tType.Name}' must have a string 'Locale' property.");
        if (fieldProps.Count == 0)
            throw new MetadataException($"Translation entity '{tType.Name}' must declare at least one [CmsField].");

        var fields = fieldProps
            .Select(p => BuildField(p, p.GetCustomAttribute<CmsFieldAttribute>()!, isColumn: true) with { Translatable = true })
            .ToList();

        var notNull = NotNullColumns.WithStartsNull(tType, fieldProps);
        var meta = new TranslationMetadata
        {
            TranslationEntityType = tType,
            ForeignKeyProperty = fkName,
            LocaleProperty = "Locale",
            Fields = fields.Select(f => f.Name).ToList(),
            NotNullFields = fieldProps.Where(notNull.ContainsKey)
                .ToDictionary(p => Camel(p.Name), p => notNull[p], StringComparer.OrdinalIgnoreCase)
        };
        return (meta, fields);
    }

    // A MaxLength wider than the column would pass validation and not fit the column. An ignored
    // property has no column.
    private static void RequireFitsColumn(PropertyInfo prop, int declared, int? columnWidth)
    {
        if (columnWidth is not { } width || declared <= width) return;
        if (prop.GetCustomAttribute<SugarColumn>() is { IsIgnore: true }) return;
        throw new MetadataException(
            $"Field '{prop.DeclaringType?.Name}.{prop.Name}' declares MaxLength {declared} but its column is " +
            $"{width} wide. Lower MaxLength to {width} or less, or widen the column with " +
            "[SugarColumn(Length = n)] or [ColumnShape(ColumnShape.LongText)]; " +
            "if the table already exists with the narrower column, widening it also takes a migration.");
    }

    /// <summary>
    /// Whether a field's column holds text: a <c>string</c> property, a multi-value interface, a structured
    /// type (which the framework stores as JSON, as on a <c>Hidden</c> field), or
    /// <c>[SugarColumn(IsJson = true)]</c>. The query translator reaches the same answer from the ORM's
    /// column info; <c>TextColumnAgreementTests</c> pins that the two agree.
    /// </summary>
    internal static bool IsTextColumn(PropertyInfo prop, FieldInterface fieldInterface) =>
        prop.PropertyType == typeof(string)
        || FieldInterfaceSets.JsonColumnInterfaces.Contains(fieldInterface)
        || prop.GetCustomAttribute<SugarColumn>() is { IsJson: true }
        || StructuredType.Is(prop.PropertyType);

    // Search matches text with a text operator, which no other column type accepts. A Repeater
    // sub-field is no column and is never searched, and neither is a field marked Hidden or one with the Password interface.
    private static void RequireTextColumnForSearch(PropertyInfo prop, CmsFieldAttribute attr, bool isColumn)
    {
        if (!attr.Searchable) return;
        var name = $"{prop.DeclaringType?.Name}.{prop.Name}";
        if (!isColumn)
            throw new MetadataException(
                $"Field '{name}' is a Repeater sub-field marked Searchable, but a sub-field has no column of its " +
                "own and is never searched. Remove Searchable = true from it.");
        if (attr.Hidden)
            throw new MetadataException(
                $"Field '{name}' is marked both Hidden and Searchable, but a hidden field is never searched. " +
                "Remove Hidden = true or Searchable = true from it.");
        if (attr.Interface == FieldInterface.Password)
            throw new MetadataException(
                $"Field '{name}' has the Password interface and is marked Searchable, but a Password field is never searched. " +
                "Remove Searchable = true from it.");
        if (IsTextColumn(prop, attr.Interface)) return;
        throw new MetadataException(
            $"Field '{name}' is Searchable but its column is {TypeLabel(prop.PropertyType)}: search matches " +
            "text only. Remove Searchable = true from it, or make the property a string.");
    }

    // A property with [SugarColumn(IsIgnore = true)] has no column, so a declaration that asks the
    // database to search or order by it can never be honored.
    private static void RequireNoColumnQueryDeclaration(PropertyInfo prop, CmsFieldAttribute attr)
    {
        if (attr.Searchable) throw NoColumnDeclaration(prop, "Searchable", "searched");
        if (attr.Sortable) throw NoColumnDeclaration(prop, "Sortable", "sorted");
    }

    private static MetadataException NoColumnDeclaration(PropertyInfo prop, string declaration, string verb) =>
        new($"Field '{prop.DeclaringType?.Name}.{prop.Name}' is marked {declaration} but also [SugarColumn(IsIgnore = true)]: " +
            $"it has no column, so it cannot be {verb}. " +
            $"Remove {declaration} = true from it, or remove IsIgnore so it is stored in a column.");

    internal static string TypeLabel(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner) return TypeLabel(inner) + "?";
        if (type.IsGenericType)
            return type.Name[..type.Name.IndexOf('`')] + "<" + string.Join(", ", type.GetGenericArguments().Select(TypeLabel)) + ">";
        if (type == typeof(int)) return "int";
        if (type == typeof(long)) return "long";
        if (type == typeof(short)) return "short";
        if (type == typeof(byte)) return "byte";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(decimal)) return "decimal";
        if (type == typeof(double)) return "double";
        if (type == typeof(float)) return "float";
        if (type == typeof(string)) return "string";
        return type.Name;
    }

    // MultiSelect and CheckboxGroup validate every value against the options, so without any they
    // reject all input.
    private static void RequireOptionsForChoice(PropertyInfo prop, CmsFieldAttribute attr, IReadOnlyList<FieldOption>? options)
    {
        if (attr.Interface is not (FieldInterface.MultiSelect or FieldInterface.CheckboxGroup)) return;
        if (options is { Count: > 0 }) return;
        if (prop.GetCustomAttribute<SugarColumn>() is { IsIgnore: true }) return;
        var lack = options is null ? "no [CmsOptions]" : "a [CmsOptions] that lists no value";
        throw new MetadataException(
            $"Field '{prop.DeclaringType?.Name}.{prop.Name}' has Interface = {attr.Interface} but {lack}, " +
            "so every value would be rejected as not one of its options. " +
            "Add [CmsOptions(\"value:Label\", ...)] listing the allowed values.");
    }

    // isColumn is false for a Repeater sub-field, which lives inside its parent's JSON value.
    private static FieldMetadata BuildField(PropertyInfo prop, CmsFieldAttribute attr, bool isColumn)
    {
        IReadOnlyList<FieldOption>? options = null;
        var optionsAttr = prop.GetCustomAttribute<CmsOptionsAttribute>();
        if (optionsAttr is not null)
        {
            if (!OptionInterfaces.Contains(attr.Interface))
                throw new MetadataException(
                    $"Field '{prop.DeclaringType?.Name}.{prop.Name}' has [CmsOptions] " +
                    $"but interface '{attr.Interface}' is not an option type.");
            options = ParseOptions(prop, optionsAttr);
        }

        // A Repeater sub-field has no column of its own, so its column declarations mean nothing.
        if (isColumn) ColumnDeclarationCheck.Require(prop, attr);
        RequireOptionsForChoice(prop, attr, options);

        if (attr.MaxLength < 0)
            throw new MetadataException(
                $"Field '{prop.DeclaringType?.Name}.{prop.Name}' has a MaxLength that is negative.");
        if (attr.MaxLength > 0 && prop.PropertyType != typeof(string))
            throw new MetadataException(
                $"Field '{prop.DeclaringType?.Name}.{prop.Name}' declares MaxLength but is not a string property.");

        var hasNoColumn = prop.GetCustomAttribute<SugarColumn>() is { IsIgnore: true };
        var ignored = isColumn && hasNoColumn;
        if (ignored) RequireNoColumnQueryDeclaration(prop, attr);
        RequireTextColumnForSearch(prop, attr, isColumn);

        // Without an explicit MaxLength a string field is limited to its column's width, if it has one.
        var columnWidth = StringColumnWidth.Of(prop);
        if (isColumn) RequireFitsColumn(prop, attr.MaxLength, columnWidth);
        int? maxLength = attr.MaxLength > 0 ? attr.MaxLength : columnWidth;

        IReadOnlyList<FieldMetadata>? childFields = null;
        if (attr.Interface == FieldInterface.Repeater)
            childFields = BuildRepeaterChildFields(prop, !hasNoColumn);

        return new FieldMetadata
        {
            Name = Camel(prop.Name),
            Label = attr.Label ?? prop.Name,
            Interface = attr.Interface,
            Required = attr.Required,
            Searchable = attr.Searchable,
            Sortable = attr.Sortable,
            Ignored = ignored,
            ReadOnly = attr.ReadOnly,
            Hidden = attr.Hidden,
            Translatable = attr.Translatable,
            Sort = attr.Sort,
            HelpText = attr.HelpText,
            Group = attr.Group,
            MaxLength = maxLength,
            Options = options,
            Fields = childFields,
            IsSystem = false
        };
    }

    /// <summary>
    /// Resolves a Repeater's child-object sub-field schema by recursing into the element type of its
    /// <c>List&lt;TChild&gt;</c> property. Each sub-property carrying <c>[CmsField]</c> is scanned with
    /// the same <see cref="BuildField"/> logic; the sub-field interface must be in
    /// <see cref="RepeaterAllowedInterfaces"/> and must not be translatable. Fails fast on any
    /// violation of these guards.
    /// </summary>
    private static List<FieldMetadata> BuildRepeaterChildFields(PropertyInfo prop, bool checkTypes)
    {
        var t = prop.PropertyType;
        var isList = t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>);
        var childType = isList ? t.GetGenericArguments()[0] : null;
        if (childType is null || !childType.IsClass || childType == typeof(string))
            throw new MetadataException(
                $"Repeater field '{Camel(prop.Name)}' must be a List<T> of a child object type.");

        FieldDeclarationCheck.RequirePublicInstanceFields(childType);
        FieldInheritanceCheck.Require(childType);
        FieldSetterCheck.RequireRowSetters(childType);
        FieldSetterCheck.RequireReadOnlyRowFieldsUnbound(childType, Camel(prop.Name));
        var subProps = childType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<CmsFieldAttribute>() is not null)
            .ToList();
        if (subProps.Count == 0)
            throw new MetadataException(
                $"Repeater field '{Camel(prop.Name)}' child type '{childType.Name}' must declare at least one [CmsField].");

        var fields = new List<FieldMetadata>();
        foreach (var sub in subProps)
        {
            var subAttr = sub.GetCustomAttribute<CmsFieldAttribute>()!;
            if (!RepeaterAllowedInterfaces.Contains(subAttr.Interface))
                throw new MetadataException(
                    $"Repeater field '{Camel(prop.Name)}' sub-field '{Camel(sub.Name)}' uses interface " +
                    $"'{subAttr.Interface}', which is not allowed inside a Repeater.");
            if (subAttr.Translatable)
                throw new MetadataException(
                    $"Repeater field '{Camel(prop.Name)}' sub-field '{Camel(sub.Name)}' cannot be translatable.");
            if (checkTypes)
            {
                var repeater = $"{prop.DeclaringType?.Name}.{prop.Name}";
                ColumnDeclarationCheck.RequireSubFieldType(sub, subAttr, repeater);
                RepeaterSubFieldNullabilityCheck.Require(childType, sub, repeater);
            }
            fields.Add(BuildField(sub, subAttr, isColumn: false));
        }
        return fields;
    }

    private static List<FieldOption> ParseOptions(PropertyInfo prop, CmsOptionsAttribute attr)
    {
        var list = new List<FieldOption>();
        foreach (var entry in attr.Options)
        {
            var idx = entry.IndexOf(':');
            var value = idx < 0 ? entry : entry[..idx];
            if (string.IsNullOrWhiteSpace(value))
                throw new MetadataException(
                    $"Field '{prop.DeclaringType?.Name}.{prop.Name}' has malformed [CmsOptions] entry '{entry}' (value is required).");
            if (idx < 0)
            {
                // No colon: label defaults to the value ("draft" => value=label="draft").
                list.Add(new FieldOption(entry, entry));
                continue;
            }
            var label = entry[(idx + 1)..];
            list.Add(new FieldOption(value, string.IsNullOrWhiteSpace(label) ? value : label));
        }
        return list;
    }

    private static FieldMetadata BuildSystemField(PropertyInfo prop) => new()
    {
        Name = Camel(prop.Name),
        Label = prop.Name,
        Interface = prop.PropertyType == typeof(DateTime) || prop.PropertyType == typeof(DateTime?)
            ? FieldInterface.DateTime
            : FieldInterface.Text,
        ReadOnly = true,
        IsSystem = true,
        Hidden = false,
        Sort = 1000
    };

    // ── Relation scanning ────────────────────────────────────────────────────

    /// <summary>
    /// Scans the properties of <paramref name="type"/> that carry <c>[CmsRelation]</c> and returns a
    /// <see cref="RelationMetadata"/> for each.
    /// </summary>
    /// <remarks>
    /// SqlSugar's <c>Navigate</c> attribute exposes no public properties, so its data is read from
    /// the constructor arguments (<see cref="NavigateShape"/>). A <c>[CmsRelation]</c> property with an
    /// unsupported <c>[Navigate]</c> or with none throws <see cref="MetadataException"/>; a
    /// <c>[Navigate]</c> without <c>[CmsRelation]</c> is not a relation and is skipped.
    /// </remarks>
    public static IReadOnlyList<RelationMetadata> ScanRelations(Type type)
    {
        RelationDeclarationCheck.RequirePublicInstanceRelations(type);
        RelationInheritanceCheck.Require(type);
        var list = new List<RelationMetadata>();
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            // Only a [CmsRelation] property is read, and it needs a [Navigate].
            var rel = prop.GetCustomAttribute<CmsRelationAttribute>();
            if (rel is null) continue;
            var nav = NavigateShape.Of(prop) ?? throw NavigateShape.Missing(prop);

            var isCollection = NavigateShape.IsListProperty(prop);

            Type target;
            RelationKind kind;
            string? fk = null;
            string? junctionCollection = null;

            if (isCollection)
            {
                target = prop.PropertyType.GetGenericArguments()[0];
                kind = nav.IsJunction
                    ? RelationKind.ManyToMany
                    : RelationKind.OneToMany;
                if (kind == RelationKind.OneToMany)
                    // Reverse FK on the child entity (mirrors RelationshipGraph's
                    // ReverseForeignKeyProperty) so the frontend RelatedList knows
                    // which column to filter the child collection by.
                    fk = Camel(nav.ForeignKey);
                else if (nav.JunctionType!.GetCustomAttribute<CmsCollectionAttribute>() is not null)
                    // The M2M junction is itself a [CmsCollection]: its non-FK, non-sort fields are
                    // payload the API reads/writes alongside the relation (see RelationshipGraph).
                    junctionCollection = CollectionNameOf(nav.JunctionType!);
            }
            else
            {
                target = SingleRelationTarget(prop);
                kind = RelationKind.ManyToOne;
                fk = Camel(nav.ForeignKey);
            }

            list.Add(new RelationMetadata
            {
                Name = Camel(prop.Name),
                Label = prop.Name,
                Kind = kind,
                TargetCollection = CollectionNameOf(target),
                Interface = rel.Interface,
                ForeignKey = fk,
                DisplayTemplate = rel.DisplayTemplate,
                PickerQuery = rel.PickerQuery,
                OnDelete = rel.OnDelete,
                Editable = rel.Editable,
                HelpText = rel.HelpText,
                SelfReferencing = target == type,
                JunctionCollection = junctionCollection,
                SortField = kind == RelationKind.ManyToMany && rel.SortField is not null ? Camel(rel.SortField) : null
            });
        }
        return list;
    }
}
