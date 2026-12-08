// src/Struo.Application/Query/Write/NulCharacter.cs
using Struo.Domain.Localization;
using Struo.Domain.Query;

namespace Struo.Application.Query;

/// <summary>
/// U+0000 in a request string. Some databases refuse it (PostgreSQL answers SQLSTATE 22021) and the others store
/// it, so every boundary that binds a client string for storage refuses it the same way: a 400 that names the
/// field and never carries the value.
/// </summary>
public static class NulCharacter
{
    /// <summary>True when <paramref name="value"/> holds U+0000.</summary>
    public static bool In(string? value) => value is not null && value.Contains('\0');

    /// <summary>Refuses (400) a value that holds U+0000, naming <paramref name="field"/>.</summary>
    public static void RequireNone(string field, string? value)
    {
        if (In(value)) throw Refusal(field);
    }

    /// <summary>The 400 for <paramref name="field"/>; a well-formed <paramref name="locale"/> is named too.</summary>
    public static QueryException Refusal(string field, string? locale = null)
    {
        var named = locale is not null && LocaleFormat.IsValid(locale) ? locale : null;
        var message = named is null
            ? $"Field '{field}' must not contain U+0000."
            : $"Field '{field}' must not contain U+0000 for locale '{named}'.";
        return new QueryException(message, [new QueryErrorDetail(field, named, message)]);
    }
}
