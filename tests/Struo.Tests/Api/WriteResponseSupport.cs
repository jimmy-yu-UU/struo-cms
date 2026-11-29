using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Struo.Infrastructure.Identity;

namespace Struo.Tests.Api;

/// <summary>Callers and rows the write-response tests share: articles written without read on them.</summary>
internal static class WriteResponseSupport
{
    public const string Article = "fxArticle";
    public const string Junction = "fxArticleTag";
    public const string Tag = "fxTag";
    public const string FileCollection = "file";
    public const string ItemsArticle = "/api/items/" + Article;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NoPublicReadApiFactory, Dictionary<bool, HttpClient>> Deleters = new();

    /// <summary>The read grants of an article writer: on what an article links, and on articles when <paramref name="reads"/>.</summary>
    public static string[] ReadGrants(bool reads) => reads ? [Article, Tag, FileCollection] : [Tag, FileCollection];

    /// <summary>The write grants of an article writer. A revert replays the tag links, which needs the junction write grant.</summary>
    public static readonly string[] WriteGrants = [Article, Junction];

    /// <summary>
    /// A caller with the grants of <see cref="ReadGrants"/> and <see cref="WriteGrants"/> and delete on articles,
    /// one per <paramref name="reads"/> for the life of the host.
    /// </summary>
    public static async Task<HttpClient> DeleterAsync(NoPublicReadApiFactory factory, bool reads)
    {
        var cache = Deleters.GetValue(factory, _ => []);
        if (cache.TryGetValue(reads, out var cached)) return cached;

        var (client, userId) = await factory.CreateEditorClientAsync(ReadGrants(reads), WriteGrants);
        var roleName = $"editor-{userId:N}";
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
        var role = await db.Queryable<Role>().Where(r => r.Name == roleName).FirstAsync();
        await db.Updateable<Permission>().SetColumns(p => p.CanDelete == true)
            .Where(p => p.RoleId == role.Id && p.Collection == Article).ExecuteCommandAsync();
        cache[reads] = client;
        return client;
    }

    /// <summary>An article with two revisions, a tag, a hero image and a gallery, created by an administrator.</summary>
    public static async Task<Guid> SeedRichArticleAsync(RelationWriteHarness h, HttpClient admin)
    {
        var tag = await h.SeedTagAsync();
        var file = await h.SeedFileAsync();
        using var created = await admin.PostAsJsonAsync(ItemsArticle, new
        {
            status = "draft", heroImageId = file, gallery = new[] { file }, tags = new[] { tag },
            translations = new { en = new { title = "rich", body = "b", seoOgImageId = file } },
        });
        created.EnsureSuccessStatusCode();
        var root = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = Guid.Parse(root.GetProperty("data").GetProperty("id").GetString()!);
        using var second = await admin.PutAsJsonAsync($"{ItemsArticle}/{id}", new { status = "published" });
        second.EnsureSuccessStatusCode();
        return id;
    }
}
