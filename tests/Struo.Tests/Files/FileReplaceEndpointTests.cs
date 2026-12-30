using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using NetVips;
using Struo.Api.Auth;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Files;

/// <summary>PUT /api/files/{id}/content: the status, error code and stored bytes of each outcome.</summary>
[Collection("ApiIntegration")]
public class FileReplaceEndpointTests(ApiFactory factory)
{
    private static JsonElement Root(string body) => JsonDocument.Parse(body).RootElement;

    private static MultipartFormDataContent Part(byte[] bytes, string name, string contentType, string? version = null)
    {
        var content = new ByteArrayContent(bytes);
        if (contentType.Length > 0) content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var form = new MultipartFormDataContent { { content, "file", name } };
        if (version is not null) form.Add(new StringContent(version), "version");
        return form;
    }

    private static MultipartFormDataContent Text(string body, string name = "f.txt", string? version = null) =>
        Part(Encoding.UTF8.GetBytes(body), name, "text/plain", version);

    private static async Task<string> UploadAsync(HttpClient c, string body = "old", string name = "f.txt")
    {
        var resp = await c.PostAsync("/api/files", Part(Encoding.UTF8.GetBytes(body), name, "text/plain"));
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return Root(await resp.Content.ReadAsStringAsync()).GetProperty("data").GetProperty("id").GetString()!;
    }

    private static byte[] Png(double red)
    {
        using var black = Image.Black(300, 300, bands: 3);
        using var coloured = black.NewFromImage(red, 0, 0);
        return coloured.Cast(Enums.BandFormat.Uchar).WriteToBuffer(".png");
    }

    private static async Task<string> UploadPngAsync(HttpClient c, byte[] bytes)
    {
        var resp = await c.PostAsync("/api/files", Part(bytes, "img.png", "image/png"));
        resp.EnsureSuccessStatusCode();
        return Root(await resp.Content.ReadAsStringAsync()).GetProperty("data").GetProperty("id").GetString()!;
    }

    private static async Task<long> VersionOfAsync(HttpClient c, string id) =>
        Root(await c.GetStringAsync($"/api/items/file/{id}")).GetProperty("data").GetProperty("version").GetInt64();

    private static async Task<string> ContentAsync(HttpClient c, string id) =>
        await c.GetStringAsync($"/api/files/{id}/content");

    private static async Task<JsonElement> ErrorOf(HttpResponseMessage resp, HttpStatusCode status)
    {
        var body = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(status, body);
        return Root(body).GetProperty("error");
    }

