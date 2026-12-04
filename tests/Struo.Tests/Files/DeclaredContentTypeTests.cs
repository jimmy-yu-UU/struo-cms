using AwesomeAssertions;
using Struo.Application.Files;
using Xunit;

namespace Struo.Tests.Files;

public class DeclaredContentTypeTests
{
    [Theory]
    [InlineData("image/png", "image/png")]
    [InlineData("IMAGE/PNG", "image/png")]
    [InlineData("text/plain; charset=utf-8", "text/plain")]
    [InlineData("image/png; x=1", "image/png")]
    [InlineData("  image/jpeg  ", "image/jpeg")]
    [InlineData("image/png ; x=1", "image/png")]
    [InlineData("\timage/png", "image/png")]
    public void Parameters_are_dropped_and_the_media_type_is_lower_cased(string declared, string expected)
    {
        DeclaredContentType.TryNormalize(declared, out var mediaType).Should().BeTrue();
        mediaType.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("png")]
    [InlineData("image/")]
    [InlineData("image/png, image/gif")]
    [InlineData("image/png;")]
    [InlineData("image/p ng")]
    [InlineData("*/*")]
    [InlineData("image/*")]
    [InlineData("image /png")]
    [InlineData("image/ png")]
    public void Unparsable_values_are_rejected(string? declared) =>
        DeclaredContentType.TryNormalize(declared, out _).Should().BeFalse();

    [Fact]
    public void A_value_longer_than_255_characters_is_rejected()
    {
        DeclaredContentType.TryNormalize("text/" + new string('a', 250), out var ok).Should().BeTrue();
        ok.Length.Should().Be(255);
        DeclaredContentType.TryNormalize("text/" + new string('a', 251), out _).Should().BeFalse();
        DeclaredContentType.TryNormalize("text/plain; x=" + new string('a', 250), out _).Should().BeFalse();
    }
}
