using System.Text.RegularExpressions;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Template.Documentation;

/// <summary>
/// Keeps the static-host <c>_headers</c> example in chapter 20 equal to the page headers the admin image's
/// nginx template sends. The example is the fenced <c>text</c> block whose first line is the comment
/// <c># _headers</c>; each of the zh-TW and en chapters carries one. Its <c>/*</c> rule must have the
/// same header names and values as the template's server-level <c>add_header</c> lines, except
/// Strict-Transport-Security (the template's value is a placeholder) and Content-Security-Policy, which
/// is compared directive by directive: the same directives, the same sources, the template's
/// <c>${...}</c> placeholders ignored, plus the documented API origin in <c>connect-src</c> and
/// <c>img-src</c>. The <c>/assets/*</c> rule carries the template's <c>Cache-Control</c> value for that
/// path. The example holds exactly the <c>/*</c> and <c>/assets/*</c> rules. The chapters are every
/// <c>20-deployment.md</c> under the manual root (see <see cref="ManualRoot"/>), in either layout; a
/// manual must hold the zh-TW and en chapters. When the repository holds no manual there is nothing to
/// compare, and the chapter checks pass with nothing to check.
/// </summary>
public sealed partial class StaticHostHeadersGuideTests
{
    private const string ApiOrigin = "https://api.example.com";
    private const string Csp = "Content-Security-Policy";
    private const string Hsts = "Strict-Transport-Security";
    private const string CacheControl = "Cache-Control";
    private static readonly string[] ApiOriginDirectives = ["connect-src", "img-src"];
    private const string ChapterFileName = "20-deployment.md";
    private static readonly string[] RequiredLocales = ["zh-TW", "en"];

    private const string NginxTemplate = "frontend/nginx/default.conf.template";

    [GeneratedRegex("""add_header\s+(?<name>[\w-]+)\s+"(?<value>[^"]*)"(?:\s+always)?\s*;""")]
    private static partial Regex AddHeader();

    [GeneratedRegex(@"```text\r?\n# _headers\r?\n(?<body>.*?)```", RegexOptions.Singleline)]
    private static partial Regex HeadersExample();

    internal sealed record Chapter(string Locale, string Label, string FullPath);

    [Fact]
    public void A_manual_holds_the_deployment_chapter_of_every_required_locale()
    {
        var manual = CurrentManual();

        MissingLocales(FindChapters(manual), manual).Should().BeEmpty(
            "a manual must hold a 20-deployment.md for each of: " + string.Join(", ", RequiredLocales));
    }

    [Fact]
    public void Example_security_headers_match_the_nginx_page_headers() => CheckHeaders(CurrentChapters());

    [Fact]
    public void Example_csp_has_the_template_directives_plus_the_api_origin() => CheckCsp(CurrentChapters());

    [Fact]
    public void Example_cache_rules_match_the_nginx_cache_rules() => CheckCache(CurrentChapters());

    // Each check covers every chapter inside one assertion scope, so one run reports every failing chapter.
    internal static void CheckHeaders(IEnumerable<Chapter> chapters)
    {
        var template = NginxPageHeaders();
        using var scope = new AssertionScope();
        foreach (var chapter in chapters)
        {
            if (!TryGetStarRule(chapter, out var star))
                continue;

            star.Keys.Should().BeEquivalentTo(
                template.Keys, $"the /* rule in {chapter.Label} must send the template's page headers");

            foreach (var name in template.Keys.Where(n => n is not Csp and not Hsts))
            {
                star.TryGetValue(name, out var value);
                value.Should().Be(template[name], $"{name} in {chapter.Label} is copied from the template");
            }

            star.TryGetValue(Hsts, out var hsts);
            hsts.Should().NotBeNullOrWhiteSpace($"{chapter.Label} sets {Hsts}");
        }
    }

    internal static void CheckCsp(IEnumerable<Chapter> chapters)
    {
        var expected = ParseCsp(NginxPageHeaders()[Csp]);
        using var scope = new AssertionScope();
        foreach (var chapter in chapters)
        {
            if (!TryGetStarRule(chapter, out var star))
                continue;
            if (!star.TryGetValue(Csp, out var policy))
            {
                $"the /* rule in {chapter.Label}".Should().BeNull($"{chapter.Label} sets {Csp} in its /* rule");
                continue;
            }

            var actual = ParseCsp(policy);
            actual.Keys.Should().BeEquivalentTo(expected.Keys, $"the CSP directives in {chapter.Label}");
            foreach (var (directive, sources) in expected)
            {
                var allowed = ApiOriginDirectives.Contains(directive)
                    ? sources.Append(ApiOrigin).ToArray()
                    : sources;
                actual.TryGetValue(directive, out var actualSources);
                actualSources.Should().BeEquivalentTo(allowed, $"CSP directive {directive} in {chapter.Label}");
            }
        }
    }

