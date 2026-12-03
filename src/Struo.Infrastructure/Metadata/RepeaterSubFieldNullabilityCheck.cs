using System.Reflection;
using Struo.Domain.Metadata;

namespace Struo.Infrastructure.Metadata;

/// <summary>
/// A Repeater sub-field of a value type is declared <c>Nullable&lt;T&gt;</c>. A key left out of a row
/// binds a non-nullable property to the default of its type, which is never null, so the row validator
/// can neither fail <c>Required</c> nor drop a blank row. A sub-field no request body can set is exempt.
/// </summary>
internal static class RepeaterSubFieldNullabilityCheck
{
    internal static void Require(Type rowType, PropertyInfo sub, string repeater)
    {
        var type = sub.PropertyType;
        if (!type.IsValueType || Nullable.GetUnderlyingType(type) is not null) return;
        if (!FieldSetterCheck.CanBeSetByRequest(rowType, sub)) return;

        var name = ColumnDeclarationCheck.TypeName(type);
        throw new MetadataException(
            $"Sub-field '{sub.DeclaringType?.Name}.{sub.Name}' of Repeater '{repeater}' is " +
            $"{ColumnDeclarationCheck.WithArticle(name)} property. Declare it as {name}?: a value left out of " +
            $"a row is stored as the default of {name}, so Required can never fail and a blank row is never dropped.");
    }
}
