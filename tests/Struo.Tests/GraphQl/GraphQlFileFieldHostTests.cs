using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Struo.Infrastructure.Files;
using Struo.Tests.Support;
using Xunit;
using File = Struo.Infrastructure.Files.File;

namespace Struo.Tests.GraphQl;

// A file-typed field resolves the file the way the top-level files query does: the locale of the query
// narrows its translations, and a nested selection such as folder is expanded.
[Collection("ApiIntegration")]
public class GraphQlFileFieldHostTests(ApiFactory factory)
{
    private async Task<(Guid File, string Article)> SeedAsync(HttpClient client)
    {
        var folder = Guid.NewGuid();
        var file = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
            await db.Insertable(new MediaFolder { Id = folder, Name = "gallery-folder" }).ExecuteCommandAsync();
            await db.Insertable(new File
            {
                Id = file, StorageKey = $"key-{file}", FileName = "a.png", ContentType = "image/png", Size = 1,
                Status = "published", FolderId = folder,
            }).ExecuteCommandAsync();
            await db.Insertable(new FileTranslation { FileId = file, Locale = "en", Title = "English" }).ExecuteCommandAsync();
            await db.Insertable(new FileTranslation { FileId = file, Locale = "zh-TW", Title = "Chinese" }).ExecuteCommandAsync();
        }
        var response = await client.PostAsJsonAsync("/api/items/fxArticle", new
        {
            status = "draft", heroImageId = file, translations = new { en = new { title = "with-hero" } },
        });
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return (file, JsonDocument.Parse(text).RootElement.GetProperty("data").GetProperty("id").GetString()!);
    }

    private static async Task<JsonElement> RunAsync(HttpClient client, string query)
    {
        var response = await client.PostAsJsonAsync("/graphql", new { query });
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.TryGetProperty("errors", out var errors).Should().BeFalse(doc.RootElement.GetRawText());
        return doc.RootElement.GetProperty("data").Clone();
    }

    private static JsonElement Hero(JsonElement data, string alias) =>
        data.GetProperty(alias).GetProperty("items")[0].GetProperty("heroImage");

    [Fact]
    public async Task The_query_locale_narrows_the_translations_of_the_file()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var (_, article) = await SeedAsync(client);

        var data = await RunAsync(client, $$"""
            { en: fxArticles(filter: { id: { eq: "{{article}}" } }, locale: "en") { items { heroImage { translations { locale } } } }
              zh: fxArticles(filter: { id: { eq: "{{article}}" } }, locale: "zh-TW") { items { heroImage { translations { locale } } } } }
            """);

        Hero(data, "en").GetProperty("translations").EnumerateArray().Select(t => t.GetProperty("locale").GetString()).Should().Equal("en");
        Hero(data, "zh").GetProperty("translations").EnumerateArray().Select(t => t.GetProperty("locale").GetString()).Should().Equal("zh-TW");
    }

    private static List<string?> Locales(JsonElement hero) =>
        hero.GetProperty("translations").EnumerateArray().Select(t => t.GetProperty("locale").GetString()).ToList();

    [Fact]
    public async Task The_locale_of_a_mutation_narrows_the_translations_of_the_file_in_the_returned_node()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var (file, article) = await SeedAsync(client);

        var created = await RunAsync(client, $$"""
            mutation { en: createFxArticle(locale: "en", input: { status: "draft", heroImageId: "{{file}}", translations: [{ locale: "en", fields: { title: "m" } }] })
                         { heroImage { translations { locale } } }
                       zh: createFxArticle(locale: "zh-TW", input: { status: "draft", heroImageId: "{{file}}", translations: [{ locale: "en", fields: { title: "m" } }] })
                         { heroImage { translations { locale } } } }
            """);
        var updated = await RunAsync(client, $$"""
            mutation { zh: updateFxArticle(id: "{{article}}", locale: "zh-TW", input: { status: "draft" })
                         { heroImage { translations { locale } } } }
            """);

        Locales(created.GetProperty("en").GetProperty("heroImage")).Should().Equal("en");
        Locales(created.GetProperty("zh").GetProperty("heroImage")).Should().Equal("zh-TW");
        Locales(updated.GetProperty("zh").GetProperty("heroImage")).Should().Equal("zh-TW");
    }

    private static async Task<JsonElement> RawAsync(HttpClient client, string query)
    {
        var response = await client.PostAsJsonAsync("/graphql", new { query });
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static async Task<int> CountByTitleAsync(HttpClient client, string title)
    {
        var found = await client.PostAsJsonAsync("/api/items/fxArticle/query?locale=en", new
        {
            filter = new { title = new Dictionary<string, object> { ["_eq"] = title } },
        });
        return JsonDocument.Parse(await found.Content.ReadAsStringAsync()).RootElement.GetProperty("data").GetArrayLength();
    }

    // What the read path answers for the same unusable locale.
    private static async Task<(string? Code, string? Message)> ReadRefusalAsync(HttpClient client, string locale)
    {
        var error = (await RawAsync(client, $$"""{ fxArticles(locale: "{{locale}}") { total } }""")).GetProperty("errors")[0];
        return (error.GetProperty("extensions").GetProperty("code").GetString(), error.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("xx-unknown")]
    [InlineData("bad_locale!")]
    public async Task An_unknown_mutation_locale_is_refused_before_the_write_commits(string locale)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var title = $"unknown-locale-{Guid.NewGuid():N}";
        var expected = await ReadRefusalAsync(client, locale);

        var response = await RawAsync(client, $$"""
            mutation { createFxArticle(locale: "{{locale}}", input: { status: "draft", translations: [{ locale: "en", fields: { title: "{{title}}" } }] }) { id } }
            """);

        var error = response.GetProperty("errors")[0];
        (error.GetProperty("extensions").GetProperty("code").GetString(), error.GetProperty("message").GetString()).Should().Be(expected);
        (await CountByTitleAsync(client, title)).Should().Be(0, "a refused request leaves nothing stored");
    }

    [Fact]
    public async Task An_unknown_mutation_locale_on_an_update_leaves_the_row_unchanged()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var (_, article) = await SeedAsync(client);
        var title = $"changed-{Guid.NewGuid():N}";

        var response = await RawAsync(client, $$"""
            mutation { updateFxArticle(id: "{{article}}", locale: "xx-unknown", input: { translations: [{ locale: "en", fields: { title: "{{title}}" } }] }) { id } }
            """);

        response.GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString()
            .Should().Be((await ReadRefusalAsync(client, "xx-unknown")).Code);
        (await CountByTitleAsync(client, title)).Should().Be(0);
        (await CountByTitleAsync(client, "with-hero")).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task A_mutation_without_a_locale_still_writes_and_answers()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var title = $"no-locale-{Guid.NewGuid():N}";

        var data = await RunAsync(client, $$"""
            mutation { createFxArticle(input: { status: "draft", translations: [{ locale: "en", fields: { title: "{{title}}" } }] }) { id } }
            """);

        data.GetProperty("createFxArticle").GetProperty("id").GetString().Should().NotBeNullOrEmpty();
        (await CountByTitleAsync(client, title)).Should().Be(1);
    }

    [Fact]
    public async Task A_nested_selection_on_the_file_is_expanded_and_does_not_leak_to_a_sibling_field()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var (file, article) = await SeedAsync(client);

        var data = await RunAsync(client, $$"""
            { plain: fxArticles(filter: { id: { eq: "{{article}}" } }, locale: "en") { items { heroImage { id } } }
              nested: fxArticles(filter: { id: { eq: "{{article}}" } }, locale: "en") { items { heroImage { id folder { name } } } } }
            """);

        Hero(data, "plain").GetProperty("id").GetString().Should().Be(file.ToString());
        Hero(data, "nested").GetProperty("folder").GetProperty("name").GetString().Should().Be("gallery-folder");
    }
}