    internal static void CheckCache(IEnumerable<Chapter> chapters)
    {
        var template = NginxCacheValue(NginxText(), "location /assets/ {");
        using var scope = new AssertionScope();
        foreach (var chapter in chapters)
        {
            var rules = ReadExample(chapter);

            rules.Keys.Should().BeEquivalentTo(
                ["/*", "/assets/*"], $"{chapter.Label} must not document a rule the host never applies");
            string? value = null;
            rules.TryGetValue("/assets/*", out var assets);
            assets?.TryGetValue(CacheControl, out value);
            value.Should().Be(template, $"the cache rule in {chapter.Label}");
        }
    }

    private static bool TryGetStarRule(Chapter chapter, out Dictionary<string, string> star)
    {
        if (ReadExample(chapter).TryGetValue("/*", out var found))
        {
            star = found;
            return true;
        }

        star = [];
        $"the example in {chapter.Label}".Should().BeNull($"{chapter.Label} carries the /* rule");
        return false;
    }

    [Fact]
    public void Every_nginx_page_location_sends_the_same_headers_as_the_server_level()
    {
        var nginx = NginxText();
        var server = NginxPageHeaders();

        foreach (var location in new[] { "location = /index.html {", "location /assets/ {", "location / {" })
        {
            var block = LocationBlock(nginx, location);
            var headers = AddHeader().Matches(block)
                .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["value"].Value);
            headers.Where(h => h.Key != CacheControl).Should().BeEquivalentTo(server, location);
        }
    }

    private static ManualLocation CurrentManual() => ManualRoot.Current(RepoRoot.Find());

    private static IReadOnlyList<Chapter> CurrentChapters() => FindChapters(CurrentManual());

    /// <summary>Every <c>20-deployment.md</c> under the manual root, ordered by label; the locale is its first path segment.</summary>
    internal static IReadOnlyList<Chapter> FindChapters(ManualLocation manual) =>
        ManualFiles.Enumerate(manual)
            .Where(f => Path.GetFileName(f.FullPath) == ChapterFileName)
            .Select(f => new Chapter(f.RootRelativePath.Split('/')[0], f.Label, f.FullPath))
            .ToList();

    /// <summary>The required locales with no chapter; empty when there is no manual.</summary>
    internal static IReadOnlyList<string> MissingLocales(IReadOnlyList<Chapter> chapters, ManualLocation manual) =>
        manual.Kind == ManualKind.None
            ? []
            : RequiredLocales.Where(l => chapters.All(c => c.Locale != l)).ToList();

    private static string NginxText() => File.ReadAllText(Path.Combine(RepoRoot.Find(), NginxTemplate));

    // The add_header lines before the "location /api/" block are the server-level page headers.
    private static Dictionary<string, string> NginxPageHeaders()
    {
        var nginx = NginxText();
        var server = nginx[..nginx.IndexOf("location /api/ {", StringComparison.Ordinal)];
        var headers = AddHeader().Matches(server)
            .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["value"].Value);
        headers.Should().NotBeEmpty();
        return headers;
    }

    private static string LocationBlock(string nginx, string opener)
    {
        var start = nginx.IndexOf(opener, StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, $"the template declares '{opener}'");
        var end = nginx.IndexOf("\n    }", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start, $"'{opener}' closes with a 4-space-indented brace");
        return nginx[start..end];
    }

    private static string NginxCacheValue(string nginx, string opener) =>
        AddHeader().Matches(LocationBlock(nginx, opener))
            .Single(m => m.Groups["name"].Value == CacheControl).Groups["value"].Value;

    private static Dictionary<string, string[]> ParseCsp(string policy) =>
        policy.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(
                parts => parts[0],
                parts => parts.Skip(1).Where(s => !s.StartsWith("${", StringComparison.Ordinal)).ToArray());

    // path -> (header name -> value)
    private static Dictionary<string, Dictionary<string, string>> ReadExample(Chapter chapter)
    {
        var text = File.ReadAllText(chapter.FullPath);
        var match = HeadersExample().Match(text);
        match.Success.Should().BeTrue($"{chapter.Label} carries a ```text block whose first line is '# _headers'");

        var rules = new Dictionary<string, Dictionary<string, string>>();
        Dictionary<string, string>? current = null;
        foreach (var raw in match.Groups["body"].Value.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
                continue;
            if (!char.IsWhiteSpace(line[0]))
            {
                current = new Dictionary<string, string>();
                rules[line.Trim()] = current;
                continue;
            }

            var colon = line.IndexOf(':');
            (current is not null && colon > 0).Should().BeTrue(
                $"'{line}' in {chapter.Label} is a 'Name: value' line after a path line");
            if (current is not null && colon > 0)
                current[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        return rules;
    }
}
