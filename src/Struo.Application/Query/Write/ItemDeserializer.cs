// src/Struo.Application/Query/Write/ItemDeserializer.cs
using System.Text.Json;
using Struo.Application.Serialization;
using Struo.Application.Metadata;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;
using Struo.Domain.Query;

namespace Struo.Application.Query;

/// <summary>
/// Binds a request body into a parent entity and runs the full write-side field validation /
/// normalization pipeline (RichText sanitize, Required, MaxLength, and the per-interface validator
/// phases). Extracted verbatim from <see cref="ItemService"/>; the phase ORDER is observable
/// (exception precedence) and preserved exactly.
/// </summary>
public sealed class ItemDeserializer(IEntityRegistry registry, IM2MDescriptorSource m2mSource, RichTextCleaner richText)
{
    private const string UnparsableBody = "Request body could not be parsed.";

    internal static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new UtcDateTimeJsonConverter() },
    };

    private readonly FieldValidatorRegistry validatorRegistry = new();

    /// <summary>
    /// Binds a request body for a CREATE, deferring the scalar Required
    /// check: <see cref="ItemService"/> runs the write interceptors' <c>BeforeWriteAsync</c> first, so an
    /// interceptor can fill a Required field, then calls <see cref="EnforceRequiredFields"/> itself. The
    /// per-interface validators still run for every field, so a Required list-type field is checked here.
    /// </summary>
    public object DeserializeForCreate(string collection, JsonElement body, CollectionMetadata meta) =>
        DeserializeCore(collection, body, meta, isCreate: true, onlyFields: null);

    /// <summary>
    /// Binds a request body for an UPDATE — same allowlist, JSON-field, RichText, MaxLength and
    /// per-interface validation as <see cref="DeserializeForCreate"/>, but WITHOUT the Required check:
    /// <see cref="ItemService.UpdateCoreAsync"/> is a merge that only overlays fields the client
    /// actually sent, so a Required field this body omits must not fail here — it fails, if at
    /// all, once the caller re-runs <see cref="EnforceRequiredFields"/> against the merged entity.
    /// </summary>
    public object DeserializeForUpdate(string collection, JsonElement body, CollectionMetadata meta) =>
        DeserializeCore(collection, body, meta, isCreate: false, onlyFields: null);

    /// <summary>
    /// Binds a partial object — used for M2M junction payload — through the same allowlist, JSON-field,
    /// RichText, MaxLength and per-interface validation as <see cref="DeserializeForCreate"/>, but only for the
    /// camelCase fields in <paramref name="onlyFields"/> that are present in <paramref name="body"/>, and
    /// without Required checks (absent payload fields keep their stored value). Returns CLR property name → value.
    /// </summary>
    public IReadOnlyDictionary<string, object?> DeserializePartial(
        string collection, JsonElement body, CollectionMetadata meta, IReadOnlySet<string> onlyFields)
    {
        var d = registry.Get(collection) ?? throw new CollectionNotFoundException(collection);
        var entity = DeserializeCore(collection, body, meta, isCreate: false, onlyFields);
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (body.ValueKind != JsonValueKind.Object) return result;

        var presentNames = PresentNames(body);
        foreach (var name in onlyFields)
        {
            if (!presentNames.Contains(name)) continue;
            if (!d.FieldToProperty.TryGetValue(name, out var prop)) continue;
            var pi = d.Properties.GetValueOrDefault(prop);
            if (pi is not { CanWrite: true }) continue;
            result[prop] = pi.GetValue(entity);
        }
        return result;
    }

    private object DeserializeCore(
        string collection, JsonElement body, CollectionMetadata meta, bool isCreate,
        IReadOnlySet<string>? onlyFields)
    {
        var d = registry.Get(collection) ?? throw new CollectionNotFoundException(collection);

        var stripNames = ComputeStripNames(collection, meta, body, onlyFields);
        var entity = DeserializeEntity(d, body, stripNames);

        SetJsonFieldRawText(meta, body, d, entity);
        ClearSystemReadOnlyFields(meta, d, entity, isCreate);
        SanitizeRichTextFields(meta, d, entity);

        // The scalar Required check is not run here: ItemService runs it (create after BeforeWrite,
        // update against the merged entity), and a partial bind never runs it — a junction payload
        // object only sets the fields it names, so absent payload fields keep their stored value.
        EnforceMaxLength(meta, d, entity);

        // For an update or partial bind, gate the per-interface
        // validators on body presence too: an omitted field is never overlaid by the caller
        // (ItemService.UpdateCoreAsync's bodyKeys merge, or DeserializePartial's own
        // onlyFields∩presence extraction), so validating/normalizing it here is pointless — and
        // for a Required list-type field (Files/KeyValue/MultiSelect/CheckboxGroup/Tags/Repeater)
        // it's actively wrong: the freshly-deserialized entity holds an EMPTY list/map for a field
        // the body never mentioned, and each validator's own unconditional Required check would
        // reject that exactly as if the client had explicitly wiped it. A field the body DOES send
        // — including an explicit "[]"/"{}" — still runs its full validator and can still fail
        // Required; only "never mentioned" is exempt. A create validates every
        // field regardless of presence, so a Required list-type field is checked here.
        RunPerInterfaceValidators(meta, d, entity, isCreate ? null : PresentNames(body));

        return entity;
    }

    // OrdinalIgnoreCase set of body property names actually sent (empty when body isn't an
    // object). JsonElement.TryGetProperty is case-sensitive; field names and onlyFields compare
    // OrdinalIgnoreCase, so "is this field present in body" must match that same way. Internal so
    // ItemService.UpdateCoreAsync's own bodyKeys can share this exact construction rather than
    // keeping a second copy that could silently drift from this one.
    internal static HashSet<string> PresentNames(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object
            ? body.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    // Strip M2M relation keys (e.g. "tags": [1,2]) from the body before deserializing into the
    // entity type — those keys hold id arrays, not nested objects, so JSON deserialization would
    // fail trying to convert a long into the target entity type. Also strips the translation
    // sidecar payload, Json-interface fields (bound from raw text below instead), and — via the
    // allowlist — any key metadata never declared as writable.
    private HashSet<string> ComputeStripNames(
        string collection, CollectionMetadata meta, JsonElement body, IReadOnlySet<string>? onlyFields)
    {
        var stripNames = m2mSource.M2MDescriptors(collection)
            .Select(r => r.RelationName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The translation sidecar payload ("translations": { locale: {...} }) is not a parent
        // property — strip it so deserialization into the parent entity doesn't choke on it.
        if (meta.Translation is not null) stripNames.Add("translations");

        // Json fields carry an arbitrary JSON object/array/scalar; binding that into their string
        // property would make System.Text.Json throw. Strip them here and set the raw text below.
        foreach (var jsonField in meta.Fields.Where(f => f.Interface == FieldInterface.Json))
            stripNames.Add(jsonField.Name);

        var allowedKeys = ComputeAllowedKeys(meta, onlyFields);
        if (body.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in body.EnumerateObject().Select(p => p.Name).Where(n => !allowedKeys.Contains(n)))
                stripNames.Add(name);
        }
        return stripNames;
    }

    // Allowlist everything else: only declared, writable [CmsField]s and the foreign keys of
    // declared ManyToOne relations that are not ReadOnly or system fields may bind directly into
    // the CLR entity. Without this, deserializing straight into the whole entity type lets a
    // client set anything the CLR type exposes but metadata never declared — the primary key, the
    // optimistic-concurrency Version, the soft-delete markers, or a fork's own undeclared property —
    // none of which carry [CmsField] and so none of which are covered by the IsSystem/ReadOnly
    // strip loop below. This mirrors the allowlist ItemService.UpdateCoreAsync already applies on
    // update (fields + M2O FKs actually present in the body); unknown keys are silently ignored
    // here too, not rejected with a 400.
    private static HashSet<string> ComputeAllowedKeys(CollectionMetadata meta, IReadOnlySet<string>? onlyFields)
    {
        var locked = ServerOwnedFieldNames(meta);
        var allowedKeys = meta.Fields.Select(f => f.Name)
            .Concat(meta.Relations
                .Where(r => r.Kind == RelationKind.ManyToOne && r.ForeignKey is not null)
                .Select(r => r.ForeignKey!))
            .Where(name => !locked.Contains(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (onlyFields is not null) allowedKeys.IntersectWith(onlyFields);
        return allowedKeys;
    }

    /// <summary>
    /// The names of the system and <c>ReadOnly</c> fields and the soft-delete columns of a soft-deletable
    /// collection (<see cref="CollectionMetadata.ServerOwnedKeyNames()"/>). A body never sets one, including a name
    /// that is also the foreign key of a ManyToOne relation: the allow-list and the update overlay both skip them.
    /// </summary>
    internal static IReadOnlySet<string> ServerOwnedFieldNames(CollectionMetadata meta) => meta.ServerOwnedKeyNames();

    private static object DeserializeEntity(EntityDescriptor d, JsonElement body, HashSet<string> stripNames)
    {
        if (stripNames.Count == 0) return DeserializeElement(body, d.EntityType);

        // Parse into a using-scoped document so the ArrayPool buffer is returned promptly.
        using var stripped = JsonDocument.Parse(JsonBodyUtil.StripKeys(body, stripNames));
        return DeserializeElement(stripped.RootElement, d.EntityType);
    }

    private static object DeserializeElement(JsonElement element, Type entityType)
    {
        try
        {
            return element.Deserialize(entityType, JsonOpts)
                   ?? throw new QueryException(UnparsableBody);
        }
        catch (JsonException ex)
        {
            // A field's JSON value is the wrong shape for its bound property (e.g. "" into an int?, a
            // number into a string, an object into a KeyValue entry). System.Text.Json reports the JSON
            // path of the offending token ("$.weight", "$.faqs[0].answer"); surface it so the client can
            // name the field instead of guessing from a body-wide message. Path is null for structural
            // errors (truncated body) — keep the generic message there.
            throw FieldFromJsonPath(ex.Path) is { } field
                ? FieldValueRules.FieldError(TopLevelField(field), $"Field '{field}' has an invalid value.")
                : new QueryException(UnparsableBody);
        }
    }

    // System.Text.Json's JsonException.Path is "$" for the document root and "$.foo"/"$.faqs[0].answer"
    // for a nested token — strip the leading "$." so the field name reads the way every other
    // per-field message in this codebase does ("Field 'weight' has an invalid value.", not
    // "Field '$.weight' ..."). Null/empty/root-only paths carry no field to name.
    internal static string? FieldFromJsonPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path == "$") return null;
        return path.StartsWith("$.", StringComparison.Ordinal) ? path[2..] : path;
    }

    // The body property a nested path starts at ("faqs[0].answer" -> "faqs"): the field a client attaches the error to.
    private static string TopLevelField(string path)
    {
        var end = path.IndexOfAny(['.', '[']);
        return end < 0 ? path : path[..end];
    }

    // Set each Json field's string property from the original body's raw text (stripped above).
    // Present + non-null => store the raw JSON text; absent or explicit JSON null => leave null.
    // System and ReadOnly fields never take body text.
    private static void SetJsonFieldRawText(CollectionMetadata meta, JsonElement body, EntityDescriptor d, object entity)
    {
        foreach (var fieldName in meta.Fields.Where(f => f.Interface == FieldInterface.Json && !f.Translatable && !f.IsSystem && !f.ReadOnly).Select(f => f.Name))
        {
            if (!d.FieldToProperty.TryGetValue(fieldName, out var prop)) continue;
            var pi = d.Properties.GetValueOrDefault(prop);
            if (pi is not { CanWrite: true } || pi.PropertyType != typeof(string)) continue;
            if (body.ValueKind == JsonValueKind.Object
                && body.TryGetProperty(fieldName, out var el)
                && el.ValueKind != JsonValueKind.Null)
            {
                pi.SetValue(entity, el.GetRawText());
            }
        }
    }

    // System fields (audit columns and identity are owned by AOP) and, on an update or partial bind, read-only
    // fields are nulled where the property can hold null. A create never writes a non-system read-only field,
    // so it keeps the class initial value.
    private static void ClearSystemReadOnlyFields(
        CollectionMetadata meta, EntityDescriptor d, object entity, bool isCreate)
    {
        foreach (var field in meta.Fields.Where(f => f.IsSystem || (f.ReadOnly && !isCreate)))
        {
            if (!d.FieldToProperty.TryGetValue(field.Name, out var prop)) continue;
            var pi = d.Properties.GetValueOrDefault(prop);
            if (pi is not { CanWrite: true }) continue;
            var canBeNull = !pi.PropertyType.IsValueType || Nullable.GetUnderlyingType(pi.PropertyType) is not null;
            if (canBeNull) pi.SetValue(entity, null);
        }
    }

    // Sanitize non-translatable RichText field values on the entity before required validation,
    // so stored HTML is XSS-clean and a blank editor document is treated as missing.
    private void SanitizeRichTextFields(CollectionMetadata meta, EntityDescriptor d, object entity)
    {
        foreach (var field in meta.Fields.Where(f => f.Interface == FieldInterface.RichText && !f.Translatable))
        {
            if (!d.FieldToProperty.TryGetValue(field.Name, out var prop)) continue;
            var pi = d.Properties.GetValueOrDefault(prop);
            if (pi is not { CanWrite: true } || pi.PropertyType != typeof(string)) continue;
            if (pi.GetValue(entity) is string raw)
                pi.SetValue(entity, richText.Sanitize(raw));
        }
    }

    // required validation — skip translatable fields (they live on the sidecar entity and are
    // validated per-locale in SyncTranslationsAsync, not on the parent). Called only by ItemService,
    // for create and update, against the merged entity after the write interceptors' BeforeWriteAsync —
    // an update only fails Required when the client explicitly wipes the field (null/blank/Guid.Empty),
    // never merely by omitting it. A property whose column is NOT NULL and whose value is null then
    // fails with the same message.
    // A create passes the keys its body sent (sentKeys): a Required non-nullable value-type field the body did not
    // send, and that is still the type's default here, is missing. Server-owned fields are exempt: a body cannot
    // send them. An update passes null: an omitted key keeps the stored value.
    internal static void EnforceRequiredFields(
        CollectionMetadata meta, EntityDescriptor d, object entity, IReadOnlySet<string>? sentKeys = null)
    {
        var serverOwned = sentKeys is null ? null : ServerOwnedFieldNames(meta);
        foreach (var fieldName in meta.Fields.Where(f => f.Required && !f.Translatable).Select(f => f.Name))
        {
            var pi = d.FieldToProperty.TryGetValue(fieldName, out var prop) ? d.Properties.GetValueOrDefault(prop) : null;
            var value = pi?.GetValue(entity);
            FieldValueRules.RequireParent(fieldName, value);
            if (pi is not null && sentKeys is not null && !serverOwned!.Contains(fieldName)
                && FieldValueRules.IsUnsentDefault(pi.PropertyType, value, sentKeys.Contains(fieldName)))
                throw FieldValueRules.RequiredError(fieldName);
        }

        // After every Required check, so a Required field keeps its place in the error order.
        foreach (var fieldName in meta.Fields.Where(f => !f.Translatable && !f.IsSystem && !f.ReadOnly).Select(f => f.Name))
        {
            if (!d.FieldToProperty.TryGetValue(fieldName, out var prop) || !d.NotNullProperties.Contains(prop)) continue;
            FieldValueRules.RequireNotNull(fieldName, d.Properties.GetValueOrDefault(prop)?.GetValue(entity));
        }
    }

    // Max length: the field's declared MaxLength, which defaults to its column width. Runs after
    // RichText sanitization so the stored value is what gets measured.
    private static void EnforceMaxLength(CollectionMetadata meta, EntityDescriptor d, object entity)
    {
        foreach (var field in meta.Fields.Where(f => f.MaxLength is > 0 && !f.Translatable))
        {
            var pi = d.FieldToProperty.TryGetValue(field.Name, out var prop) ? d.Properties.GetValueOrDefault(prop) : null;
            if (pi?.GetValue(entity) is string value)
                FieldValueRules.CheckMaxLengthParent(field.Name, field.MaxLength!.Value, value);
        }
    }

    // Per-interface validator phases (multi-value → KeyValue → Files → Repeater). Each phase
    // iterates meta.Fields in declaration order, skips Translatable, resolves the property exactly
    // as the field overlays above (FieldToProperty → OrdinalIgnoreCase Properties map; skip if not
    // writable), then dispatches to the phase's validator. The phase order is observable
    // (exception precedence when several fields are invalid) and preserved by FieldValidatorRegistry.
    // presentNames is null for CREATE (every field validates regardless of presence, as before) and
    // the body's OrdinalIgnoreCase present-key set for update/partial binds (a field the body never
    // mentioned is skipped entirely — see DeserializeCore).
    private void RunPerInterfaceValidators(
        CollectionMetadata meta, EntityDescriptor d, object entity, HashSet<string>? presentNames)
    {
        foreach (var (interfaces, validators) in validatorRegistry.Phases)
        {
            foreach (var field in meta.Fields.Where(f => interfaces.Contains(f.Interface) && !f.Translatable))
            {
                if (presentNames is not null && !presentNames.Contains(field.Name)) continue;
                if (!d.FieldToProperty.TryGetValue(field.Name, out var prop)) continue;
                var pi = d.Properties.GetValueOrDefault(prop);
                if (pi is not { CanWrite: true }) continue;
                validators[field.Interface].ValidateAndNormalize(field, pi, entity);
            }
        }
    }
}
