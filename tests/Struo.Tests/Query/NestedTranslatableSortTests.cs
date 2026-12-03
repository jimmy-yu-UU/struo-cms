using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Struo.Application.Configuration;
using Struo.Application.Query;
using Struo.Domain.Query;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Query;

// A to-many relation sorted by a translatable field of its target orders by that field's value at the
// query locale, whether the rows are windowed in SQL (one parent) or per parent in memory (several).
[Collection("ApiIntegration")]
public class NestedTranslatableSortTests(ApiFactory factory)
{
    private static readonly string[] ByTitle = ["title"];
    private static readonly string[] ByTitleDesc = ["-title"];

    private static JsonElement Root(string body) => JsonDocument.Parse(body).RootElement;

    private static async Task<string> Post(HttpClient c, string collection, object body)
    {
        var response = await c.PostAsJsonAsync($"/api/items/{collection}", body);
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return Root(text).GetProperty("data").GetProperty("id").GetString()!;
    }

    private sealed record Family(string CategoryId, IReadOnlyList<(string Id, string En, string? Zh)> Articles);

    private static async Task<Family> SeedFamilyAsync(HttpClient c, string label, params (string En, string? Zh)[] titles)
    {
        var category = await Post(c, "fxCategory", new { name = $"{label}-{Guid.NewGuid():N}" });
        var articles = new List<(string, string, string?)>();
        foreach (var (en, zh) in titles)
        {
            var translations = new Dictionary<string, object> { ["en"] = new { title = en } };
            if (zh is not null) translations["zh-TW"] = new { title = zh };
            var id = await Post(c, "fxArticle", new { status = "draft", categoryId = category, translations });
            articles.Add((id, en, zh));
        }
        return new Family(category, articles);
    }

