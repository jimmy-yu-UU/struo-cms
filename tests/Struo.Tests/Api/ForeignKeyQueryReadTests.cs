using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// A many-to-one foreign key used in a filter, sort or aggregate needs the same read grant on the relation's
// target that a facet over it needs, over REST and over GraphQL.
[Collection("ApiIntegration")]
public class ForeignKeyQueryReadTests(NoPublicReadFixture fixture) : IClassFixture<NoPublicReadFixture>
{
    private readonly NoPublicReadApiFactory factory = fixture.Factory;

    private const string Denied = "Read not permitted on 'fxCategory'.";
    private static readonly string[] ArticleOnly = ["fxArticle"];
    private static readonly string[] ArticleAndCategory = ["fxArticle", "fxCategory"];
    private static readonly string Id = Guid.NewGuid().ToString();

    private async Task<HttpClient> CallerAsync(params string[] read) =>
        (await factory.CreateEditorClientAsync(read, [])).client;

    private static async Task<(HttpStatusCode Status, string Body)> Get(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        return (r.StatusCode, await r.Content.ReadAsStringAsync());
    }

    public static TheoryData<string> Urls => new()
    {
        $"/api/items/fxArticle?filter[categoryId][_eq]={Id}",
        "/api/items/fxArticle?sort=categoryId",
        "/api/items/fxArticle?aggregate[count]=categoryId",
        $"/api/items/fxArticle?filter[categoryId][_in]={Id}",
        "/api/items/fxArticle?facets=categoryId",
    };

    [Theory]
    [MemberData(nameof(Urls))]
    public async Task Without_read_on_the_target_the_key_is_refused_like_a_facet(string url)
    {
        var (status, body) = await Get(await CallerAsync(ArticleOnly), url);

        status.Should().Be(HttpStatusCode.Forbidden, body);
        body.Should().Contain("FORBIDDEN").And.Contain(Denied);
    }

    [Theory]
    [MemberData(nameof(Urls))]
    public async Task With_read_on_the_target_the_key_is_allowed(string url)
    {
        var (status, body) = await Get(await CallerAsync(ArticleAndCategory), url);

        status.Should().Be(HttpStatusCode.OK, body);
    }

    [Fact]
    public async Task The_query_envelope_refuses_the_key_in_a_filter_a_sort_and_an_aggregate()
    {
        var caller = await CallerAsync(ArticleOnly);
        object[] bodies =
        [
            new { filter = new { categoryId = new Dictionary<string, object> { ["_eq"] = Id } } },
            new { sort = new[] { "categoryId" } },
            new { aggregate = new Dictionary<string, string[]> { ["count"] = ["categoryId"] } },
        ];

        foreach (var body in bodies)
        {
            var response = await caller.PostAsJsonAsync("/api/items/fxArticle/query", body);
            var text = await response.Content.ReadAsStringAsync();
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, text);
            text.Should().Contain(Denied);
        }
    }

    [Fact]
    public async Task A_dotted_path_keeps_its_own_refusal_and_a_super_admin_is_unaffected()
    {
        var (denied, deniedBody) = await Get(await CallerAsync(ArticleOnly), "/api/items/fxArticle?filter[category.name][_eq]=x");
        var (allowed, allowedBody) = await Get(await CallerAsync(ArticleAndCategory), "/api/items/fxArticle?filter[category.name][_eq]=x");
        var (admin, adminBody) = await Get(await factory.CreateAuthenticatedClientAsync(), $"/api/items/fxArticle?filter[categoryId][_eq]={Id}&sort=categoryId");

        denied.Should().Be(HttpStatusCode.Forbidden, deniedBody);
        deniedBody.Should().Contain(Denied);
        allowed.Should().Be(HttpStatusCode.OK, allowedBody);
        admin.Should().Be(HttpStatusCode.OK, adminBody);
    }

    [Fact]
    public async Task GraphQl_refuses_the_key_in_a_filter_the_same_way()
    {
        var caller = await CallerAsync(ArticleOnly);
        var withRead = await CallerAsync(ArticleAndCategory);
        var query = $$"""{ fxArticles(filter: { categoryId: { eq: "{{Id}}" } }) { total } }""";

        var denied = await (await caller.PostAsJsonAsync("/graphql", new { query })).Content.ReadAsStringAsync();
        var allowed = await (await withRead.PostAsJsonAsync("/graphql", new { query })).Content.ReadAsStringAsync();

        using var deniedDoc = JsonDocument.Parse(denied);
        var error = deniedDoc.RootElement.GetProperty("errors")[0];
        error.GetProperty("message").GetString().Should().Be(Denied);
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("FORBIDDEN");
        using var allowedDoc = JsonDocument.Parse(allowed);
        allowedDoc.RootElement.TryGetProperty("errors", out _).Should().BeFalse(allowed);
    }
}
