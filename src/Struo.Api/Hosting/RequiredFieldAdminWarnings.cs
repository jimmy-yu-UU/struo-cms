using Struo.Application.Metadata;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;

namespace Struo.Api.Hosting;

/// <summary>Startup warning for a required field the admin form has no input for: a <c>Uuid</c> field that is
/// not the key of a relation or of a junction collection, or a <c>Hidden</c> field of a non-nullable value
/// type. A create from the admin fails on such a field unless something else supplies the value, which an API
/// client or a write interceptor may well do, so the warning does not call the declaration wrong. One warning
/// per field; startup is not blocked.</summary>
internal static class RequiredFieldAdminWarnings
{
    private const string UuidReason = "a Uuid field that is not the key of a relation or of a junction collection";
    private const string HiddenReason = "a Hidden field of a non-nullable value type";

    internal static void Log(
        IReadOnlyList<CollectionMetadata> collections, IEntityRegistry registry, IM2MDescriptorSource junctions,
        ILogger logger)
    {
        foreach (var collection in collections)
        {
            var descriptor = registry.Get(collection.Name);
            var linkKeys = LinkKeys(collection, junctions);
            foreach (var field in collection.Fields.Where(IsRequiredFromRequestsOnly))
            {
                if (Reason(field, descriptor, linkKeys) is not { } reason) continue;
                logger.LogWarning(
                    "Field {Collection}.{Field} is Required, but the admin form has no input for it ({Reason}), so " +
                    "a create from the admin fails unless something else supplies the value, such as an API client " +
                    "or a write interceptor. When the server should produce the value, declare the field with " +
                    "ReadOnly = true and give the property an initial value.",
                    collection.Name, field.Name, reason);
            }
        }
    }

    private static bool IsRequiredFromRequestsOnly(FieldMetadata field) =>
        field is { Required: true, ReadOnly: false, IsSystem: false, Translatable: false };

    // The keys the admin does supply: the foreign key of a many-to-one relation of the collection, and the two
    // keys of a junction collection, which the owning relation's editor fills.
    private static HashSet<string> LinkKeys(CollectionMetadata collection, IM2MDescriptorSource junctions) =>
        collection.Relations
            .Where(r => r is { Kind: RelationKind.ManyToOne, ForeignKey: not null })
            .Select(r => r.ForeignKey!)
            .Concat(junctions.JunctionKeyLinks(collection.Name)
                .SelectMany(link => new[] { link.ParentKeyProperty, link.TargetKeyProperty }))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string? Reason(FieldMetadata field, EntityDescriptor? descriptor, IReadOnlySet<string> linkKeys)
    {
        if (field.Interface == FieldInterface.Uuid && !linkKeys.Contains(field.Name)) return UuidReason;
        return field.Hidden && IsNonNullableValueType(field, descriptor) ? HiddenReason : null;
    }

    private static bool IsNonNullableValueType(FieldMetadata field, EntityDescriptor? descriptor)
    {
        if (descriptor is null || !descriptor.FieldToProperty.TryGetValue(field.Name, out var property)) return false;
        var type = descriptor.Properties.GetValueOrDefault(property)?.PropertyType;
        return type is { IsValueType: true } && Nullable.GetUnderlyingType(type) is null;
    }
}
