using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.GraphQl;

// A relation selected more than once under one parent (aliases) is answered from one set of rows, so the
// selections must agree on its arguments; their nested relations are merged.
[Collection("ApiIntegration")]
public class RepeatedRelationSelectionTests(ApiFactory factory)
{
    private static JsonElement Root(string body) => JsonDocument.Parse(body).RootElement;

    private static async Task<string> Post(HttpClient c, string col, object body)
    {
        var response = await c.PostAsJsonAsync($"/api/items/{col}", body);
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return Root(text).GetProperty("data").GetProperty("id").GetString()!;
    }

    private async Task<(HttpClient Client, string Category, string Article)> SeedAsync()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var cat = await Post(c, "fxCategory", new { name = $"rr-{Guid.NewGuid():N}" });
        var tags = new[]
        {
            await Post(c, "fxTag", new { name = "rr-tag-1" }),
            await Post(c, "fxTag", new { name = "rr-tag-2" }),
        };
        var article = await Post(c, "fxArticle", new
        {
            status = "published", categoryId = cat, tags, translations = new { en = new { title = "rr-a" } },
        });
        await Post(c, "fxArticle", new { status = "draft", categoryId = cat, translations = new { en = new { title = "rr-b" } } });
        return (c, cat, article);
    }

    private static async Task<JsonElement> RunAsync(HttpClient c, string query)
    {
        var response = await c.PostAsJsonAsync("/graphql", new { query });
        return Root(await response.Content.ReadAsStringAsync()).Clone();
    }

    private static JsonElement Data(JsonElement response)
    {
        response.TryGetProperty("errors", out _).Should().BeFalse(response.GetRawText());
        return response.GetProperty("data");
    }

    [Fact]
    public async Task Two_selections_with_different_arguments_are_refused_naming_the_relation()
    {
        var (c, cat, _) = await SeedAsync();

        var response = await RunAsync(c, $$"""
            { fxCategory(id: "{{cat}}") { first: articles(limit: 1) { id } both: articles(limit: 2) { id } } }
            """);

        var error = response.GetProperty("errors")[0];
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Contain("'articles'").And.Contain("once");
    }

    [Fact]
    public async Task A_selection_with_arguments_and_one_without_are_refused()
    {
        var (c, cat, _) = await SeedAsync();

        var response = await RunAsync(c, $$"""
            { fxCategory(id: "{{cat}}") { all: articles { id } one: articles(limit: 1) { id } } }
            """);

        response.GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
    }

    [Fact]
    public async Task Two_selections_with_identical_arguments_merge_their_nested_relations()
    {
        var (c, cat, _) = await SeedAsync();

        var data = Data(await RunAsync(c, $$"""
            { fxCategory(id: "{{cat}}") {
                a: articles(filter: { status: { eq: "published" } }, limit: 5) { id tags { name } }
                b: articles(limit: 5, filter: { status: { eq: "published" } }) { id category { name } } } }
            """)).GetProperty("fxCategory");

        data.GetProperty("a").GetArrayLength().Should().Be(1);
        data.GetProperty("a")[0].GetProperty("tags").GetArrayLength().Should().Be(2);
        data.GetProperty("b")[0].GetProperty("category").GetProperty("name").GetString().Should().StartWith("rr-");
    }

    [Theory]
    [InlineData("tags(limit: 1) { id } tagsLinks { node { id } }")]
    [InlineData("tagsLinks { node { id } } tags(limit: 1) { id }")]
    public async Task A_relation_and_its_links_selected_together_share_the_arguments(string selections)
    {
        var (c, _, article) = await SeedAsync();

        var data = Data(await RunAsync(c, $$"""{ fxArticle(id: "{{article}}") { {{selections}} } }""")).GetProperty("fxArticle");

        data.GetProperty("tags").GetArrayLength().Should().Be(1);
        data.GetProperty("tagsLinks").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Two_items_selections_of_a_list_merge_their_nested_relations()
    {
        var (c, cat, _) = await SeedAsync();

        var data = Data(await RunAsync(c, $$"""
            { fxCategories(filter: { id: { eq: "{{cat}}" } }) {
                a: items { articles(limit: 5) { id tags { name } } }
                b: items { articles(limit: 5) { id category { name } } } } }
            """)).GetProperty("fxCategories");

        var withTags = data.GetProperty("a")[0].GetProperty("articles").EnumerateArray()
            .Single(x => x.GetProperty("tags").GetArrayLength() > 0);
        withTags.GetProperty("tags").GetArrayLength().Should().Be(2);
        data.GetProperty("b")[0].GetProperty("articles")[0].GetProperty("category").GetProperty("name").GetString().Should().StartWith("rr-");
    }

    [Fact]
    public async Task Two_items_selections_with_different_nested_arguments_are_refused()
    {
        var (c, cat, _) = await SeedAsync();

        var response = await RunAsync(c, $$"""
            { fxCategories(filter: { id: { eq: "{{cat}}" } }) {
                a: items { articles(limit: 1) { id } }
                b: items { articles(limit: 2) { id } } } }
            """);

        response.GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
    }
}
