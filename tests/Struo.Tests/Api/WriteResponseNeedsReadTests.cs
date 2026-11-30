using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Xunit;
using static Struo.Tests.Api.RelationWriteHarness;
using static Struo.Tests.Api.WriteResponseSupport;

namespace Struo.Tests.Api;

// The response of a write carries the item's content only when the caller can also read the collection;
// otherwise it carries the id and the version. Own host: no fixture collection is publicly readable there.
[Collection("ApiIntegration")]
public sealed class WriteResponseNeedsReadTests : IClassFixture<NoPublicReadFixture>
{
    private const string Create = "create";
    private const string Update = "update";
    private const string EmptyUpdate = "empty-update";
    private const string Revert = "revert";
    private const string Restore = "restore";
    private const string Id = "id";
    private const string Version = "version";

    private static readonly string[] Apac = ["apac"];
    private static readonly int[] NotAnObject = [1];

    // The keys a write answers a caller who can read, in the order they are emitted.
    private static readonly string[] ContentKeys =
    [
        "id", "version", "status", "publishedAt", "heroImageId", "regions", "audiences", "keywords", "attributes",
        "meta", "gallery", "faqs", "createdAt", "createdBy", "updatedAt", "updatedBy",
    ];

    private readonly NoPublicReadApiFactory factory;
    private readonly RelationWriteHarness h;

    public WriteResponseNeedsReadTests(NoPublicReadFixture fixture)
    {
        factory = fixture.Factory;
        h = new(factory);
    }

    private static string[] KeysOf(JsonElement data) => data.EnumerateObject().Select(p => p.Name).ToArray();

    private static async Task<JsonElement> DataOfAsync(HttpResponseMessage resp)
    {
        var root = await resp.Content.ReadFromJsonAsync<JsonElement>();
        root.GetProperty("success").GetBoolean().Should().BeTrue(root.ToString());
        return root.GetProperty("data").Clone();
    }

    private Task<HttpClient> WriterAsync(bool reads) => h.CallerAsync(ReadGrants(reads), WriteGrants);

    // Sends one write and answers the response with the id of the item it touched.
    private async Task<(HttpResponseMessage resp, Guid id)> WriteAsync(HttpClient client, string op, bool restorerReads)
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        if (op == Create)
        {
            var created = await client.PostAsJsonAsync(ItemsArticle, new
            {
                // Seven fractional digits: more than any backend but SQLite keeps.
                status = "published", publishedAt = "2030-01-02T03:04:05.1234567Z",
                translations = new { en = new { title = "created" } },
            });
            return (created, Guid.Empty);
        }

