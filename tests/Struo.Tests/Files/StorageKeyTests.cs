using AwesomeAssertions;
using Struo.Infrastructure.Files;
using Xunit;

namespace Struo.Tests.Files;

public class StorageKeyTests
{
    [Theory]
    [InlineData("photo.png", ".png")]
    [InlineData("PHOTO.PNG", ".PNG")]
    [InlineData("archive.tar.gz", ".gz")]
    [InlineData("a.0123456789abcdef", ".0123456789abcdef")]
    [InlineData("a.0123456789abcdefg", "")]
    [InlineData("a.p-g", "")]
    [InlineData("a.p g", "")]
    [InlineData("a.png\n", "")]
    [InlineData("a.png\r\n", "")]
    [InlineData("a.\u00e9", "")]
    [InlineData("noextension", "")]
    [InlineData(".", "")]
    [InlineData("name.", "")]
    [InlineData("", "")]
    public void Extension_is_kept_only_when_short_and_alphanumeric(string fileName, string expectedExtension)
    {
        var key = StorageKey.Create(fileName);

        StorageKey.IsStorageKey(key).Should().BeTrue();
        key.Should().EndWith(expectedExtension);
        key[(key.LastIndexOf('/') + 1)..].Length.Should().Be(32 + expectedExtension.Length);
    }

    [Fact]
    public void A_key_with_a_trailing_line_break_is_not_a_storage_key()
    {
        var key = StorageKey.Create("a.png");

        StorageKey.IsStorageKey(key).Should().BeTrue();
        StorageKey.IsStorageKey(key + "\n").Should().BeFalse();
    }
}
