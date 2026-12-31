using System.Text;

namespace Struo.Infrastructure.Files;

/// <summary>
/// Conservative content sniffing. An upload trusts the client-declared content type and a replace uses the
/// file's stored type; either way this checks the file's leading "magic bytes" against that type for the
/// formats we know a signature for (images + PDF). If the type is one of those but the bytes don't match,
/// the upload is rejected — this stops a script/HTML payload from being stored as <c>image/png</c> and later
/// served. Unknown types (e.g. text/plain, application/octet-stream) have no signature to check and are
/// allowed, so arbitrary uploads keep working (no behavior change to the default allow-all).
/// </summary>
public static class FileSignatureValidator
{
    /// <summary>
    /// True when <paramref name="header"/> is consistent with <paramref name="contentType"/>, or when
    /// the type has no known signature (allowed). False only when a known-signature type is claimed but
    /// the bytes don't match it.
    /// </summary>
    public static bool IsConsistent(ReadOnlySpan<byte> header, string? contentType)
    {
        switch ((contentType ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "image/png":
                return StartsWith(header, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            case "image/jpeg":
            case "image/jpg":
                return StartsWith(header, [0xFF, 0xD8, 0xFF]);
            case "image/gif":
                return StartsWithAscii(header, "GIF87a") || StartsWithAscii(header, "GIF89a");
            case "image/webp":
                return header.Length >= 12
                    && StartsWithAscii(header, "RIFF")
                    && StartsWithAscii(header[8..], "WEBP");
            case "image/avif":
                return IsAvif(header);
            case "application/pdf":
                return StartsWithAscii(header, "%PDF-");
            default:
                return true; // no signature known for this type -> nothing to contradict
        }
    }

    // ISO BMFF: size(4) "ftyp" major(4) minor(4) compatible brands(4 each) up to the box size; a size of 0
    // runs to the end of the data and a size of 1 announces a 64-bit size, which is not read. An AVIF names
    // avif/avis as its major brand, or lists one of them as compatible under a generic HEIF major brand.
    internal static bool IsAvif(ReadOnlySpan<byte> header)
    {
        const int BrandsStart = 16;
        if (header.Length < 12 || !header.Slice(4, 4).SequenceEqual("ftyp"u8)) return false;
        if (IsAvifBrand(header.Slice(8, 4))) return true;
        if (!header.Slice(8, 4).SequenceEqual("mif1"u8) && !header.Slice(8, 4).SequenceEqual("msf1"u8)) return false;

        var boxSize = (long)header[0] << 24 | (long)header[1] << 16 | (long)header[2] << 8 | header[3];
        if (boxSize is > 0 and < BrandsStart) return false;
        var end = boxSize == 0 ? header.Length : (int)Math.Min(boxSize, header.Length);
        for (var at = BrandsStart; at + 4 <= end; at += 4)
            if (IsAvifBrand(header.Slice(at, 4))) return true;
        return false;
    }

    private static bool IsAvifBrand(ReadOnlySpan<byte> brand) =>
        brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8);

    private static bool StartsWith(ReadOnlySpan<byte> header, ReadOnlySpan<byte> signature) =>
        header.Length >= signature.Length && header[..signature.Length].SequenceEqual(signature);

    private static bool StartsWithAscii(ReadOnlySpan<byte> header, string ascii) =>
        StartsWith(header, Encoding.ASCII.GetBytes(ascii));
}
