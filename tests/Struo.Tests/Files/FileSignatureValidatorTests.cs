using System.Text;
using AwesomeAssertions;
using Struo.Infrastructure.Files;
using Xunit;

namespace Struo.Tests.Files;

// Conservative magic-byte sniffing.
public class FileSignatureValidatorTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0];

    [Fact]
    public void Png_bytes_match_declared_png() =>
        FileSignatureValidator.IsConsistent(Png, "image/png").Should().BeTrue();

    [Fact]
    public void Non_png_bytes_declared_png_are_rejected()
    {
        var html = Encoding.ASCII.GetBytes("<script>alert(1)</script>");
        FileSignatureValidator.IsConsistent(html, "image/png").Should().BeFalse();
    }

    [Fact]
    public void Png_bytes_declared_jpeg_are_rejected() =>
        FileSignatureValidator.IsConsistent(Png, "image/jpeg").Should().BeFalse();

    [Fact]
    public void Jpeg_bytes_match_declared_jpeg() =>
        FileSignatureValidator.IsConsistent(Jpeg, "image/jpeg").Should().BeTrue();

    [Fact]
    public void Unknown_declared_type_is_allowed()
    {
        var anything = Encoding.UTF8.GetBytes("hello world, not an image");
        FileSignatureValidator.IsConsistent(anything, "text/plain").Should().BeTrue();
        FileSignatureValidator.IsConsistent(anything, "application/octet-stream").Should().BeTrue();
    }

    [Fact]
    public void Pdf_signature_is_checked()
    {
        FileSignatureValidator.IsConsistent(Encoding.ASCII.GetBytes("%PDF-1.7"), "application/pdf").Should().BeTrue();
        FileSignatureValidator.IsConsistent(Encoding.ASCII.GetBytes("not a pdf"), "application/pdf").Should().BeFalse();
    }

    private static byte[] Ftyp(string major, params string[] compatible)
    {
        var size = 16 + (compatible.Length * 4);
        var box = new List<byte> { 0, 0, (byte)(size >> 8), (byte)size };
        box.AddRange(Encoding.ASCII.GetBytes("ftyp" + major));
        box.AddRange([0, 0, 0, 0]);
        foreach (var brand in compatible) box.AddRange(Encoding.ASCII.GetBytes(brand));
        return [.. box];
    }

    [Theory]
    [InlineData("avif")]
    [InlineData("avis")]
    public void Avif_major_brand_matches_declared_avif(string major) =>
        FileSignatureValidator.IsConsistent(Ftyp(major), "image/avif").Should().BeTrue();

    [Theory]
    [InlineData("mif1", "avif")]
    [InlineData("msf1", "avis")]
    [InlineData("mif1", "miaf", "avif")]
    public void Heif_major_brand_with_an_avif_compatible_brand_matches_declared_avif(string major, params string[] compat) =>
        FileSignatureValidator.IsConsistent(Ftyp(major, compat), "image/avif").Should().BeTrue();

    [Fact]
    public void Heif_major_brand_without_an_avif_compatible_brand_is_rejected() =>
        FileSignatureValidator.IsConsistent(Ftyp("mif1", "heic", "miaf"), "image/avif").Should().BeFalse();

    [Fact]
    public void Mp4_brand_declared_avif_is_rejected() =>
        FileSignatureValidator.IsConsistent(Ftyp("isom", "mp41"), "image/avif").Should().BeFalse();

    [Fact]
    public void Html_and_png_bytes_declared_avif_are_rejected()
    {
        FileSignatureValidator.IsConsistent(Encoding.ASCII.GetBytes("<html><body>hello</body></html>"), "image/avif").Should().BeFalse();
        FileSignatureValidator.IsConsistent(Png, "image/avif").Should().BeFalse();
    }

    [Fact]
    public void Avif_brand_listed_after_the_ftyp_box_does_not_count()
    {
        var bytes = Ftyp("mif1", "heic");
        var tail = Encoding.ASCII.GetBytes("avif");
        FileSignatureValidator.IsConsistent([.. bytes, .. tail], "image/avif").Should().BeFalse();
    }

    [Fact]
    public void Truncated_and_tiny_avif_input_is_rejected_without_reading_out_of_range()
    {
        var full = Ftyp("mif1", "miaf", "avif");
        for (var length = 0; length < full.Length - 1; length++)
        {
            var cut = full.AsSpan(0, length).ToArray();
            var act = () => FileSignatureValidator.IsConsistent(cut, "image/avif");
            act.Should().NotThrow();
        }
        FileSignatureValidator.IsConsistent(full.AsSpan(0, 11), "image/avif").Should().BeFalse();
        FileSignatureValidator.IsConsistent(full.AsSpan(0, 20), "image/avif").Should().BeFalse();
    }

    [Fact]
    public void Ftyp_box_size_larger_than_the_buffer_reads_only_the_available_brands()
    {
        var bytes = Ftyp("mif1", "avif");
        bytes[2] = 0x10; // declares 4 KiB
        FileSignatureValidator.IsConsistent(bytes, "image/avif").Should().BeTrue();
        FileSignatureValidator.IsConsistent(bytes.AsSpan(0, 16).ToArray(), "image/avif").Should().BeFalse();
    }

    [Fact]
    public void Ftyp_box_size_smaller_than_a_header_reads_no_brands()
    {
        var bytes = Ftyp("mif1", "avif");
        bytes[3] = 4;
        FileSignatureValidator.IsConsistent(bytes, "image/avif").Should().BeFalse();
    }

    [Fact]
    public void Ftyp_box_size_zero_extends_to_the_end_of_the_buffer()
    {
        var withAvif = Ftyp("mif1", "miaf", "avif");
        withAvif[2] = 0;
        withAvif[3] = 0;
        var withoutAvif = Ftyp("mif1", "heic", "miaf");
        withoutAvif[2] = 0;
        withoutAvif[3] = 0;

        FileSignatureValidator.IsConsistent(withAvif, "image/avif").Should().BeTrue();
        FileSignatureValidator.IsConsistent(withoutAvif, "image/avif").Should().BeFalse();
    }

    [Fact]
    public void Ftyp_box_size_one_announces_a_64_bit_size_and_reads_no_brands()
    {
        var bytes = Ftyp("mif1", "miaf", "avif");
        bytes[2] = 0;
        bytes[3] = 1;
        FileSignatureValidator.IsConsistent(bytes, "image/avif").Should().BeFalse();
    }
}
