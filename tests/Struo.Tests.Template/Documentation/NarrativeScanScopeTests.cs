using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

public sealed class NarrativeScanScopeTests
{
    [Theory]
    [InlineData("CHANGELOG.md", false)]
    [InlineData("CHANGELOG.zh-TW.md", false)]
    [InlineData("README.md", false)]
    [InlineData("docs/ai/conventions.md", true)]
    [InlineData("docs/ai/decisions/pg-test-connection-pooling.md", true)]
    [InlineData("AGENTS.md", true)]
    [InlineData("CLAUDE.md", true)]
    [InlineData("src/Struo.Api/Program.cs", true)]
    [InlineData("tests/Struo.Tests.Template/Documentation/RepositoryFiles.cs", true)]
    [InlineData("frontend/src/main.ts", true)]
    [InlineData("frontend/src/App.vue", true)]
    [InlineData("frontend/e2e/fixtures.ts", true)]
    [InlineData("docs/ai/notes.txt", false)] // citation-guard:allow: literal fixture, not a real citation
    [InlineData("templates/samples/blog/Content/Blog/Article.cs.template", true)]
    public void Includes_reads_the_agent_documents_and_code_and_leaves_the_root_changelogs_out(string path, bool expected)
    {
        NarrativeScanScope.Includes(path).Should().Be(expected);
    }
}
