// src/Struo.Application/Query/Write/NulCharacterBodyCheck.cs
using System.Text.Json;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;

namespace Struo.Application.Query;

/// <summary>
/// Refuses (400) an item write body in which any string, or any property name below a field, holds U+0000: own
/// fields, translations, repeater rows, key-value entries, tags and junction payload alike. A <c>Json</c> field
/// is exempt: it is stored as raw JSON text in which U+0000 can only appear as the six-character escape.
/// </summary>
internal static class NulCharacterBodyCheck
{
    private const string TranslationsKey = "translations";

    internal static void Require(CollectionMetadata meta, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return;
        var rawJson = JsonFieldNames(meta, translated: false);
        foreach (var property in body.EnumerateObject())
        {
            if (rawJson.Contains(property.Name)) continue;
            if (meta.Translation is not null && property.Name == TranslationsKey)
                RequireNoneInTranslations(property.Value, JsonFieldNames(meta, translated: true));
            else if (Holds(property.Value))
                throw NulCharacter.Refusal(property.Name);
        }
    }

    private static HashSet<string> JsonFieldNames(CollectionMetadata meta, bool translated) =>
        meta.Fields
            .Where(f => f.Interface == FieldInterface.Json && f.Translatable == translated)
            .Select(f => f.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static void RequireNoneInTranslations(JsonElement translations, IReadOnlySet<string> rawJson)
    {
        if (translations.ValueKind != JsonValueKind.Object) return;
        foreach (var locale in translations.EnumerateObject())
        {
            if (NulCharacter.In(locale.Name)) throw NulCharacter.Refusal(TranslationsKey);
            if (locale.Value.ValueKind != JsonValueKind.Object) continue;
            foreach (var field in locale.Value.EnumerateObject().Where(f => !rawJson.Contains(f.Name)))
            {
                // A name that holds U+0000 is not echoed.
                if (NulCharacter.In(field.Name)) throw NulCharacter.Refusal(TranslationsKey, locale.Name);
                if (Holds(field.Value)) throw NulCharacter.Refusal(field.Name, locale.Name);
            }
        }
    }

    // A string value, or a property name or string anywhere below an object or array.
    private static bool Holds(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => NulCharacter.In(value.GetString()),
        JsonValueKind.Array => value.EnumerateArray().Any(Holds),
        JsonValueKind.Object => value.EnumerateObject().Any(p => NulCharacter.In(p.Name) || Holds(p.Value)),
        _ => false,
    };
}
