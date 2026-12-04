using System.Text.Json;
using AwesomeAssertions;
using HotChocolate;
using HotChocolate.Execution;
using Struo.Application.Query;
using Struo.Domain.Query;
using Struo.Tests.GraphQl;
using Xunit;

namespace Struo.Tests.GraphQl;

// A file-typed field loads the file with the locale of the request it sits in, and fields of one request
// that need different locales do not share a load.
public class GraphQlFileFieldShapeTests
{
    private static FakeGraphQlDataSource Source(Guid fileId, List<(string? Locale, int Keys)> fileLoads) => new()
    {
        OnQuery = (collection, q, locale, _) =>
        {
            if (collection == "article")
                return new PagedResult(new IReadOnlyDictionary<string, object?>[]
                {
                    new Dictionary<string, object?> { ["id"] = "1", ["heroImageId"] = fileId },
                }, 1, q.Limit, q.Offset);

            var keys = ((IEnumerable<object?>)((ComparisonFilter)q.Filter!).Value!).Count();
            fileLoads.Add((locale, keys));
            return new PagedResult(new IReadOnlyDictionary<string, object?>[]
            {
                new Dictionary<string, object?> { ["id"] = fileId, ["title"] = $"pic-{locale ?? "all"}" },
            }, 1, q.Limit, q.Offset);
        },
    };

    private static async Task<JsonElement> RunAsync(FakeGraphQlDataSource ds, string query)
    {
        var result = await (await GraphQlExecutionTests.ExecutorAsync(ds)).ExecuteAsync(query);
        using var doc = JsonDocument.Parse(result.ToJson());
        doc.RootElement.TryGetProperty("errors", out var errors).Should().BeFalse(doc.RootElement.GetRawText());
        return doc.RootElement.GetProperty("data").Clone();
    }

    private static string HeroTitle(JsonElement data, string alias) =>
        data.GetProperty(alias).GetProperty("items")[0].GetProperty("heroImage").GetProperty("title").GetString()!;

    [Fact]
    public async Task The_file_is_loaded_with_the_locale_of_the_query()
    {
        var loads = new List<(string?, int)>();

        var data = await RunAsync(Source(Guid.NewGuid(), loads), """{ articles(locale: "zh-TW") { items { heroImage { id title } } } }""");

        loads.Should().Equal(("zh-TW", 1));
        HeroTitle(data, "articles").Should().Be("pic-zh-TW");
    }

    [Fact]
    public async Task A_query_without_a_locale_loads_the_file_without_one()
    {
        var loads = new List<(string?, int)>();

        await RunAsync(Source(Guid.NewGuid(), loads), "{ articles { items { heroImage { id } } } }");

        loads.Should().Equal(((string?)null, 1));
    }

    [Fact]
    public async Task Fields_in_two_locales_each_load_their_own_file_shape()
    {
        var loads = new List<(string?, int)>();

        var data = await RunAsync(Source(Guid.NewGuid(), loads), """
            { en: articles(locale: "en") { items { heroImage { id title } } }
              zh: articles(locale: "zh-TW") { items { heroImage { id title } } } }
            """);

        loads.Select(l => l.Item1).Should().BeEquivalentTo(["en", "zh-TW"]);
        HeroTitle(data, "en").Should().Be("pic-en");
        HeroTitle(data, "zh").Should().Be("pic-zh-TW");
    }
}
