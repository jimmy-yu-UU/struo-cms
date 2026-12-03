using System.Net.Http.Headers;

namespace Struo.Infrastructure.Files;

/// <summary>
/// Reduces a client-declared content type to its bare media type: parameters dropped, lower-cased.
/// The result is what the allow-list, the signature check, the blob store and the file row use.
/// </summary>
public static class DeclaredContentType
{
    // Width of the `contenttype` column.
    public const int MaxLength = 255;

    /// <summary>False when the value is missing, longer than <see cref="MaxLength"/> or not a media type.</summary>
    public static bool TryNormalize(string? declared, out string mediaType)
    {
        mediaType = "";
        if (string.IsNullOrWhiteSpace(declared) || declared.Length > MaxLength) return false;
        if (!MediaTypeHeaderValue.TryParse(declared, out var parsed) || string.IsNullOrEmpty(parsed.MediaType))
            return false;
        mediaType = parsed.MediaType.ToLowerInvariant();
        return true;
    }
}