    [Fact]
    public async Task Replacing_serves_the_new_bytes_at_the_same_url()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "old", "first.txt");
        var before = await VersionOfAsync(c, id);

        var resp = await c.PutAsync($"/api/files/{id}/content", Text("brand new", "second.txt"));

        var body = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.OK, body);
        var data = Root(body).GetProperty("data");
        data.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "id", "fileName", "contentType", "size", "width", "height", "status", "folderId", "version");
        data.GetProperty("id").GetString().Should().Be(id);
        data.GetProperty("fileName").GetString().Should().Be("second.txt");
        data.GetProperty("size").GetInt64().Should().Be("brand new".Length);
        data.GetProperty("version").GetInt64().Should().Be(before + 1);

        var download = await c.GetAsync($"/api/files/{id}/content");
        (await download.Content.ReadAsStringAsync()).Should().Be("brand new");
        download.Content.Headers.ContentDisposition!.FileName.Should().Be("second.txt");
        (await VersionOfAsync(c, id)).Should().Be(before + 1);
    }

    [Fact]
    public async Task A_cached_thumbnail_is_not_served_after_a_replace()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadPngAsync(c, Png(0));
        var url = $"/api/files/{id}/content?width=64&format=png";
        var first = await c.GetByteArrayAsync(url);

        var resp = await c.PutAsync($"/api/files/{id}/content", Part(Png(255), "img.png", "image/png"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());

        var second = await c.GetByteArrayAsync(url);
        second.Should().NotEqual(first);
    }

    [Fact]
    public async Task Replace_needs_the_file_write_grant()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(admin, "keep");

        var anonymous = factory.CreateClient();
        (await anonymous.PutAsync($"/api/files/{id}/content", Text("x"))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var (reader, _) = await factory.CreateEditorClientAsync(readCollections: ["file"], writeCollections: []);
        (await reader.PutAsync($"/api/files/{id}/content", Text("x"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await ContentAsync(admin, id)).Should().Be("keep");
    }

    [Fact]
    public async Task Replace_over_a_cookie_needs_the_csrf_header()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(admin, "keep");
        var bare = factory.CreateClient();
        (await bare.PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword })).EnsureSuccessStatusCode();

        var resp = await bare.PutAsync($"/api/files/{id}/content", Text("x"));

        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ContentAsync(admin, id)).Should().Be("keep");
    }

    [Fact]
    public async Task Unknown_and_trashed_files_are_404()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        (await c.PutAsync($"/api/files/{Guid.NewGuid()}/content", Text("x"))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var id = await UploadAsync(c);
        (await c.DeleteAsync($"/api/files/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await c.PutAsync($"/api/files/{id}/content", Text("x"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Another_kind_of_file_is_400()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "keep");

        var resp = await c.PutAsync($"/api/files/{id}/content", Part([1, 2, 3], "f.csv", "text/csv"));

        (await ErrorOf(resp, HttpStatusCode.BadRequest)).GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        (await ContentAsync(c, id)).Should().Be("keep");
    }

    [Fact]
    public async Task Contents_that_do_not_match_the_stored_type_are_400()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var original = Png(0);
        var id = await UploadPngAsync(c, original);

        var resp = await c.PutAsync($"/api/files/{id}/content", Part(Encoding.UTF8.GetBytes("not a png"), "img.png", "image/png"));

        (await ErrorOf(resp, HttpStatusCode.BadRequest)).GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        (await c.GetByteArrayAsync($"/api/files/{id}/content")).Should().Equal(original);
    }

    [Fact]
    public async Task An_empty_file_is_400()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "keep");

        var resp = await c.PutAsync($"/api/files/{id}/content", Part([], "f.txt", "text/plain"));

        (await ErrorOf(resp, HttpStatusCode.BadRequest)).GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        (await ContentAsync(c, id)).Should().Be("keep");
    }

    [Fact]
    public async Task A_missing_file_part_is_400()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "keep");
        var form = new MultipartFormDataContent { { new StringContent("1"), "version" } };

        var resp = await c.PutAsync($"/api/files/{id}/content", form);

        var error = await ErrorOf(resp, HttpStatusCode.BadRequest);
        error.GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Be("Missing 'file' part.");
        (await ContentAsync(c, id)).Should().Be("keep");
    }

    [Fact]
    public async Task A_version_that_is_not_an_integer_is_400()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "keep");

        var resp = await c.PutAsync($"/api/files/{id}/content", Text("x", version: "1.5"));

        var error = await ErrorOf(resp, HttpStatusCode.BadRequest);
        error.GetProperty("code").GetString().Should().Be("INVALID_VERSION");
        error.GetProperty("message").GetString().Should().Be("version must be an integer.");
        (await ContentAsync(c, id)).Should().Be("keep");
    }

    [Fact]
    public async Task A_repeated_version_is_400()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "keep");
        var form = Text("x", version: "1");
        form.Add(new StringContent("2"), "version");

        var resp = await c.PutAsync($"/api/files/{id}/content", form);

        var error = await ErrorOf(resp, HttpStatusCode.BadRequest);
        error.GetProperty("code").GetString().Should().Be("INVALID_VERSION");
        error.GetProperty("message").GetString().Should().Be("version must be supplied at most once.");
        (await ContentAsync(c, id)).Should().Be("keep");
    }

    [Fact]
    public async Task A_body_that_is_not_multipart_is_400()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "keep");

        var resp = await c.PutAsync($"/api/files/{id}/content", new StringContent("{}", Encoding.UTF8, "application/json"));

        var error = await ErrorOf(resp, HttpStatusCode.BadRequest);
        error.GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Be("Expected multipart/form-data.");
        (await ContentAsync(c, id)).Should().Be("keep");
    }

    [Fact]
    public async Task An_empty_version_means_no_check()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "old");

        var resp = await c.PutAsync($"/api/files/{id}/content", Text("new", version: ""));

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        (await ContentAsync(c, id)).Should().Be("new");
    }

    [Fact]
    public async Task A_stale_version_is_409()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "keep");
        var current = await VersionOfAsync(c, id);

        var resp = await c.PutAsync($"/api/files/{id}/content", Text("x", version: (current - 1).ToString()));

        (await ErrorOf(resp, HttpStatusCode.Conflict)).GetProperty("code").GetString().Should().Be("VERSION_CONFLICT");
        (await ContentAsync(c, id)).Should().Be("keep");
        var ok = await c.PutAsync($"/api/files/{id}/content", Text("fresh", version: current.ToString()));
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_over_limit_replacement_is_413_with_the_limit()
    {
        const int limit = 64;
        using var host = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["Struo:Files:MaxUploadBytes"] = limit.ToString() })));
        await factory.EnsureAdminSeededAsync();
        var c = host.CreateClient();
        c.DefaultRequestHeaders.Add(CsrfProtectionMiddleware.HeaderName, "1");
        (await c.PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword })).EnsureSuccessStatusCode();
        var id = await UploadAsync(c, "keep");

        var resp = await c.PutAsync($"/api/files/{id}/content", Text(new string('x', limit + 1)));

        var error = await ErrorOf(resp, HttpStatusCode.RequestEntityTooLarge);
        error.GetProperty("code").GetString().Should().Be("PAYLOAD_TOO_LARGE");
        error.GetProperty("details")[0].GetProperty("maxBytes").GetInt64().Should().Be(limit);
        (await ContentAsync(c, id)).Should().Be("keep");
    }

    [Fact]
    public async Task A_draft_stays_a_draft()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "old");
        (await c.PutAsJsonAsync($"/api/items/file/{id}", new
        {
            status = "draft",
            translations = new Dictionary<string, object> { ["en"] = new { title = "T", alt = (string?)null } }
        })).EnsureSuccessStatusCode();
        var anonymous = factory.CreateClient();
        (await anonymous.GetAsync($"/api/files/{id}/content")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await c.PutAsync($"/api/files/{id}/content", Text("new"))).StatusCode.Should().Be(HttpStatusCode.OK);

        Root(await (await c.GetAsync($"/api/files/{id}")).Content.ReadAsStringAsync())
            .GetProperty("data").GetProperty("status").GetString().Should().Be("draft");
        (await anonymous.GetAsync($"/api/files/{id}/content")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_empty_declared_type_is_judged_by_the_same_kind_rule()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadAsync(c, "old");

        var resp = await c.PutAsync($"/api/files/{id}/content", Part(Encoding.UTF8.GetBytes("typeless"), "g.txt", ""));

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        (await ContentAsync(c, id)).Should().Be("typeless");
    }
}
