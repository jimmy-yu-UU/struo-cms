using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Struo.Tests.Support;
using Xunit;
using File = Struo.Infrastructure.Files.File;

namespace Struo.Tests.Files;

// A row whose stored content type is not a media type is served as application/octet-stream.
[Collection("ApiIntegration")]
public class FileDownloadStoredContentTypeTests(ApiFactory factory)
{
    private async Task<Guid> UploadWithStoredTypeAsync(HttpClient client, string storedType)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes("payload"));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        var resp = await client.PostAsync("/api/files", new MultipartFormDataContent { { content, "file", "f.txt" } });
        resp.EnsureSuccessStatusCode();
        var id = Guid.Parse(JsonDocument.Parse(await resp.Content.ReadAsStringAsync())
            .RootElement.GetProperty("data").GetProperty("id").GetString()!);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
        await db.Updateable<File>().SetColumns(f => f.ContentType == storedType).Where(f => f.Id == id).ExecuteCommandAsync();
        return id;
    }

    [Theory]
    [InlineData("not a content type")]
    [InlineData("")]
    [InlineData("text/plain, text/html")]
    public async Task A_stored_content_type_that_is_not_a_media_type_is_served_as_octet_stream_attachment(string stored)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadWithStoredTypeAsync(client, stored);

        var resp = await client.GetAsync($"/api/files/{id}/content");

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Content.Headers.ContentType!.MediaType.Should().Be("application/octet-stream");
        resp.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        (await resp.Content.ReadAsStringAsync()).Should().Be("payload");
    }

    [Fact]
    public async Task A_valid_stored_content_type_is_served_as_stored()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadWithStoredTypeAsync(client, "text/plain");

        var resp = await client.GetAsync($"/api/files/{id}/content");

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");
    }

    // The test host does not enforce Kestrel's ASCII-only header rule, so the served Content-Type
    // value is asserted: it is the bare media type, with no parameter.
    [Theory]
    [InlineData("text/plain; x=\"\u00e9\"", "text/plain")]
    [InlineData("a/b; x=\"\u0001\"", "a/b")]
    [InlineData("Text/Plain; charset=utf-8", "text/plain")]
    [InlineData("image/*", "application/octet-stream")]
    public async Task A_stored_content_type_with_parameters_is_served_as_its_bare_media_type(string stored, string expected)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var id = await UploadWithStoredTypeAsync(client, stored);

        var resp = await client.GetAsync($"/api/files/{id}/content");

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Content.Headers.ContentType!.ToString().Should().Be(expected);
    }
}
