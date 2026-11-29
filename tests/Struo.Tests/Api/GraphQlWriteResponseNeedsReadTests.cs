using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Xunit;
using static Struo.Tests.Api.WriteResponseSupport;

namespace Struo.Tests.Api;

// A GraphQL mutation answers the content of the item only to a caller who can read the collection. Any other caller
// gets the id and the version; every other field is null, with no error and no change to the schema. The writes
// themselves are the same as for a reader.
[Collection("ApiIntegration")]
public sealed class GraphQlWriteResponseNeedsReadTests : IClassFixture<NoPublicReadFixture>
{
    private const string Create = "create";
    private const string Update = "update";
    private const string Revert = "revert";
    private const string Restore = "restore";
    private const string Category = "fxCategory";
    private const string ArticleTag = "fxArticleTag";
    private const string Id = "id";
    private const string Version = "version";

    private static readonly string[] Apac = ["apac"];

    // One selection per kind of field a collection node carries: scalar, to-one and to-many relation, junction
    // links, file field and file list (with the objects they resolve to), translations, tags and a repeater.
    private const string FullSelection =
        "id version status regions keywords { value } category { id } tags { id } tagsLinks { node { id } junction { note } } "
        + "heroImageId heroImage { id } gallery galleryFiles { id } translations { locale fields } faqs { question }";

    private static readonly string[] ContentFields =
    [
        "status", "regions", "keywords", "category", "tags", "tagsLinks", "heroImageId", "heroImage", "gallery",
        "galleryFiles", "translations", "faqs",
    ];

    // A write answers the fields of its own row, and the objects the file ids resolve to, whatever the operation.
    // Relations and translations are answered where the mutation reads the item again (create and update).
    private static readonly string[] RowFields =
        ["status", "regions", "keywords", "heroImageId", "heroImage", "gallery", "galleryFiles", "faqs"];
    private static readonly string[] ReReadFields = ["category", "tags", "tagsLinks", "translations"];

    private readonly NoPublicReadApiFactory factory;
    private readonly RelationWriteHarness h;

    public GraphQlWriteResponseNeedsReadTests(NoPublicReadFixture fixture)
    {
        factory = fixture.Factory;
        h = new(factory);
    }

    public static TheoryData<string> Operations => new() { Create, Update, Revert, Restore };

    private static async Task<JsonElement> PostAsync(HttpClient client, string query)
    {
        using var resp = await client.PostAsJsonAsync("/graphql", new { query });
        resp.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    }

    private static async Task<JsonElement> MutateAsync(HttpClient client, string mutation, string field)
    {
        var root = await PostAsync(client, mutation);
        root.TryGetProperty("errors", out _).Should().BeFalse(root.ToString());
        return root.GetProperty("data").GetProperty(field).Clone();
    }

    // The caller reads the targets of the article's relations and files, and the article itself only when asked.
    private Task<HttpClient> WriterAsync(bool reads) =>
        h.CallerAsync([.. ReadGrants(reads), Category], WriteGrants);

    private async Task<Guid> SeedFullArticleAsync(HttpClient admin)
    {
        var category = await h.SeedCategoryAsync();
        var tag = await h.SeedTagAsync();
        var file = await h.SeedFileAsync();
        using var created = await admin.PostAsJsonAsync(ItemsArticle, new
        {
            status = "draft", categoryId = category, heroImageId = file, gallery = new[] { file },
            regions = Apac, keywords = new[] { new { value = "k" } },
            tags = new object[] { new { id = tag, note = "n", sort = 1 } },
            faqs = new[] { new { question = "q", answer = "a" } },
            translations = new { en = new { title = $"full-{Guid.NewGuid():N}", body = "b" } },
        });
        created.EnsureSuccessStatusCode();
        var root = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = Guid.Parse(root.GetProperty("data").GetProperty(Id).GetString()!);
        using var second = await admin.PutAsJsonAsync($"{ItemsArticle}/{id}", new { status = "published" });
        second.EnsureSuccessStatusCode();
        return id;
    }

    // Runs one mutation of the article as the caller and answers its node. Restore is run by a caller with the
    // delete grant, which the other operations do not need.
    private async Task<(JsonElement node, Guid id)> MutateArticleAsync(string op, bool reads, string selection)
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        if (op == Create)
        {
            var category = await h.SeedCategoryAsync();
            var tag = await h.SeedTagAsync();
            var file = await h.SeedFileAsync();
            var writer = await WriterAsync(reads);
            var title = $"full-{Guid.NewGuid():N}";
            var node = await MutateAsync(writer,
                $"mutation {{ createFxArticle(input: {{ status: \"published\", categoryId: \"{category}\", heroImageId: \"{file}\", "
                + $"gallery: [\"{file}\"], regions: [\"apac\"], keywords: [{{ value: \"k\" }}], tags: [\"{tag}\"], "
                + $"faqs: [{{ question: \"q\" }}], translations: [{{ locale: \"en\", fields: {{ title: \"{title}\" }} }}] }}) {{ {selection} }} }}",
                "createFxArticle");
            return (node, Guid.Empty);
        }

