using AwesomeAssertions;

namespace Struo.Tests.SampleTemplate;

/// <summary>Keeps the test assembly non-empty for a fork that has deleted <c>templates/</c>, where the sample test is not compiled.</summary>
public sealed class ProjectTests
{
    [Fact]
    public void The_test_assembly_is_named_after_the_project()
    {
        typeof(ProjectTests).Assembly.GetName().Name.Should().Be("Struo.Tests.SampleTemplate");
    }
}
