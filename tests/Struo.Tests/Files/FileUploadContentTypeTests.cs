using System.Text;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Application.Files;
using Struo.Application.Localization;
using Struo.Domain.Localization;
using Struo.Domain.Query;
using Struo.Infrastructure.Files;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Tests.Support;
using Xunit;
using File = Struo.Infrastructure.Files.File;

namespace Struo.Tests.Files;

// The declared content type is normalised to its bare media type before the allow-list, the
// signature check, the blob store and the file row see it.
public sealed class FileUploadContentTypeTests : IDisposable
{
    private sealed class RecordingStorage : IFileStorage
    {
        public List<(string Key, string ContentType)> Saved { get; } = [];

        public Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default)
        {
            Saved.Add((key, contentType));
            return Task.CompletedTask;
        }

        public Task<Stream> OpenReadAsync(string key, CancellationToken ct = default) => Task.FromResult<Stream>(new MemoryStream());
        public Task DeleteAsync(string key, CancellationToken ct = default) => Task.CompletedTask;
        public IAsyncEnumerable<StoredBlob> ListAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public bool SupportsPresignedUrls => false;
        public Task<string?> GetPresignedUrlAsync(string key, TimeSpan ttl, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private sealed class NoopImages : IImageDimensionReader
    {
        public (int Width, int Height)? TryRead(Stream seekable, string contentType) => null;
    }

    private sealed class StubLanguages : ILanguageProvider
    {
        public Task<IReadOnlyList<LanguageInfo>> GetEnabledAsync() => Task.FromResult<IReadOnlyList<LanguageInfo>>([]);
        public Task<string> DefaultCodeAsync() => Task.FromResult("en");
        public Task<bool> IsEnabledAsync(string code) => Task.FromResult(true);
        public Task<string?> CanonicalizeAsync(string code) => Task.FromResult<string?>(code);
        public void Invalidate() { }
    }

    private static readonly Guid Tester = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0, 0];
    private static readonly byte[] Avif =
        [0, 0, 0, 16, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'a', (byte)'v', (byte)'i', (byte)'f', 0, 0, 0, 0];

    private readonly ITestDatabase _file = TestBackend.CreateUnitDatabase();
    private readonly ISqlSugarClient _db;
    private readonly SqlSugarItemRepository _repo;
    private readonly RecordingStorage _storage = new();

    public FileUploadContentTypeTests()
    {
        _db = SqlSugarClientFactory.Create(_file.Options(), new TestCurrentUserAccessor(Tester));
        _db.CodeFirst.InitTables<File>();
        _db.CodeFirst.InitTables<FileTranslation>();
        _db.CodeFirst.InitTables<MediaFolder>();
        var collections = MetadataScanner.ScanTypes([typeof(File), typeof(MediaFolder)]);
        var provider = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors([typeof(File), typeof(MediaFolder)]));
        var types = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["file"] = typeof(File), ["mediafolder"] = typeof(MediaFolder),
        };
        _repo = new SqlSugarItemRepository(_db, registry, new RelationshipGraph(collections, types), provider, new StruoQueryOptions());
    }

    public void Dispose() => _file.Dispose();

    private FileService Service(params string[] allowed) =>
        new(_db,
            new FileStorageServices(_storage, new NoopImages(), new FileStorageOptions { AllowedContentTypes = allowed }),
            new FileServiceCollaborators(_repo, new StubLanguages(), new TestCurrentUserAccessor(Tester)));

    private static Task<File> Upload(FileService svc, byte[] bytes, string contentType, string name = "x.bin") =>
        svc.UploadAsync(new MemoryStream(bytes), name, contentType, bytes.Length);

    [Fact]
    public async Task Parameters_are_dropped_from_the_stored_and_the_blob_content_type()
    {
        var file = await Upload(Service(), Encoding.UTF8.GetBytes("hello"), "text/plain; charset=utf-8");

        file.ContentType.Should().Be("text/plain");
        (await _db.Queryable<File>().In(file.Id).FirstAsync())!.ContentType.Should().Be("text/plain");
        _storage.Saved.Single().ContentType.Should().Be("text/plain");
    }

    [Fact]
    public async Task A_png_with_a_parameter_is_treated_as_png_and_still_needs_png_bytes()
    {
        var svc = Service("image/png");

        (await Upload(svc, Png, "IMAGE/PNG; x=1")).ContentType.Should().Be("image/png");

        var html = () => Upload(svc, Encoding.ASCII.GetBytes("<script>alert(1)</script>"), "image/png; x=1");
        await html.Should().ThrowAsync<QueryException>();
    }

    [Theory]
    [InlineData("not a content type")]
    [InlineData("")]
    [InlineData("image/png, image/gif")]
    public async Task An_unparsable_content_type_is_rejected_even_when_the_allow_list_is_empty(string declared)
    {
        var act = () => Upload(Service(), [1, 2, 3], declared);

        await act.Should().ThrowAsync<QueryException>();
        _storage.Saved.Should().BeEmpty();
    }

    [Fact]
    public async Task A_content_type_longer_than_255_characters_is_rejected()
    {
        var act = () => Upload(Service(), [1, 2, 3], "text/" + new string('a', 251));

        await act.Should().ThrowAsync<QueryException>();
        _storage.Saved.Should().BeEmpty();
    }

    [Fact]
    public async Task A_real_avif_header_is_accepted_and_other_bytes_declared_avif_are_rejected()
    {
        var svc = Service();

        (await Upload(svc, Avif, "image/avif")).ContentType.Should().Be("image/avif");

        await ((Func<Task>)(() => Upload(svc, Png, "image/avif"))).Should().ThrowAsync<QueryException>();
        await ((Func<Task>)(() => Upload(svc, Encoding.ASCII.GetBytes("<html></html>"), "image/avif")))
            .Should().ThrowAsync<QueryException>();
    }

    [Fact]
    public async Task An_over_long_file_extension_is_left_out_of_the_storage_key()
    {
        var file = await Upload(Service(), [1, 2, 3], "application/octet-stream", "a." + new string('z', 40));

        file.StorageKey.Should().NotContain(".");
        StorageKey.IsStorageKey(file.StorageKey).Should().BeTrue();
    }

    // Returns at most `chunk` bytes per read, like a socket delivering a request body in small pieces.
    private sealed class TrickleStream(byte[] bytes, int chunk) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, chunk));

        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, chunk)]);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, chunk)], ct);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            base.ReadAsync(buffer, offset, Math.Min(count, chunk), ct);
    }

    [Fact]
    public async Task The_signature_check_sees_the_whole_header_when_the_stream_delivers_it_in_small_reads()
    {
        byte[] avif =
        [
            0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'i', (byte)'f', (byte)'1', 0, 0, 0, 0,
            (byte)'m', (byte)'i', (byte)'a', (byte)'f', (byte)'a', (byte)'v', (byte)'i', (byte)'f',
        ];

        var file = await Service().UploadAsync(new TrickleStream(avif, 3), "a.avif", "image/avif", avif.Length);

        file.ContentType.Should().Be("image/avif");
    }

    [Fact]
    public async Task The_content_type_can_be_passed_as_a_named_argument()
    {
        var file = await Service().UploadAsync(
            new MemoryStream([1, 2, 3]), fileName: "a.txt", contentType: "text/plain; charset=utf-8", length: 3);

        file.ContentType.Should().Be("text/plain");
    }
}
