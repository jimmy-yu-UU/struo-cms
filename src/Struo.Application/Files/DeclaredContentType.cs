using System.Net.Http.Headers;

namespace Struo.Application.Files;

/// <summary>
/// Reduces a client-declared content type to its bare media type: parameters dropped, lower-cased.
/// The result is what the allow-list, the signature check, the blob store and the file row use.
/// A media range (<c>*/*</c>, <c>image/*</c>) is not a media type, and neither is a value the parser
/// would only accept after repairing it, such as <c>image /png</c>.
/// </summary>
public static class DeclaredContentType
{
    // Width of the `contenttype` column.
    public const int MaxLength = 255;

    /// <summary>False when the value is missing, longer than <see cref="MaxLength"/>, a media range or not a
    /// media type. Whitespace around the value and before a parameter is ignored.</summary>
    public static bool TryNormalize(string? declared, out string mediaType)
    {
        mediaType = "";
        if (string.IsNullOrWhiteSpace(declared) || declared.Length > MaxLength) return false;
        if (!MediaTypeHeaderValue.TryParse(declared, out var parsed) || string.IsNullOrEmpty(parsed.MediaType))
            return false;
        var normalized = parsed.MediaType.ToLowerInvariant();
        var semicolon = declared.IndexOf(';');
        var written = (semicolon < 0 ? declared : declared[..semicolon]).Trim().ToLowerInvariant();
        if (normalized.Contains('*') || normalized != written) return false;
        mediaType = normalized;
        return true;
    }
}
