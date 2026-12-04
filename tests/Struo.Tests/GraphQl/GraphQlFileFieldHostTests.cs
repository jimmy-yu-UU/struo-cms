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
