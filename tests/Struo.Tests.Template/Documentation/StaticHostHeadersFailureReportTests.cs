using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

public sealed class StaticHostHeadersFailureReportTests
{
    private const string BadRules = "```text\n# _headers\n/*\n  X-Frame-Options: ALLOWALL\n```\n";
    private const string NoCspRules = "```text\n# _headers\n/*\n  X-Frame-Options: DENY\n/assets/*\n  Cache-Control: no-store\n```\n";

    private static IReadOnlyList<StaticHostHeadersGuideTests.Chapter> Chapters(TempTree manual, string content)
    {
        manual.Write("en/20-deployment.md", content);
        manual.Write("zh-TW/20-deployment.md", content);
        return StaticHostHeadersGuideTests.FindChapters(new ManualLocation(ManualKind.External, manual.Root));
    }

    [Fact]
    public void Every_failing_chapter_is_reported_in_one_run()
    {
        using var manual = new TempTree();
        var chapters = Chapters(manual, BadRules);

        var act = () => StaticHostHeadersGuideTests.CheckHeaders(chapters);

        act.Should().Throw<Exception>()
            .Which.Message.Should().Contain("manual:en/20-deployment.md").And.Contain("manual:zh-TW/20-deployment.md");
    }

    [Fact]
    public void A_chapter_without_a_csp_header_is_named_in_the_failure()
    {
        using var manual = new TempTree();
        var chapters = Chapters(manual, NoCspRules);

        var act = () => StaticHostHeadersGuideTests.CheckCsp(chapters);

        var message = act.Should().Throw<Exception>().Which.Message;
        message.Should().Contain("manual:en/20-deployment.md").And.Contain("manual:zh-TW/20-deployment.md");
        message.Should().NotContain("KeyNotFound");
    }

    [Fact]
    public void A_chapter_without_a_star_rule_is_named_in_the_failure()
    {
        using var manual = new TempTree();
        var chapters = Chapters(manual, "```text\n# _headers\n/assets/*\n  Cache-Control: no-store\n```\n");

        var act = () => StaticHostHeadersGuideTests.CheckCsp(chapters);

        act.Should().Throw<Exception>().Which.Message.Should().Contain("manual:en/20-deployment.md");
    }

    [Fact]
    public void Every_chapter_with_a_wrong_cache_rule_is_reported_in_one_run()
    {
        using var manual = new TempTree();
        var chapters = Chapters(manual, NoCspRules);

        var act = () => StaticHostHeadersGuideTests.CheckCache(chapters);

        act.Should().Throw<Exception>()
            .Which.Message.Should().Contain("manual:en/20-deployment.md").And.Contain("manual:zh-TW/20-deployment.md");
    }
}
