using System.Collections;
using AwesomeAssertions;
using Struo.Api.GraphQl;
using Xunit;

namespace Struo.Tests.GraphQl;

// The node a write mutation answers a caller who cannot read the collection reads as a dictionary of the id
// and the version, whatever else the write result holds.
public sealed class ReducedItemTests
{
    private const string Id = "id";
    private const string Version = "version";

    private static readonly Dictionary<string, object?> Written = new()
    {
        [Id] = "42", [Version] = 3L, ["status"] = "published",
    };

    [Fact]
    public void The_reduced_node_holds_the_id_and_the_version_only()
    {
        var node = ReducedItem.Of(Written);

        node.Count.Should().Be(2);
        node.Keys.Should().BeEquivalentTo(Id, Version);
        node.Values.Should().Contain("42").And.Contain(3L);
        node[Id].Should().Be("42");
        node.ContainsKey("status").Should().BeFalse();
        node.TryGetValue(Version, out var version).Should().BeTrue();
        version.Should().Be(3L);
    }

    [Fact]
    public void The_reduced_node_enumerates_the_id_and_the_version()
    {
        var node = ReducedItem.Of(Written);

        node.Select(pair => pair.Key).Should().BeEquivalentTo(Id, Version);
        ((IEnumerable)node).Cast<KeyValuePair<string, object?>>().Should().HaveCount(2);
    }

    [Fact]
    public void A_write_result_without_a_version_reduces_to_the_id()
    {
        var node = ReducedItem.Of(new Dictionary<string, object?> { [Id] = "7", ["note"] = "n" });

        node.Keys.Should().BeEquivalentTo(Id);
        ReducedItem.Is(node).Should().BeTrue();
        ReducedItem.Is(Written).Should().BeFalse();
    }
}
