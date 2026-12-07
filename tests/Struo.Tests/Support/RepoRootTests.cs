using AwesomeAssertions;
using Xunit;

namespace Struo.Tests.Support;

public sealed class RepoRootTests
{
    [Fact]
    public void Find_ReturnsTheDirectoryContainingTheProjectIdentityFile()
    {
        var root = RepoRoot.Find();
        File.Exists(Path.Combine(root, "struo.project.props")).Should().BeTrue();
    }

    [Fact]
    public void Find_ThrowsWhenNoAncestorContainsTheProjectIdentityFile()
    {
        var probeDirectory = Path.Combine(Path.GetTempPath(), "RepoRootTests-" + Guid.NewGuid());
        Directory.CreateDirectory(probeDirectory);

        try
        {
            File.WriteAllText(Path.Combine(probeDirectory, "Any.slnx"), "<Solution />");
            var act = () => RepoRoot.Find(probeDirectory);
            act.Should().Throw<InvalidOperationException>().WithMessage("*struo.project.props*");
        }
        finally
        {
            Directory.Delete(probeDirectory, recursive: true);
        }
    }

    [Fact]
    public void GraphQlSnapshotPath_PointsAtTheCoreGraphQlFile() =>
        RepoRoot.GraphQlSnapshotPath().Should().EndWith(Path.Combine("schema", "core-graphql.graphql"));

    [Fact]
    public void SchemaSnapshotPath_PointsAtTheCoreCollectionsFile()
    {
        var path = RepoRoot.SchemaSnapshotPath();

        path.Should().EndWith(Path.Combine("schema", "core-collections.json"));

        var root = Path.GetDirectoryName(Path.GetDirectoryName(path));
        File.Exists(Path.Combine(root!, "struo.project.props")).Should().BeTrue();
    }
}
