// src/Struo.Application/Localization/RequestLocale.cs
using Struo.Domain.Localization;
using Struo.Domain.Query;

namespace Struo.Application.Localization;

/// <summary>The one rule that decides whether a locale named by a request is usable.</summary>
public static class RequestLocale
{
    /// <summary>
    /// The configured spelling of an enabled locale, so callers query and store one form; null for no locale.
    /// Throws a <see cref="QueryException"/> for an ill-formed, unknown or disabled code.
    /// </summary>
    public static async Task<string?> ValidateAsync(ILanguageProvider languages, string? locale)
    {
        if (locale is null) return null;
        // Reject ill-formed locale codes before the membership check, so a crafted code
        // (for example one containing a quote) never reaches a query.
        if (!LocaleFormat.IsValid(locale))
            throw new QueryException(
                $"Locale '{locale}' contains invalid characters. Codes must match [A-Za-z0-9_-]{{1,35}}.");
        return await languages.CanonicalizeAsync(locale)
            ?? throw new QueryException($"Unknown or disabled locale '{locale}'.");
    }
}
