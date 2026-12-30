namespace Struo.Application.Files;

/// <summary>
/// Decides whether a replacement counts as the same kind of file as the one it replaces. Any one of
/// three rules is enough: the same non-empty extension; the same content type that is not
/// <c>application/octet-stream</c>; or no extension on either side and the same content type.
/// Extensions are compared without regard to case. An equal extension is accepted without looking at the
/// content type, so a type the browser reports differently per operating system (zip, csv) does not matter.
/// </summary>
public static class SameFileKind
{
    private const string Unknown = "application/octet-stream";

    public static bool Matches(string currentName, string currentType, string nextName, string? nextType)
    {
        var currentExtension = Path.GetExtension(currentName);
        var nextExtension = Path.GetExtension(nextName);
        if (currentExtension.Length > 0 &&
            string.Equals(currentExtension, nextExtension, StringComparison.OrdinalIgnoreCase))
            return true;

        var sameType = string.Equals(MediaType(currentType), MediaType(nextType), StringComparison.Ordinal);
        if (!sameType) return false;
        return MediaType(currentType) != Unknown || (currentExtension.Length == 0 && nextExtension.Length == 0);
    }

    // A value that cannot be read as a media type counts as an unknown binary.
    private static string MediaType(string? declared) =>
        DeclaredContentType.TryNormalize(declared, out var mediaType) ? mediaType : Unknown;
}
