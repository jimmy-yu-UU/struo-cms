using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NetVips;
using Struo.Application.Files;
using Struo.Domain.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Files;

/// <summary>
/// A download that read the row before a replace and then found its blob gone is served the new content
/// once; a blob that is missing while the row still points at it stays a 404.
/// </summary>
[Collection("ApiIntegration")]
public class FileDownloadDuringReplaceTests(ApiFactory factory)
{
    // Wraps the configured storage. While armed, every read first runs BeforeRead (the concurrent replace,
    // given the number of the read) and the first MissingReads reads then report the blob as missing, as
    // storage does once the old blob is deleted. A read past MaxReads fails, so a retry loop ends the test.
    private const int MaxReads = 5;

    private sealed class InterceptingStorage : IFileStorage
    {
        private IFileStorage _inner = null!;
        private int _reads;

        public bool Armed { get; set; }
        public int MissingReads { get; set; } = 1;
        public Func<int, Task>? BeforeRead { get; set; }
        public int Reads => _reads;

        public InterceptingStorage Wrap(IFileStorage inner)
        {
            _inner = inner;
            return this;
        }

        public async Task<Stream> OpenReadAsync(string key, CancellationToken ct = default)
        {
            if (!Armed) return await _inner.OpenReadAsync(key, ct);
            var attempt = Interlocked.Increment(ref _reads);
            if (attempt > MaxReads) throw new InvalidOperationException("The blob was read in a loop.");
            if (BeforeRead is not null) await BeforeRead(attempt);
            if (attempt <= MissingReads) throw new FileBlobNotFoundException(key);
            return await _inner.OpenReadAsync(key, ct);
        }

