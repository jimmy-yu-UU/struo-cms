using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Xunit;
using static Struo.Tests.Api.WriteResponseSupport;

namespace Struo.Tests.Api;

// PINS of behaviour as it stands, not a statement that it is right: a GraphQL mutation answers a caller who can
// write but not read an article with the article's content. REST answers such a caller the id and the version
// only (WriteResponseNeedsReadTests). These tests change when the GraphQL answer is decided.
[Collection("ApiIntegration")]
public sealed class GraphQlWriteResponsePinTests : IClassFixture<NoPublicReadFixture>
{
    private const string Selection = "id version status";

    private readonly NoPublicReadApiFactory factory;
    private readonly RelationWriteHarness h;

    public GraphQlWriteResponsePinTests(NoPublicReadFixture fixture)
    {
        factory = fixture.Factory;
        h = new(factory);
    }

    private static async Task<JsonElement> MutateAsync(HttpClient client, string mutation, string field)
    {
        using var resp = await client.PostAsJsonAsync("/graphql", new { query = mutation });
        var root = await resp.Content.ReadFromJsonAsync<JsonElement>();
        root.TryGetProperty("errors", out _).Should().BeFalse(root.ToString());
        return root.GetProperty("data").GetProperty(field).Clone();
    }

    private Task<HttpClient> WriterAsync() => h.CallerAsync(ReadGrants(reads: false), WriteGrants);

    [Fact]
    public async Task Pin_a_graphql_create_without_read_answers_the_content()
    {
        var client = await WriterAsync();

        var created = await MutateAsync(client,
            $"mutation {{ createFxArticle(input: {{ status: \"published\", translations: [{{ locale: \"en\", fields: {{ title: \"pin\" }} }}] }}) {{ {Selection} }} }}",
            "createFxArticle");

        created.GetProperty("status").GetString().Should().Be("published");
        created.GetProperty("version").GetInt64().Should().Be(0);
    }

    [Fact]
    public async Task Pin_a_graphql_update_without_read_answers_the_content()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var id = await SeedRichArticleAsync(h, admin);
        var client = await WriterAsync();

        var updated = await MutateAsync(client,
            $"mutation {{ updateFxArticle(id: \"{id}\", input: {{ status: \"draft\" }}) {{ {Selection} }} }}", "updateFxArticle");

        updated.GetProperty("status").GetString().Should().Be("draft");
        updated.GetProperty("version").GetInt64().Should().Be(2);
    }

    [Fact]
    public async Task Pin_a_graphql_revert_without_read_answers_the_content()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var id = await SeedRichArticleAsync(h, admin);
        var client = await WriterAsync();

        var reverted = await MutateAsync(client,
            $"mutation {{ revertFxArticle(id: \"{id}\", revisionNumber: 1) {{ {Selection} }} }}", "revertFxArticle");

        reverted.GetProperty("status").GetString().Should().Be("draft");
        reverted.GetProperty("version").GetInt64().Should().Be(2);
    }

    [Fact]
    public async Task Pin_a_graphql_restore_without_read_answers_the_content()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var id = await SeedRichArticleAsync(h, admin);
        using (await admin.DeleteAsync($"{ItemsArticle}/{id}")) { }
        var client = await DeleterAsync(factory, reads: false);

        var restored = await MutateAsync(client,
            $"mutation {{ restoreFxArticle(id: \"{id}\") {{ {Selection} }} }}", "restoreFxArticle");

        restored.GetProperty("status").GetString().Should().Be("published");
        restored.GetProperty("version").GetInt64().Should().BeGreaterThan(0);
    }
}
