using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.GraphQl;

// An argument of a nested to-many field reads the same whether it is written as a literal or through a
// variable, wherever GraphQL allows a variable: as a whole argument, inside an object or list literal, with a
// default value, or omitted.
[Collection("ApiIntegration")]
public class NestedListArgsVariableShapeTests(ApiFactory factory)
{
    private static readonly string[] SortByStatus = ["status"];

    private static JsonElement Root(string body) => JsonDocument.Parse(body).RootElement;

    private static async Task<string> Post(HttpClient c, string col, object body)
    {
        var response = await c.PostAsJsonAsync($"/api/items/{col}", body);
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return Root(text).GetProperty("data").GetProperty("id").GetString()!;
    }

    // Three published articles and one draft under one category.
    private async Task<(HttpClient Client, string Category)> SeedAsync()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var cat = await Post(c, "fxCategory", new { name = $"vs-{Guid.NewGuid():N}" });
        foreach (var status in new[] { "published", "published", "published", "draft" })
            await Post(c, "fxArticle", new { status, categoryId = cat, translations = new { en = new { title = $"vs-{status}" } } });
        return (c, cat);
    }

    // The statuses of the nested articles, in the order the response lists them.
    private static async Task<List<string>> StatusesAsync(HttpClient c, string category, string arguments, string declarations = "", object? variables = null)
    {
        var query = $$"""query{{declarations}} { fxCategory(id: "{{category}}") { articles{{arguments}} { status } } }""";
        var response = await c.PostAsJsonAsync("/graphql", new { query, variables });
        var text = await response.Content.ReadAsStringAsync();
        Root(text).TryGetProperty("errors", out _).Should().BeFalse(text);
        return Root(text).GetProperty("data").GetProperty("fxCategory").GetProperty("articles")
            .EnumerateArray().Select(a => a.GetProperty("status").GetString()!).ToList();
    }

    [Fact]
    public async Task A_variable_inside_an_object_literal_reads_like_the_literal()
    {
        var (c, cat) = await SeedAsync();

        var literal = await StatusesAsync(c, cat, """(filter: { status: { eq: "published" } })""");
        var viaVariable = await StatusesAsync(c, cat, "(filter: { status: { eq: $s } })", "($s: String)", new { s = "published" });

        literal.Should().Equal("published", "published", "published");
        viaVariable.Should().Equal(literal);
    }

    [Fact]
    public async Task A_variable_inside_a_list_literal_reads_like_the_literal()
    {
        var (c, cat) = await SeedAsync();

        var literal = await StatusesAsync(c, cat, """(sort: ["-status"])""");
        var viaVariable = await StatusesAsync(c, cat, "(sort: [$s])", "($s: String!)", new { s = "-status" });

        literal.Should().Equal("published", "published", "published", "draft");
        viaVariable.Should().Equal(literal);
    }

    [Fact]
    public async Task A_variable_that_is_a_whole_list_reads_like_the_literal()
    {
        var (c, cat) = await SeedAsync();

        var viaVariable = await StatusesAsync(c, cat, "(sort: $s)", "($s: [String!])", new { s = SortByStatus });

        viaVariable.Should().Equal("draft", "published", "published", "published");
    }

    [Fact]
    public async Task A_limit_variable_reads_like_the_literal()
    {
        var (c, cat) = await SeedAsync();

        var viaVariable = await StatusesAsync(c, cat, "(limit: $n)", "($n: Int)", new { n = 2 });

        viaVariable.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_variable_with_a_default_value_reads_the_default_when_the_request_sends_none()
    {
        var (c, cat) = await SeedAsync();

        var byDefault = await StatusesAsync(c, cat, "(limit: $n)", "($n: Int = 1)");
        var overridden = await StatusesAsync(c, cat, "(limit: $n)", "($n: Int = 1)", new { n = 3 });

        byDefault.Should().HaveCount(1);
        overridden.Should().HaveCount(3);
    }

    [Fact]
    public async Task An_optional_variable_the_request_omits_means_the_argument_is_not_supplied()
    {
        var (c, cat) = await SeedAsync();

        var noFilter = await StatusesAsync(c, cat, "(filter: $f)", "($f: FxArticleFilterInput)");
        var noObjectVariable = await StatusesAsync(c, cat, "(filter: { status: { eq: $s } })", "($s: String)");
        var noLimit = await StatusesAsync(c, cat, "(limit: $n)", "($n: Int)");

        noFilter.Should().HaveCount(4);
        noLimit.Should().HaveCount(4);
        noObjectVariable.Should().HaveCount(4, "a field of an object literal whose variable is omitted is not supplied");
    }
}