        var id = await SeedFullArticleAsync(admin);
        switch (op)
        {
            case Update:
                var updater = await WriterAsync(reads);
                return (await MutateAsync(updater,
                    $"mutation {{ updateFxArticle(id: \"{id}\", input: {{ status: \"draft\" }}) {{ {selection} }} }}", "updateFxArticle"), id);
            case Revert:
                var reverter = await WriterAsync(reads);
                return (await MutateAsync(reverter,
                    $"mutation {{ revertFxArticle(id: \"{id}\", revisionNumber: 1) {{ {selection} }} }}", "revertFxArticle"), id);
            default:
                using (await admin.DeleteAsync($"{ItemsArticle}/{id}")) { }
                var restorer = await DeleterAsync(factory, reads);
                return (await MutateAsync(restorer,
                    $"mutation {{ restoreFxArticle(id: \"{id}\") {{ {selection} }} }}", "restoreFxArticle"), id);
        }
    }

    [Fact]
    public async Task A_create_without_read_answers_the_id_and_the_version()
    {
        var (created, _) = await MutateArticleAsync(Create, reads: false, "id version status");

        created.GetProperty(Id).GetString().Should().NotBeNullOrEmpty();
        created.GetProperty(Version).GetInt64().Should().Be(0);
        created.GetProperty("status").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task An_update_without_read_answers_the_id_and_the_version()
    {
        var (updated, id) = await MutateArticleAsync(Update, reads: false, "id version status");

        updated.GetProperty(Id).GetString().Should().Be(id.ToString());
        updated.GetProperty(Version).GetInt64().Should().Be(2);
        updated.GetProperty("status").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_revert_without_read_answers_the_id_and_the_version()
    {
        var (reverted, id) = await MutateArticleAsync(Revert, reads: false, "id version status");

        reverted.GetProperty(Id).GetString().Should().Be(id.ToString());
        reverted.GetProperty(Version).GetInt64().Should().Be(2);
        reverted.GetProperty("status").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_restore_without_read_answers_the_id_and_the_version()
    {
        var (restored, id) = await MutateArticleAsync(Restore, reads: false, "id version status");

        restored.GetProperty(Id).GetString().Should().Be(id.ToString());
        restored.GetProperty(Version).GetInt64().Should().BeGreaterThan(0);
        restored.GetProperty("status").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task Every_field_but_the_id_and_the_version_is_null_for_a_caller_who_cannot_read_the_article(string op)
    {
        var (node, _) = await MutateArticleAsync(op, reads: false, FullSelection);

        node.GetProperty(Id).GetString().Should().NotBeNullOrEmpty();
        node.GetProperty(Version).GetInt64().Should().BeGreaterThanOrEqualTo(0);
        foreach (var field in ContentFields)
            node.GetProperty(field).ValueKind.Should().Be(JsonValueKind.Null, $"{op}: {field} is not answered without read");
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task The_same_selection_has_values_for_a_caller_who_can_read_the_article(string op)
    {
        var (node, _) = await MutateArticleAsync(op, reads: true, FullSelection);

        string[] fields = op is Create or Update ? [.. RowFields, .. ReReadFields] : RowFields;
        foreach (var field in fields)
            node.GetProperty(field).ValueKind.Should().NotBe(JsonValueKind.Null, $"{op}: {field} is answered to a reader");
        node.GetProperty("galleryFiles").GetArrayLength().Should().Be(1);
        node.GetProperty("heroImage").GetProperty(Id).GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task An_update_without_read_changes_the_article()
    {
        var (updated, id) = await MutateArticleAsync(Update, reads: false, Id);
        updated.GetProperty(Id).GetString().Should().Be(id.ToString());

        var admin = await factory.CreateAuthenticatedClientAsync();
        var read = await RelationWriteHarness.ReadItemAsync(admin, Article, id);
        read.GetProperty("status").GetString().Should().Be("draft");
        read.GetProperty(Version).GetInt64().Should().Be(2);
    }

    [Fact]
    public async Task A_collection_without_a_version_answers_only_the_id()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var article = await RelationWriteHarness.SeedArticleAsync(admin);
        var tag = await h.SeedTagAsync();
        var writer = await h.CallerAsync([Article, Tag], [ArticleTag]);

        var link = await MutateAsync(writer,
            $"mutation {{ createFxArticleTag(input: {{ articleId: \"{article}\", tagId: \"{tag}\", note: \"n\", sort: 3 }}) {{ id version note sort }} }}",
            "createFxArticleTag");

        link.GetProperty(Id).GetString().Should().NotBeNullOrEmpty();
        foreach (var field in new[] { Version, "note", "sort" })
            link.GetProperty(field).ValueKind.Should().Be(JsonValueKind.Null, field);
    }

    [Fact]
    public async Task No_field_of_a_collection_type_but_the_id_is_required()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var root = await PostAsync(admin, "{ __schema { types { name kind fields { name type { kind } } } } }");
        root.TryGetProperty("errors", out _).Should().BeFalse(root.ToString());

        var collectionTypes = root.GetProperty("data").GetProperty("__schema").GetProperty("types").EnumerateArray()
            .Where(t => t.GetProperty("kind").GetString() == "OBJECT" && HasRequiredId(t))
            .ToList();
        var offenders = collectionTypes
            .SelectMany(t => t.GetProperty("fields").EnumerateArray()
                .Where(f => f.GetProperty("name").GetString() != Id && f.GetProperty("type").GetProperty("kind").GetString() == "NON_NULL")
                .Select(f => $"{t.GetProperty("name").GetString()}.{f.GetProperty("name").GetString()}"))
            .ToList();

        var names = collectionTypes.Select(t => t.GetProperty("name").GetString()).ToList();
        names.Should().Contain(["FxArticle", "File", "User"]);
        offenders.Should().BeEmpty($"a field that is required would turn a null answer into an error: {string.Join(", ", offenders)}");
    }

    private static bool HasRequiredId(JsonElement type) =>
        type.GetProperty("fields").ValueKind == JsonValueKind.Array
        && type.GetProperty("fields").EnumerateArray().Any(f =>
            f.GetProperty("name").GetString() == Id && f.GetProperty("type").GetProperty("kind").GetString() == "NON_NULL");
}