    private static async Task<JsonElement> QueryRows(HttpClient c, string locale, string[] parentIds, object nested)
    {
        var body = new { filter = new { id = new Dictionary<string, object> { ["_in"] = parentIds } }, deep = new { articles = nested } };
        var response = await c.PostAsJsonAsync($"/api/items/fxCategory/query?locale={locale}", body);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, text);
        return Root(text).GetProperty("data");
    }

    private static List<string> ArticleIds(JsonElement rows, string categoryId) =>
        rows.EnumerateArray().Single(r => r.GetProperty("id").GetString() == categoryId)
            .GetProperty("articles").EnumerateArray().Select(a => a.GetProperty("id").GetString()!).ToList();

    private static string[] Ids(params Family[] families) => families.Select(f => f.CategoryId).ToArray();

    private static readonly (string En, string? Zh)[] FirstTitles =
        [("delta", "z-d"), ("alpha", null), ("charlie", "z-c"), ("bravo", "z-b"), ("echo", null)];

    private static readonly (string En, string? Zh)[] SecondTitles =
        [("hotel", "z-h"), ("foxtrot", "z-f"), ("golf", null), ("india", "z-i")];

    private static List<string> IdsInTitleOrder(Family f, bool descending) =>
        (descending ? f.Articles.OrderByDescending(a => a.En, StringComparer.Ordinal) : f.Articles.OrderBy(a => a.En, StringComparer.Ordinal))
        .Select(a => a.Id).ToList();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Several_parents_sort_each_group_by_the_translated_title(bool descending)
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var first = await SeedFamilyAsync(c, "ns-a", FirstTitles);
        var second = await SeedFamilyAsync(c, "ns-b", SecondTitles);

        var rows = await QueryRows(c, "en", Ids(first, second), new { sort = descending ? ByTitleDesc : ByTitle });

        ArticleIds(rows, first.CategoryId).Should().Equal(IdsInTitleOrder(first, descending));
        ArticleIds(rows, second.CategoryId).Should().Equal(IdsInTitleOrder(second, descending));
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("en", true)]
    [InlineData("zh-TW", false)]
    [InlineData("zh-TW", true)]
    public async Task Several_parents_order_each_group_as_the_single_parent_window_does(string locale, bool descending)
    {
        if (locale == "zh-TW" && TestBackend.Current == TestBackendKind.PostgreSQL) return; // PostgreSQL places NULL keys last when ascending
        // The zh-TW titles tie on NULL, and SQL Server breaks an id tie in its own order: docs/ai/decisions/guid-ordering-per-backend.md.
        if (locale == "zh-TW" && TestBackend.Current == TestBackendKind.SqlServer) return;

        var c = await factory.CreateAuthenticatedClientAsync();
        var first = await SeedFamilyAsync(c, "ns-c", FirstTitles);
        var second = await SeedFamilyAsync(c, "ns-d", SecondTitles);
        var nested = new { sort = descending ? ByTitleDesc : ByTitle, limit = 100 };

        var several = await QueryRows(c, locale, Ids(first, second), nested);
        var singleFirst = await QueryRows(c, locale, Ids(first), nested);
        var singleSecond = await QueryRows(c, locale, Ids(second), nested);

        ArticleIds(several, first.CategoryId).Should().Equal(ArticleIds(singleFirst, first.CategoryId));
        ArticleIds(several, second.CategoryId).Should().Equal(ArticleIds(singleSecond, second.CategoryId));
    }

    [Fact]
    public async Task Articles_without_a_translation_for_the_locale_come_first_when_ascending()
    {
        if (TestBackend.Current == TestBackendKind.PostgreSQL) return; // PostgreSQL places NULL keys last when ascending

        var c = await factory.CreateAuthenticatedClientAsync();
        var first = await SeedFamilyAsync(c, "ns-e", FirstTitles);
        var second = await SeedFamilyAsync(c, "ns-f", SecondTitles);

        var rows = await QueryRows(c, "zh-TW", Ids(first, second), new { sort = ByTitle });

        var expected = first.Articles.OrderBy(a => a.Zh is null ? 0 : 1).ThenBy(a => a.Zh, StringComparer.Ordinal)
            .ThenBy(a => a.Id, Comparer<string>.Create((x, y) => Guid.Parse(x).CompareTo(Guid.Parse(y)))).ToList();
        var actual = ArticleIds(rows, first.CategoryId);
        actual.Skip(2).Should().Equal(expected.Skip(2).Select(a => a.Id));
        actual.Take(2).Should().BeEquivalentTo(first.Articles.Where(a => a.Zh is null).Select(a => a.Id));
    }

    [Fact]
    public async Task Offset_and_limit_apply_per_parent_after_the_translated_sort()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var first = await SeedFamilyAsync(c, "ns-g", FirstTitles);
        var second = await SeedFamilyAsync(c, "ns-h", SecondTitles);

        var rows = await QueryRows(c, "en", Ids(first, second), new { sort = ByTitle, offset = 1, limit = 2 });

        ArticleIds(rows, first.CategoryId).Should().Equal(IdsInTitleOrder(first, false).Skip(1).Take(2));
        ArticleIds(rows, second.CategoryId).Should().Equal(IdsInTitleOrder(second, false).Skip(1).Take(2));
    }

    [Fact]
    public async Task The_sorts_translation_read_is_one_query_for_all_candidates_and_attachment_is_one_call()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var first = await SeedFamilyAsync(c, "ns-i", FirstTitles);
        var second = await SeedFamilyAsync(c, "ns-j", SecondTitles);
        using var scope = factory.Services.CreateScope();
        var counter = new CountingItemRepository(scope.ServiceProvider.GetRequiredService<IItemRepository>());
        var expander = new RelationExpander(
            counter, scope.ServiceProvider.GetRequiredService<RelationshipGraph>(), scope.ServiceProvider.GetRequiredService<StruoQueryOptions>());
        var parents = await counter.QueryWhereInAsync("fxCategory", "id", [Guid.Parse(first.CategoryId), Guid.Parse(second.CategoryId)]);
        var attached = 0;
        var accessors = Accessors(() => attached++);
        counter.ResetCount();

        var result = await expander.ExpandAsync(
            "fxCategory", parents, Deep(new DeepRelationSpec(null, null) { Sort = [new SortField("title", false)] }), accessors, "en");

        counter.TranslationLoads.Should().Be(1, "the sort reads the sidecar of every fetched row in one batch; the attachment delegate here loads nothing");
        attached.Should().Be(1, "one attachment call covers every windowed row of the level");
        result.Values.Sum(v => ((IReadOnlyList<IReadOnlyDictionary<string, object?>>)v["articles"]!).Count)
            .Should().Be(first.Articles.Count + second.Articles.Count);
    }

    [Fact]
    public async Task Without_a_locale_a_translatable_sort_is_refused_for_one_parent_and_for_several()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var first = await SeedFamilyAsync(c, "ns-k", FirstTitles);
        var second = await SeedFamilyAsync(c, "ns-l", SecondTitles);
        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IItemRepository>();
        var expander = new RelationExpander(
            repository, scope.ServiceProvider.GetRequiredService<RelationshipGraph>(), scope.ServiceProvider.GetRequiredService<StruoQueryOptions>());
        var one = await repository.QueryWhereInAsync("fxCategory", "id", [Guid.Parse(first.CategoryId)]);
        var several = await repository.QueryWhereInAsync("fxCategory", "id", [Guid.Parse(first.CategoryId), Guid.Parse(second.CategoryId)]);
        var deep = Deep(new DeepRelationSpec(null, null) { Sort = [new SortField("title", false)], Limit = 10 });

        foreach (var parents in new[] { one, several })
        {
            var act = () => expander.ExpandAsync("fxCategory", parents, deep, Accessors(() => { }), locale: null);
            (await act.Should().ThrowAsync<QueryException>())
                .Which.Message.Should().Contain("'title'").And.Contain("locale is required");
        }
    }

    private static DeepSpec Deep(DeepRelationSpec articles) =>
        new(new Dictionary<string, DeepRelationSpec> { ["articles"] = articles });

    private static EntityAccessors Accessors(Action onAttach) =>
        new(
            (_, entity, _) => new Dictionary<string, object?> { ["id"] = Read(entity, "id") },
            entity => Read(entity, "id")!,
            Read)
        {
            AttachTranslations = (_, _, _, _) => { onAttach(); return Task.CompletedTask; },
        };

    private static object? Read(object entity, string name) =>
        entity.GetType().GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase)
            ?.GetValue(entity);
}