        var id = await SeedRichArticleAsync(h, admin);
        switch (op)
        {
            case Update:
                return (await client.PutAsJsonAsync($"{ItemsArticle}/{id}", new { status = "draft" }), id);
            case EmptyUpdate:
                return (await client.PutAsJsonAsync($"{ItemsArticle}/{id}", new { }), id);
            case Revert:
                return (await client.PostAsync($"{ItemsArticle}/{id}/revisions/1/revert", null), id);
            default:
                using (await admin.DeleteAsync($"{ItemsArticle}/{id}")) { }
                var restorer = await DeleterAsync(factory, restorerReads);
                return (await restorer.PostAsync($"{ItemsArticle}/{id}/restore", null), id);
        }
    }

    [Theory]
    [InlineData(Create, HttpStatusCode.Created)]
    [InlineData(Update, HttpStatusCode.OK)]
    [InlineData(EmptyUpdate, HttpStatusCode.OK)]
    [InlineData(Revert, HttpStatusCode.OK)]
    [InlineData(Restore, HttpStatusCode.OK)]
    public async Task A_write_without_read_answers_the_id_and_the_version_only(string op, HttpStatusCode status)
    {
        var client = await WriterAsync(reads: false);

        var (resp, _) = await WriteAsync(client, op, restorerReads: false);

        using (resp)
        {
            resp.StatusCode.Should().Be(status);
            var data = await DataOfAsync(resp);
            KeysOf(data).Should().Equal(Id, Version);
            data.GetProperty(Id).GetString().Should().NotBeNullOrEmpty();
            data.GetProperty(Version).ValueKind.Should().Be(JsonValueKind.Number);
        }
    }

    [Fact]
    public async Task A_create_without_read_keeps_the_location_header_and_stores_the_content()
    {
        var client = await WriterAsync(reads: false);
        var admin = await factory.CreateAuthenticatedClientAsync();

        using var resp = await client.PostAsJsonAsync(ItemsArticle, new
        {
            status = "published", regions = Apac, translations = new { en = new { title = "kept" } },
        });

        var id = (await DataOfAsync(resp)).GetProperty(Id).GetString();
        resp.Headers.Location!.ToString().Should().Be($"{ItemsArticle}/{id}");
        using var stored = await admin.GetAsync($"{ItemsArticle}/{id}");
        var item = await DataOfAsync(stored);
        item.GetProperty("status").GetString().Should().Be("published");
        item.GetProperty("regions")[0].GetString().Should().Be("apac");
        item.GetProperty("translations").GetProperty("en").GetProperty("title").GetString().Should().Be("kept");
    }

    [Fact]
    public async Task A_write_without_read_still_records_the_full_revision()
    {
        var client = await WriterAsync(reads: false);
        var admin = await factory.CreateAuthenticatedClientAsync();

        using var resp = await client.PostAsJsonAsync(ItemsArticle, new
        {
            status = "published", translations = new { en = new { title = "revised" } },
        });

        var id = (await DataOfAsync(resp)).GetProperty(Id).GetString();
        using var revision = await admin.GetAsync($"{ItemsArticle}/{id}/revisions/1");
        var snapshot = (await DataOfAsync(revision)).GetProperty("snapshot");
        snapshot.GetProperty("status").GetString().Should().Be("published");
        snapshot.GetProperty("translations").GetProperty("en").GetProperty("title").GetString().Should().Be("revised");
    }

    [Fact]
    public async Task An_entity_without_a_version_answers_the_id_only()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var article = await SeedArticleAsync(admin);
        var tag = await h.SeedTagAsync();
        var client = await h.CallerAsync([Article, Tag], [Junction]);

        using var created = await client.PostAsJsonAsync($"/api/items/{Junction}", new { articleId = article, tagId = tag, note = "n" });
        var createdData = await DataOfAsync(created);
        using var updated = await client.PutAsJsonAsync(
            $"/api/items/{Junction}/{createdData.GetProperty(Id).GetString()}", new { note = "m" });

        created.StatusCode.Should().Be(HttpStatusCode.Created);
        KeysOf(createdData).Should().Equal(Id);
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        KeysOf(await DataOfAsync(updated)).Should().Equal(Id);
    }

    [Theory]
    [InlineData(Create)]
    [InlineData(Update)]
    [InlineData(EmptyUpdate)]
    [InlineData(Revert)]
    [InlineData(Restore)]
    public async Task A_write_with_read_answers_the_content(string op)
    {
        var client = op == Restore ? await DeleterAsync(factory, true) : await WriterAsync(reads: true);

        var (resp, id) = await WriteAsync(client, op, restorerReads: true);

        using (resp)
        {
            var data = await DataOfAsync(resp);
            KeysOf(data).Should().Equal(ContentKeys);
            var itemId = op == Create ? data.GetProperty(Id).GetString() : id.ToString();
            using var read = await client.GetAsync($"{ItemsArticle}/{itemId}");
            var item = await DataOfAsync(read);
            foreach (var key in ContentKeys)
                data.GetProperty(key).GetRawText().Should().Be(item.GetProperty(key).GetRawText(), key);
        }
    }

    [Fact]
    public async Task A_caller_without_write_is_refused_before_anything_is_answered()
    {
        var client = await h.CallerAsync([Article], []);
        var id = Guid.NewGuid();

        using var post = await client.PostAsJsonAsync(ItemsArticle, new { });
        using var put = await client.PutAsJsonAsync($"{ItemsArticle}/{id}", new { });
        using var revert = await client.PostAsync($"{ItemsArticle}/{id}/revisions/1/revert", null);

        foreach (var resp in new[] { post, put, revert })
        {
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            var root = await resp.Content.ReadFromJsonAsync<JsonElement>();
            root.GetProperty("error").GetProperty("message").GetString().Should().Be("Write not permitted.");
        }
    }

    [Fact]
    public async Task A_missing_item_answers_404_and_a_bad_body_400_to_a_caller_without_read()
    {
        var client = await WriterAsync(reads: false);

        using var missing = await client.PutAsJsonAsync($"{ItemsArticle}/{Guid.NewGuid()}", new { });
        using var missingRevert = await client.PostAsync($"{ItemsArticle}/{Guid.NewGuid()}/revisions/1/revert", null);
        using var badBody = await client.PostAsJsonAsync(ItemsArticle, NotAnObject);

        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        missingRevert.StatusCode.Should().Be(HttpStatusCode.NotFound);
        badBody.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_delete_without_read_still_answers_no_content_and_a_read_is_still_refused()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var id = await SeedRichArticleAsync(h, admin);
        var client = await DeleterAsync(factory, false);

        using var read = await client.GetAsync($"{ItemsArticle}/{id}");
        using var delete = await client.DeleteAsync($"{ItemsArticle}/{id}");

        read.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
