using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Struo.Application.Query;
using Struo.Domain.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Query;

// A to-one relation path whose leaf is a translatable field of the target orders by that field's value
// at the query locale. Lexicon -> glossary (many-to-one, translatable title): the two locales order the
// four rows differently.
[Collection("ApiIntegration")]
public class RelationPathTranslatableSortTests(ApiFactory factory)
{
    private static JsonElement Root(string b) => JsonDocument.Parse(b).RootElement;

    private static async Task<string> Post(HttpClient c, string collection, object body)
    {
        var response = await c.PostAsJsonAsync($"/api/items/{collection}", body);
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return Root(text).GetProperty("data").GetProperty("id").GetString()!;
    }

    private static Dictionary<string, object> Titles(string en, string? zh)
    {
        var map = new Dictionary<string, object> { ["en"] = new { title = en } };
        if (zh is not null) map["zh-TW"] = new { title = zh };
        return map;
    }

    // en order: First, Second, Third, Fourth. zh-TW order: Second, Third, First; Fourth has no zh-TW title.
    private sealed record Seed(string First, string Second, string Third, string Fourth)
    {
        public string[] All => [First, Second, Third, Fourth];
    }

    private async Task<(HttpClient Client, Seed Lexicons)> SeedAsync()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var g1 = await Post(c, "fxGlossary", new { translations = Titles("en-a", "zh-3") });
        var g2 = await Post(c, "fxGlossary", new { translations = Titles("en-b", "zh-1") });
        var g3 = await Post(c, "fxGlossary", new { translations = Titles("en-c", "zh-2") });
        var g4 = await Post(c, "fxGlossary", new { translations = Titles("en-d", null) });
        var seed = new Seed(
            await Post(c, "fxLexicon", new { name = "rts-1", glossaryId = g1 }),
            await Post(c, "fxLexicon", new { name = "rts-2", glossaryId = g2 }),
            await Post(c, "fxLexicon", new { name = "rts-3", glossaryId = g3 }),
            await Post(c, "fxLexicon", new { name = "rts-4", glossaryId = g4 }));
        return (c, seed);
    }

    private static async Task<List<string>> RestOrderAsync(HttpClient c, Seed s, string? locale, string sortKey)
    {
        var body = new { sort = new[] { sortKey }, filter = new { id = new Dictionary<string, object> { ["_in"] = s.All } } };
        var query = locale is null ? "" : $"?locale={locale}";
        var response = await c.PostAsJsonAsync($"/api/items/fxLexicon/query{query}", body);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, text);
        return Root(text).GetProperty("data").EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToList();
    }

    private static async Task<List<string>> GraphQlOrderAsync(HttpClient c, Seed s, string? locale, string sortKey)
    {
        var ids = string.Join(", ", s.All.Select(i => $"\"{i}\""));
        var localeArgument = locale is null ? "" : $"locale: \"{locale}\", ";
        var query = $$"""{ fxLexicons({{localeArgument}}sort: ["{{sortKey}}"], filter: { id: { in: [{{ids}}] } }) { items { id } } }""";
        var response = await c.PostAsJsonAsync("/graphql", new { query });
        var text = await response.Content.ReadAsStringAsync();
        Root(text).TryGetProperty("errors", out _).Should().BeFalse(text);
        return Root(text).GetProperty("data").GetProperty("fxLexicons").GetProperty("items")
            .EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToList();
    }

    // A row with no translation at the locale has a NULL key: first when ascending, except PostgreSQL (last).
    private static List<string> ExpectedZh(Seed s, bool descending)
    {
        var present = new List<string> { s.Second, s.Third, s.First };
        if (descending) present.Reverse();
        var nullFirst = TestBackend.Current != TestBackendKind.PostgreSQL ? !descending : descending;
        return nullFirst ? [s.Fourth, .. present] : [.. present, s.Fourth];
    }

    public static TheoryData<string, bool> Directions => new() { { "glossary.title", false }, { "-glossary.title", true } };

    [Theory]
    [MemberData(nameof(Directions))]
    public async Task Rest_orders_by_the_target_translation_at_the_locale(string key, bool descending)
    {
        var (c, s) = await SeedAsync();

        var en = await RestOrderAsync(c, s, "en", key);
        var zh = await RestOrderAsync(c, s, "zh-TW", key);

        List<string> enAscending = [s.First, s.Second, s.Third, s.Fourth];
        en.Should().Equal(descending ? Enumerable.Reverse(enAscending) : enAscending);
        zh.Should().Equal(ExpectedZh(s, descending));
    }

    [Theory]
    [MemberData(nameof(Directions))]
    public async Task GraphQl_orders_by_the_target_translation_at_the_locale(string key, bool descending)
    {
        var (c, s) = await SeedAsync();

        var en = await GraphQlOrderAsync(c, s, "en", key);
        var zh = await GraphQlOrderAsync(c, s, "zh-TW", key);

        List<string> enAscending = [s.First, s.Second, s.Third, s.Fourth];
        en.Should().Equal(descending ? Enumerable.Reverse(enAscending) : enAscending);
        zh.Should().Equal(ExpectedZh(s, descending));
    }

    [Fact]
    public async Task The_repository_refuses_a_translatable_sort_given_no_locale_naming_the_path()
    {
        await SeedAsync();
        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IItemRepository>();
        var query = new QueryModel(null, null, [new SortField("glossary.title", false)], 10, 0, null);

        var act = () => repository.QueryAsync("fxLexicon", query, [], null);

        (await act.Should().ThrowAsync<QueryException>())
            .Which.Message.Should().Contain("'glossary.title'").And.Contain("locale is required");
    }

    // The service resolves a request without a locale to the default locale before the repository sees it.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Rest_without_a_locale_orders_by_the_default_locale(string? localeParameter)
    {
        var (c, s) = await SeedAsync();
        var url = localeParameter is null ? "" : $"?locale={localeParameter}";
        var body = new
        {
            sort = new[] { "glossary.title" }, filter = new { id = new Dictionary<string, object> { ["_in"] = s.All } },
        };

        var response = await c.PostAsJsonAsync($"/api/items/fxLexicon/query{url}", body);

        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, text);
        Root(text).GetProperty("data").EnumerateArray().Select(r => r.GetProperty("id").GetString()!)
            .Should().Equal(s.First, s.Second, s.Third, s.Fourth);
    }

    [Fact]
    public async Task GraphQl_without_a_locale_orders_by_the_default_locale()
    {
        var (c, s) = await SeedAsync();

        var order = await GraphQlOrderAsync(c, s, null, "glossary.title");

        order.Should().Equal(s.First, s.Second, s.Third, s.Fourth);
    }
}
