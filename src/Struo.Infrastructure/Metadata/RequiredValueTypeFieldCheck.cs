using System.Reflection;
using Struo.Domain.Metadata;
using Struo.Domain.Metadata.Attributes;

namespace Struo.Infrastructure.Metadata;

/// <summary>
/// A Required collection field of a value type is declared <c>Nullable&lt;T&gt;</c>. A key left out of a
/// request binds a non-nullable property to the default of its type, which is never missing, so Required
/// can never fail. <c>Guid</c> is exempt (an empty Guid counts as missing), and so is a property no request
/// body can set.
/// </summary>
internal static class RequiredValueTypeFieldCheck
{
    internal static void Require(Type collectionType, PropertyInfo property, CmsFieldAttribute field)
    {
        var type = property.PropertyType;
        if (!field.Required || !type.IsValueType || type == typeof(Guid) || Nullable.GetUnderlyingType(type) is not null) return;
        if (!FieldSetterCheck.CanBeSetByRequest(collectionType, property)) return;

        var name = ColumnDeclarationCheck.TypeName(type);
        throw new MetadataException(
            $"Field '{property.DeclaringType?.Name}.{property.Name}' is {ColumnDeclarationCheck.WithArticle(name)} " +
            $"property with Required = true. Declare it as {name}?: a value left out of a request is stored as " +
            $"the default of {name}, so Required can never fail.");
    }
}
