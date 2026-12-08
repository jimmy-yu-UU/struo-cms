// src/Struo.Infrastructure/Query/TranslatableSortGuard.cs
using Struo.Domain.Metadata.Models;
using Struo.Domain.Query;

namespace Struo.Infrastructure.Query;

/// <summary>
/// A sort key that is a translatable field orders by the value at one locale, so the sort needs a
/// locale to read from.
/// </summary>
internal static class TranslatableSortGuard
{
    public static bool IsTranslatable(TranslationMetadata? translation, string field) =>
        translation is not null && translation.Fields.Any(f => string.Equals(f, field, StringComparison.OrdinalIgnoreCase));

    public static bool SortsTranslatable(TranslationMetadata? translation, IReadOnlyList<SortField>? sort) =>
        sort is not null && sort.Any(s => IsTranslatable(translation, s.Field));

    /// <summary>The locale a sort on a translatable field of a relation path reads at; a missing one is refused.</summary>
    public static string RequireLocale(string collection, string path, string? locale) =>
        locale ?? throw new QueryException(
            $"A locale is required to sort '{collection}' by the translatable field '{path}'.");

    /// <summary>Refuses a sort on a translatable field when there is no locale to read it at.</summary>
    public static void EnsureLocale(string collection, TranslationMetadata? translation, IReadOnlyList<SortField>? sort, string? locale)
    {
        if (locale is not null || sort is null) return;
        var field = sort.FirstOrDefault(s => IsTranslatable(translation, s.Field));
        if (field is not null)
            throw new QueryException(
                $"A locale is required to sort '{collection}' by the translatable field '{field.Field}'.");
    }
}
