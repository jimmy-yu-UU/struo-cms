// src/Struo.Application/Query/Write/FieldValueRules.cs
using Struo.Domain.Query;

namespace Struo.Application.Query;

/// <summary>
/// Shared Required / NOT NULL / MaxLength primitives for the write path. The parent-field variants are called
/// from <see cref="ItemDeserializer"/>, the per-locale translation variants from
/// <see cref="ItemWriteSideSync"/>.
/// </summary>
internal static class FieldValueRules
{
    internal static bool IsMissing(object? value) =>
        value is null
        || (value is string s && string.IsNullOrWhiteSpace(s))
        // A non-nullable Guid FK (e.g. Permission.RoleId, UserRole.UserId/RoleId) can never be
        // null, so without this an omitted Required Guid field would silently bind to its CLR
        // default and insert a dangling row. Scoped to Guid only — 0 and other falsy scalars stay
        // legal values for a Required field.
        || (value is Guid g && g == Guid.Empty);

    // A non-nullable value type other than Guid never binds null, so an omitted key leaves the type's default;
    // that default is a value only when the request sent the key.
    internal static bool IsUnsentDefault(Type propertyType, object? value, bool sent) =>
        !sent
        && propertyType.IsValueType
        && propertyType != typeof(Guid)
        && Nullable.GetUnderlyingType(propertyType) is null
        && value is not null
        && value.Equals(Activator.CreateInstance(propertyType));

    // The field-level refusals carry a detail naming the field, as the per-locale translation ones do.
    internal static QueryException FieldError(string fieldName, string message) =>
        new(message, [new QueryErrorDetail(fieldName, null, message)]);

    internal static QueryException RequiredError(string fieldName)
    {
        var message = $"Field '{fieldName}' is required.";
        return new(message, [new QueryErrorDetail(fieldName, null, message, QueryErrorKinds.Required)]);
    }

    internal static void RequireParent(string fieldName, object? value)
    {
        if (IsMissing(value))
            throw RequiredError(fieldName);
    }

    // A null for a NOT NULL column is refused with the Required message; unlike Required, blank text passes.
    internal static void RequireNotNull(string fieldName, object? value)
    {
        if (value is null)
            throw RequiredError(fieldName);
    }

    internal static bool IsTranslationMissing(bool present, object? value) => !present || IsMissing(value);

    // A NOT NULL translation column ends up null when the request sends null, or sends nothing for a row
    // that does not exist yet and starts null. A stored row keeps the value of a field the request omits.
    internal static bool IsNotNullTranslationMissing(bool sent, object? value, bool rowStored, bool startsNull) =>
        sent ? value is null : !rowStored && startsNull;

    internal static QueryErrorDetail MissingTranslationDetail(string fieldName, string locale) =>
        new(fieldName, locale, $"Required translation field '{fieldName}' is missing for locale '{locale}'.",
            QueryErrorKinds.Required);

    internal static QueryException MissingTranslationsError(IReadOnlyList<QueryErrorDetail> details) =>
        new(details[0].Message, details);

    internal static void CheckMaxLengthParent(string fieldName, int max, string? value)
    {
        if (value is not null && value.Length > max)
            throw new QueryException($"Field '{fieldName}' exceeds maximum length {max}.");
    }

    internal static void CheckMaxLengthTranslation(string fieldName, int max, string locale, string? value)
    {
        if (value is null || value.Length <= max) return;
        var message = $"Field '{fieldName}' exceeds maximum length {max} for locale '{locale}'.";
        throw new QueryException(message, [new QueryErrorDetail(fieldName, locale, message)]);
    }
}
