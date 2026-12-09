using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>
/// A request string that contains U+0000 and reaches a read query is a client error: 400 BAD_USER_INPUT on REST,
/// a client-error code on GraphQL, never the value in the message. PostgreSQL would answer SQLSTATE 22021 for
/// it, so the refusal comes before any query runs.
/// </summary>
[Collection("ApiIntegration")]
public sealed class NulCharacterReadPathApiTests(ApiFactory factory)
{
    private const string Articles = "/api/items/fxArticle";
    private const string Escaped = "a%00b";

    private static JsonElement Root(string body) => JsonDocument.Parse(body).RootElement;

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string field)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, text);
        var error = Root(text).GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Contain($"'{field}'").And.Contain("U+0000");
        text.Should().NotContain("a\u0000b").And.NotContain("a\\u0000b");
    }

    public static TheoryData<string, string> QueryStrings => new()
    {
        { "filter[status][_eq]=" + Escaped, "filter" },
        { "filter[status][_in]=x," + Escaped, "filter" },
        { "filter[tags._some.id][_eq]=" + Escaped, "filter" },
        { "search=" + Escaped, "search" },
        { "sort=" + Escaped, "sort" },
        { "fields=" + Escaped, "fields" },
        { "facets=" + Escaped, "facets" },
        { "aggregate[count]=" + Escaped, "aggregate" },
        { "deep=" + Escaped, "deep" },
    };

    [Theory]
    [MemberData(nameof(QueryStrings))]
    public async Task Rest_list_refuses_a_nul_in_a_query_string_input(string query, string field)
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        await AssertRefusedAsync(await client.GetAsync($"{Articles}?{query}"), field);
    }

    public static TheoryData<string, string> Bodies => new()
    {
        { """{"filter":{"status":{"_eq":"a\u0000b"}}}""", "filter" },
        { """{"filter":{"status":{"_in":["x","a\u0000b"]}}}""", "filter" },
        { """{"filter":{"status":{"_nin":"x,a\u0000b"}}}""", "filter" },
        { """{"filter":{"_or":[{"status":{"_contains":"a\u0000b"}},{"status":{"_eq":"draft"}}]}}""", "filter" },
        { """{"filter":{"tags":{"_some":{"id":{"_eq":"a\u0000b"}}}}}""", "filter" },
        { """{"filter":{"status":{"_eq":"x"},"a\u0000b":{"_eq":"x"}}}""", "filter" },
        { """{"deep":{"tags":{"filter":{"id":{"_eq":"a\u0000b"}}}}}""", "filter" },
        { """{"deep":{"tags":{"deep":{"a\u0000b":null}}}}""", "deep" },
        { """{"search":"a\u0000b"}""", "search" },
        { """{"sort":["a\u0000b"]}""", "sort" },
        { """{"fields":["a\u0000b"]}""", "fields" },
        { """{"facets":["a\u0000b"]}""", "facets" },
        { """{"aggregate":{"count":["a\u0000b"]}}""", "aggregate" },
    };

    [Theory]
    [MemberData(nameof(Bodies))]
    public async Task Rest_query_refuses_a_nul_in_a_body_input(string body, string field)
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var response = await client.PostAsync(
            $"{Articles}/query", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        await AssertRefusedAsync(response, field);
    }

    [Theory]
    [InlineData("""{ fxArticles(search: $v) { total } }""", "String")]
    [InlineData("""{ fxArticles(filter: { status: { eq: $v } }) { total } }""", "String")]
    [InlineData("""{ fxArticles(filter: { status: { in: [$v] } }) { total } }""", "String!")]
    [InlineData("""{ fxArticles(filter: { tags: { some: { id: { eq: $v } } } }) { total } }""", "ID")]
    [InlineData("""{ fxArticle(id: $v) { id } }""", "ID!")]
    public async Task Graphql_refuses_a_nul_in_a_query_input(string selection, string type)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var query = $"query($v: {type}) {selection}";

        var response = await client.PostAsJsonAsync("/graphql", new { query, variables = new { v = "a\u0000b" } });

        var text = await response.Content.ReadAsStringAsync();
        Root(text).TryGetProperty("errors", out var errors).Should().BeTrue(text);
        var error = errors[0];
        error.TryGetProperty("extensions", out var extensions).Should().BeTrue(text);
        extensions.TryGetProperty("code", out var code).Should().BeTrue(text);
        code.GetString().Should().Be("BAD_USER_INPUT", text);
        text.Should().NotContain("a\\u0000b").And.NotContain("a\u0000b");
    }

    [Fact]
    public async Task Rest_list_accepts_the_same_inputs_without_a_nul()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var response = await client.GetAsync($"{Articles}?search=ab&filter[status][_eq]=ab");

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Graphql_revert_and_revisions_refuse_a_nul_in_the_id()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var queries = new[]
        {
            "mutation($v: ID!) { revertFxArticle(id: $v, revisionNumber: 1) { id } }",
            "query($v: ID!) { fxArticleRevisions(id: $v) { revisionNumber } }",
        };

        foreach (var query in queries)
        {
            var response = await client.PostAsJsonAsync("/graphql", new { query, variables = new { v = "a\u0000b" } });

            var text = await response.Content.ReadAsStringAsync();
            Root(text).GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString()
                .Should().Be("BAD_USER_INPUT", text);
            text.Should().NotContain("a\\u0000b");
        }
    }

    private static readonly string[] EmailsWithNul = ["a\u0000b@struo.test"];

    [Fact]
    public async Task Login_lock_query_refuses_a_nul_in_an_email()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var response = await client.PostAsJsonAsync("/api/login-locks/query", new { emails = EmailsWithNul });

        await AssertRefusedAsync(response, "emails");
    }

    [Fact]
    public async Task Login_lock_clear_refuses_a_nul_in_the_email()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var response = await client.DeleteAsync("/api/login-locks?email=" + Escaped + "%40struo.test");

        await AssertRefusedAsync(response, "email");
    }
}