        public Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default) =>
            _inner.SaveAsync(key, content, contentType, ct);
        public Task DeleteAsync(string key, CancellationToken ct = default) => _inner.DeleteAsync(key, ct);
        public IAsyncEnumerable<StoredBlob> ListAsync(CancellationToken ct = default) => _inner.ListAsync(ct);
        public bool SupportsPresignedUrls => _inner.SupportsPresignedUrls;
        public Task<string?> GetPresignedUrlAsync(string key, TimeSpan ttl, CancellationToken ct = default) =>
            _inner.GetPresignedUrlAsync(key, ttl, ct);
    }

    private WebApplicationFactory<Program> Host(InterceptingStorage storage) =>
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            var registered = s.Single(d => d.ServiceType == typeof(IFileStorage));
            s.Remove(registered);
            s.AddSingleton<IFileStorage>(sp => storage.Wrap((IFileStorage)registered.ImplementationFactory!(sp)));
        }));

    private async Task<HttpClient> SignedInAsync(WebApplicationFactory<Program> host)
    {
        await factory.EnsureAdminSeededAsync();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(Struo.Api.Auth.CsrfProtectionMiddleware.HeaderName, "1");
        (await client.PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword })).EnsureSuccessStatusCode();
        return client;
    }

    private static byte[] Png(double red)
    {
        using var black = Image.Black(300, 300, bands: 3);
        using var coloured = black.NewFromImage(red, 0, 0);
        return coloured.Cast(Enums.BandFormat.Uchar).WriteToBuffer(".png");
    }

    private static MultipartFormDataContent Part(byte[] bytes, string name, string contentType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { content, "file", name } };
    }

    private static async Task<string> UploadAsync(HttpClient c, byte[] bytes, string name, string contentType)
    {
        var resp = await c.PostAsync("/api/files", Part(bytes, name, contentType));
        resp.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("id").GetString()!;
    }

    private static async Task ReplaceAsync(HttpClient c, string id, byte[] bytes, string name, string contentType) =>
        (await c.PutAsync($"/api/files/{id}/content", Part(bytes, name, contentType))).EnsureSuccessStatusCode();

    [Fact]
    public async Task A_download_that_read_the_row_before_a_replace_gets_the_new_content()
    {
        var storage = new InterceptingStorage();
        using var host = Host(storage);
        var c = await SignedInAsync(host);
        var id = await UploadAsync(c, Encoding.UTF8.GetBytes("old"), "f.txt", "text/plain");
        storage.Armed = true;
        storage.BeforeRead = n =>
            n == 1 ? ReplaceAsync(c, id, Encoding.UTF8.GetBytes("new"), "g.txt", "text/plain") : Task.CompletedTask;

        var resp = await c.GetAsync($"/api/files/{id}/content");

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        (await resp.Content.ReadAsStringAsync()).Should().Be("new");
        resp.Content.Headers.ContentDisposition!.FileName.Should().Be("g.txt");
        storage.Reads.Should().Be(2);
    }

    [Fact]
    public async Task A_thumbnail_request_that_read_the_row_before_a_replace_gets_the_new_content()
    {
        var storage = new InterceptingStorage();
        using var host = Host(storage);
        var c = await SignedInAsync(host);
        var red = Png(255);
        var id = await UploadAsync(c, Png(0), "img.png", "image/png");
        storage.Armed = true;
        storage.BeforeRead = n => n == 1 ? ReplaceAsync(c, id, red, "img.png", "image/png") : Task.CompletedTask;

        var resp = await c.GetAsync($"/api/files/{id}/content?width=64&format=png");

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        using var served = Image.NewFromBuffer(await resp.Content.ReadAsByteArrayAsync());
        served.Width.Should().Be(64);
        using var fromRed = Image.NewFromBuffer(red).ThumbnailImage(64);
        served.Avg().Should().BeApproximately(fromRed.Avg(), 1);
        storage.Reads.Should().Be(2);

        // The variant was keyed to the new version, so the next request is a cache hit on the new bytes:
        // the blob is not read again, and storage would report it missing if it were.
        storage.BeforeRead = null;
        storage.MissingReads = int.MaxValue;
        var again = await c.GetByteArrayAsync($"/api/files/{id}/content?width=64&format=png");
        storage.Reads.Should().Be(2);
        using var cached = Image.NewFromBuffer(again);
        cached.Avg().Should().BeApproximately(fromRed.Avg(), 1);
    }

    [Fact]
    public async Task A_retry_checks_access_again()
    {
        var storage = new InterceptingStorage();
        using var host = Host(storage);
        var c = await SignedInAsync(host);
        var id = await UploadAsync(c, Encoding.UTF8.GetBytes("old"), "f.txt", "text/plain");
        (await c.PutAsJsonAsync($"/api/items/file/{id}", new
        {
            status = "published",
            translations = new Dictionary<string, object> { ["en"] = new { title = "T", alt = (string?)null } }
        })).EnsureSuccessStatusCode();
        var anonymous = host.CreateClient();
        storage.Armed = true;
        storage.BeforeRead = async n =>
        {
            if (n != 1) return;
            await ReplaceAsync(c, id, Encoding.UTF8.GetBytes("new"), "g.txt", "text/plain");
            (await c.PutAsJsonAsync($"/api/items/file/{id}", new
            {
                status = "draft",
                translations = new Dictionary<string, object> { ["en"] = new { title = "T", alt = (string?)null } }
            })).EnsureSuccessStatusCode();
        };

        var resp = await anonymous.GetAsync($"/api/files/{id}/content");

        resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_blob_that_is_really_missing_is_still_404()
    {
        var storage = new InterceptingStorage();
        using var host = Host(storage);
        var c = await SignedInAsync(host);
        var id = await UploadAsync(c, Encoding.UTF8.GetBytes("old"), "f.txt", "text/plain");
        storage.Armed = true;
        storage.MissingReads = int.MaxValue;

        var resp = await c.GetAsync($"/api/files/{id}/content");

        resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        storage.Reads.Should().Be(1, "an unchanged storage key is not read again");
    }

    [Fact]
    public async Task A_second_missing_blob_is_not_retried_again()
    {
        var storage = new InterceptingStorage();
        using var host = Host(storage);
        var c = await SignedInAsync(host);
        var id = await UploadAsync(c, Encoding.UTF8.GetBytes("old"), "f.txt", "text/plain");
        storage.Armed = true;
        storage.MissingReads = int.MaxValue;
        // A replace lands before every read, so the key differs each time the row is read again.
        storage.BeforeRead = n =>
            ReplaceAsync(c, id, Encoding.UTF8.GetBytes("new" + n), "g.txt", "text/plain");

        var resp = await c.GetAsync($"/api/files/{id}/content");

        resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        storage.Reads.Should().Be(2, "the row is read again once, never in a loop");
    }
}
