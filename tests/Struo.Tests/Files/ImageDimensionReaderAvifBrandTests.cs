using AwesomeAssertions;
using Struo.Infrastructure.Files;
using Xunit;

namespace Struo.Tests.Files;

// The dimension reader and the signature check agree on which ftyp brands make an AVIF.
public class ImageDimensionReaderAvifBrandTests
{
    private static byte[] Avif(string major, params string[] compatible)
    {
        var size = 16 + (compatible.Length * 4);
        var bytes = new List<byte> { 0, 0, 0, (byte)size };
        bytes.AddRange(System.Text.Encoding.ASCII.GetBytes("ftyp" + major));
        bytes.AddRange([0, 0, 0, 0]);
        foreach (var brand in compatible) bytes.AddRange(System.Text.Encoding.ASCII.GetBytes(brand));
        bytes.AddRange([0, 0, 0, 20, (byte)'i', (byte)'s', (byte)'p', (byte)'e', 0, 0, 0, 0, 0, 0, 0, 64, 0, 0, 0, 48]);
        return [.. bytes];
    }

    [Theory]
    [InlineData("avif")]
    [InlineData("avis")]
    public void An_avif_major_brand_is_sized(string major) =>
        new ImageDimensionReader().TryRead(new MemoryStream(Avif(major)), "image/avif").Should().Be((64, 48));

    [Fact]
    public void A_heif_major_brand_with_an_avif_compatible_brand_is_sized() =>
        new ImageDimensionReader().TryRead(new MemoryStream(Avif("mif1", "miaf", "avif")), "image/avif").Should().Be((64, 48));

    [Fact]
    public void A_heif_major_brand_without_an_avif_compatible_brand_is_not_sized() =>
        new ImageDimensionReader().TryRead(new MemoryStream(Avif("mif1", "heic")), "image/avif").Should().BeNull();
}
