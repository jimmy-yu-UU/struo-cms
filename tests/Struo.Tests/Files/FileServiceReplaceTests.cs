using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using SqlSugar;
using Struo.Application.Changes;
using Struo.Application.Configuration;
using Struo.Application.Files;
using Struo.Application.Localization;
using Struo.Application.Query;
using Struo.Application.Query.Write;
using Struo.Domain.Localization;
using Struo.Domain.Query;
using Struo.Infrastructure.Changes;
using Struo.Infrastructure.Files;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Tests.Support;
using Xunit;
using File = Struo.Infrastructure.Files.File;
using FileTranslation = Struo.Infrastructure.Files.FileTranslation;

namespace Struo.Tests.Files;

// Replacing a file's content keeps its id and everything that points at it. The old content is not
// recoverable, so the invariant under test is that no path deletes a blob the row points at.
public sealed class FileServiceReplaceTests : IDisposable
{
    private sealed class BlobStorage : IFileStorage
    {
        public readonly Dictionary<string, byte[]> Blobs = [];
        public readonly Dictionary<string, string> Types = [];
        public Action? AfterSave { get; set; }
        public bool FailDelete { get; set; }

        public Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default)
        {
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            Blobs[key] = copy.ToArray();
            Types[key] = contentType;
            AfterSave?.Invoke();
            return Task.CompletedTask;
        }

        public Task<Stream> OpenReadAsync(string key, CancellationToken ct = default) =>
            Task.FromResult<Stream>(new MemoryStream(Blobs[key]));

        public Task DeleteAsync(string key, CancellationToken ct = default)
        {
            if (FailDelete) throw new IOException("storage offline");
            Blobs.Remove(key);
            return Task.CompletedTask;
        }

        public IAsyncEnumerable<StoredBlob> ListAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public bool SupportsPresignedUrls => false;
        public Task<string?> GetPresignedUrlAsync(string key, TimeSpan ttl, CancellationToken ct = default) =>
            Task.FromResult<string?>(null);
    }

    // Width is the byte count and height is 2, so an old and a new image never share dimensions.
    private sealed class LengthImages : IImageDimensionReader
    {
        public (int Width, int Height)? TryRead(Stream seekable, string contentType) =>
            contentType.StartsWith("image/", StringComparison.Ordinal) ? ((int)seekable.Length, 2) : null;
    }

    private sealed class StubLanguages : ILanguageProvider
    {
        public Task<IReadOnlyList<LanguageInfo>> GetEnabledAsync() => Task.FromResult<IReadOnlyList<LanguageInfo>>([]);
        public Task<string> DefaultCodeAsync() => Task.FromResult("en");
        public Task<bool> IsEnabledAsync(string code) => Task.FromResult(true);
        public Task<string?> CanonicalizeAsync(string code) => Task.FromResult<string?>(code);
        public void Invalidate() { }
    }

    private sealed class RecordingVariantCache : IImageVariantCache
    {
        public readonly List<Guid> Removed = [];
        public Task<byte[]?> TryGetAsync(string key, CancellationToken ct) => Task.FromResult<byte[]?>(null);
        public Task SetAsync(string key, byte[] bytes, CancellationToken ct) => Task.CompletedTask;
        public string DeriveKey(Guid fileId, string fileVersion, ImageTransformRequest req) => "";

        public Task RemoveAllForFileAsync(Guid fileId, CancellationToken ct)
        {
            Removed.Add(fileId);
            return Task.CompletedTask;
        }
    }

    // Forwards the two members a replace uses and lets a test break either one.
    private sealed class FaultyRepository(IItemRepository inner) : IItemRepository
    {
        public Exception? UpdateFailure { get; set; }
        public Exception? AfterCommitFailure { get; set; }
        // The transaction body runs, then the transaction rolls back and this is thrown.
        public Exception? RollbackFailure { get; set; }
        // The update is written with no transaction around it and then reports this instead of its result.
        public Exception? FailureAfterWrite { get; set; }

        public async Task<object?> UpdateAsync(string collection, string id, object entity, CancellationToken ct = default)
        {
            if (UpdateFailure is { } failure) throw failure;
            var result = await inner.UpdateAsync(collection, id, entity, ct);
            if (FailureAfterWrite is { } afterWrite) throw afterWrite;
            return result;
        }

        public Task InTransactionAsync(Func<Task> body, CancellationToken ct = default) =>
            inner.InTransactionAsync(body, ct);

        public async Task<T> InTransactionAsync<T>(Func<Task<T>> body, CancellationToken ct = default)
        {
            if (FailureAfterWrite is not null) return await body();
            if (RollbackFailure is { } rollback)
            {
                await inner.InTransactionAsync<T>(async () =>
                {
                    await body();
                    throw rollback;
                }, ct);
            }

            var result = await inner.InTransactionAsync(body, ct);
            if (AfterCommitFailure is { } failure) throw failure;
            return result;
        }

        public Task<QueryResult> QueryAsync(string collection, QueryModel query, IReadOnlyList<string> searchableFields,
            string? queryLocale = null, DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<object?> GetByIdAsync(string collection, string id,
            DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default) =>
            inner.GetByIdAsync(collection, id, deleted, ct);
        public Task<object> CreateAsync(string collection, object entity, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<bool> DeleteAsync(string collection, string id, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<bool> SoftDeleteAsync(string collection, string id, DateTime deletedAt, Guid? deletedBy, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<bool> RestoreAsync(string collection, string id, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<object>> QueryWhereInAsync(string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<object>> QueryWhereInFilteredAsync(string collection, string property, IReadOnlyList<object> values,
            FilterNode? extraFilter, string? queryLocale, int? maxRows = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<object>> QueryEntityWhereInAsync(Type entityType, string propertyName, IReadOnlyList<object> values,
            int? maxRows = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task SyncManyToManyAsync(Type junctionType, string parentFkProperty, string targetFkProperty, string? sortProperty,
            object parentId, IReadOnlyList<JunctionLink> links, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<object>> LoadTranslationsAsync(Type translationType, string fkProperty, string localeProperty,
            IReadOnlyList<object> parentIds, string? locale, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task InsertTranslationsAsync(Type translationType, string fkProperty, string localeProperty,
            IReadOnlyList<string> fieldProperties, object parentId,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> perLocale, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task SyncTranslationsAsync(TranslationSyncRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private static readonly Guid Tester = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly ITestDatabase _file = TestBackend.CreateUnitDatabase();
    private readonly ISqlSugarClient _db;
    private readonly BlobStorage _storage = new();
    private readonly ListLogger<FileService> _log = new();
    private readonly RecordingItemChangeListener _listener = new();
    private readonly RecordingVariantCache _variants = new();
    private readonly FaultyRepository _repo;
    private readonly FileService _svc;

    public FileServiceReplaceTests()
    {
        _db = SqlSugarClientFactory.Create(_file.Options(), new TestCurrentUserAccessor(Tester));
        _db.CodeFirst.InitTables<File>();
        _db.CodeFirst.InitTables<FileTranslation>();
        _db.CodeFirst.InitTables<MediaFolder>();
        var types = new[] { typeof(File), typeof(MediaFolder) };
        var collections = MetadataScanner.ScanTypes(types);
        var provider = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var graph = new RelationshipGraph(collections, new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["file"] = typeof(File),
            ["mediafolder"] = typeof(MediaFolder),
        });
        _repo = new FaultyRepository(new SqlSugarItemRepository(_db, registry, graph, provider, new StruoQueryOptions()));
        _svc = new FileService(
            _db, new FileStorageServices(_storage, new LengthImages(), new FileStorageOptions()),
            new FileServiceCollaborators(_repo, new StubLanguages(), new TestCurrentUserAccessor(Tester)),
            notifier: new ItemChangeNotifier([_listener], new ListLogger<ItemChangeNotifier>()),
            logger: _log, variantCache: _variants);
    }

    public void Dispose() => _file.Dispose();

    private static readonly Guid Seeder = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    private async Task<Guid> SeedFolderAsync()
    {
        var folder = new MediaFolder { Id = Guid.NewGuid(), Name = "Folder" };
        await _db.Insertable(folder).ExecuteCommandAsync();
        return folder.Id;
    }

    private async Task<File> SeedAsync(
        string name, string type, byte[]? bytes = null, int width = 1, Guid? folderId = null)
    {
        var key = $"seed/{Guid.NewGuid():N}";
        _storage.Blobs[key] = bytes ?? [1, 2, 3];
        var row = new File
        {
            Id = Guid.NewGuid(), StorageKey = key, FileName = name, ContentType = type, Size = 3, Width = width,
            Height = width, Status = "published", FolderId = folderId, Version = 3,
            CreatedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        };
        await _db.Insertable(row).ExecuteCommandAsync();
        await _db.Insertable(new FileTranslation { FileId = row.Id, Locale = "en", Title = "Keep me" }).ExecuteCommandAsync();
        // The audit hook stamps the current user on insert; a column expression leaves it alone.
        await _db.Updateable<File>().SetColumns(f => new File { UpdatedBy = Seeder }).Where(f => f.Id == row.Id)
            .ExecuteCommandAsync();
        return (await _svc.GetAsync(row.Id))!;
    }

    private Task<File?> ReplaceAsync(
        Guid id, string name, string type, byte[] bytes, long? version = null, CancellationToken ct = default) =>
        _svc.ReplaceContentAsync(id, new MemoryStream(bytes), name, type, bytes.Length, version, ct);

    private static byte[] Png(int extra) => [.. PngSignature, .. new byte[extra]];

    private async Task<File> RowAsync(Guid id) =>
        (await _db.Queryable<File>().ClearFilter<Struo.Domain.Auditing.ISoftDeletable>().In(id).FirstAsync())!;

    private void AssertUntouched(File before)
    {
        _storage.Blobs.Keys.Should().BeEquivalentTo([before.StorageKey]);
    }

    [Fact]
    public async Task Replace_keeps_identity_and_swaps_the_content()
    {
        var folderId = await SeedFolderAsync();
        var old = await SeedAsync("a.png", "image/png", Png(1), width: 5, folderId: folderId);
        old.FolderId.Should().Be(folderId);
        old.UpdatedBy.Should().Be(Seeder).And.NotBe(Tester);
        var bytes = Png(40);

        var result = await ReplaceAsync(old.Id, "b.png", "image/png", bytes);

        result.Should().NotBeNull();
        var row = await RowAsync(old.Id);
        row.Id.Should().Be(old.Id);
        row.Status.Should().Be(old.Status);
        row.FolderId.Should().Be(old.FolderId);
        row.CreatedAt.Should().Be(old.CreatedAt);
        row.ContentType.Should().Be("image/png");
        (await _db.Queryable<FileTranslation>().Where(t => t.FileId == old.Id).SingleAsync()).Title.Should().Be("Keep me");
        row.FileName.Should().Be("b.png");
        row.Size.Should().Be(bytes.Length);
        row.Width.Should().Be(bytes.Length);
        row.Height.Should().Be(2);
        row.Version.Should().Be(old.Version + 1);
        row.UpdatedBy.Should().Be(Tester);
        row.StorageKey.Should().NotBe(old.StorageKey);
        _storage.Blobs.Keys.Should().BeEquivalentTo([row.StorageKey]);
        _storage.Blobs[row.StorageKey].Should().Equal(bytes);
        result!.StorageKey.Should().Be(row.StorageKey);
        result.Version.Should().Be(row.Version);
    }

    [Fact]
    public async Task Replace_announces_one_Updated_change()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");

        await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [9, 9]);

        var change = _listener.Calls.Should().ContainSingle().Subject.Should().ContainSingle().Subject;
        (change.Collection, change.Id, change.Kind).Should().Be(("file", old.Id.ToString(), ItemChangeKind.Updated));
    }

    [Fact]
    public async Task Replace_removes_the_cached_variants()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");

        await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [9, 9]);

        _variants.Removed.Should().Equal(old.Id);
    }

    [Fact]
    public async Task Unknown_or_trashed_file_returns_null_and_stores_nothing()
    {
        var trashed = await SeedAsync("a.bin", "application/octet-stream");
        await _db.Updateable<File>().SetColumns(f => new File { DeletedAt = DateTime.UtcNow })
            .Where(f => f.Id == trashed.Id).ExecuteCommandAsync();

        (await ReplaceAsync(Guid.NewGuid(), "b.bin", "application/octet-stream", [1])).Should().BeNull();
        (await ReplaceAsync(trashed.Id, "b.bin", "application/octet-stream", [1])).Should().BeNull();

        _storage.Blobs.Keys.Should().BeEquivalentTo([trashed.StorageKey]);
        _listener.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData("a.zip", "application/x-zip-compressed", "b.ZIP", "application/zip")]
    [InlineData("a.csv", "text/csv", "b.csv", "application/vnd.ms-excel")]
    [InlineData("a.md", "text/markdown", "b.md", "")]
    [InlineData("a.jpg", "image/jpeg", "b.jpeg", "image/jpeg")]
    [InlineData("a", "application/octet-stream", "b", "application/octet-stream")]
    public async Task The_same_kind_of_file_is_accepted(string oldName, string oldType, string newName, string newType)
    {
        var old = await SeedAsync(oldName, oldType);
        var bytes = oldType == "image/jpeg" ? new byte[] { 0xFF, 0xD8, 0xFF, 1 } : [7, 7, 7];

        var result = await ReplaceAsync(old.Id, newName, newType, bytes);

        result.Should().NotBeNull();
        var row = await RowAsync(old.Id);
        row.ContentType.Should().Be(oldType);
        row.FileName.Should().Be(newName);
        _storage.Types[row.StorageKey].Should().Be(oldType);
        _storage.Blobs.Keys.Should().BeEquivalentTo([row.StorageKey]);
    }

    [Theory]
    [InlineData("a.jpg", "image/jpeg", "b.webp", "image/webp")]
    [InlineData("a.pdf", "application/pdf", "b.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData("a.dwg", "application/octet-stream", "b.psd", "application/octet-stream")]
    [InlineData("a.png", "image/png", "noextension", "application/octet-stream")]
    public async Task Another_kind_of_file_is_refused_before_anything_is_stored(
        string oldName, string oldType, string newName, string newType)
    {
        var old = await SeedAsync(oldName, oldType);

        var act = async () => await ReplaceAsync(old.Id, newName, newType, [1, 2, 3]);

        var thrown = await act.Should().ThrowAsync<QueryException>();
        thrown.Which.Message.Should().Contain(oldName).And.Contain(newName);
        AssertUntouched(old);
        (await RowAsync(old.Id)).Version.Should().Be(old.Version);
    }

    [Fact]
    public async Task Content_type_compares_without_parameters_and_case()
    {
        var old = await SeedAsync("a.txt", "Text/Plain; charset=utf-8");

        var result = await ReplaceAsync(old.Id, "b.log", "text/plain", [1, 2]);

        result.Should().NotBeNull();
        (await RowAsync(old.Id)).ContentType.Should().Be("Text/Plain; charset=utf-8");
    }

    [Fact]
    public async Task Bytes_that_do_not_match_the_type_are_refused()
    {
        var old = await SeedAsync("a.png", "image/png", Png(1));

        var act = async () => await ReplaceAsync(old.Id, "b.png", "text/plain", "just text, not a png"u8.ToArray());

        await act.Should().ThrowAsync<QueryException>();
        AssertUntouched(old);
        (await RowAsync(old.Id)).Version.Should().Be(old.Version);
    }

    [Fact]
    public async Task Stale_expected_version_conflicts_and_stores_nothing()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");

        var act = async () => await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [1], old.Version - 1);

        await act.Should().ThrowAsync<ConcurrencyConflictException>();
        AssertUntouched(old);
    }

    [Fact]
    public async Task A_row_changed_while_the_blob_was_saved_conflicts()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");
        _storage.AfterSave = () =>
        {
            _storage.AfterSave = null;
            ReplaceAsync(old.Id, "inner.bin", "application/octet-stream", [4, 4]).GetAwaiter().GetResult();
        };

        var act = async () => await ReplaceAsync(old.Id, "outer.bin", "application/octet-stream", [5, 5, 5]);

        await act.Should().ThrowAsync<ConcurrencyConflictException>();
        var row = await RowAsync(old.Id);
        row.FileName.Should().Be("inner.bin");
        _storage.Blobs.Keys.Should().BeEquivalentTo([row.StorageKey]);
        _storage.Blobs[row.StorageKey].Should().Equal(4, 4);
    }

    [Fact]
    public async Task Cancellation_or_database_failure_keeps_the_original()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");

        using var cts = new CancellationTokenSource();
        _storage.AfterSave = () => cts.Cancel();
        var cancelled = async () => await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [1], ct: cts.Token);
        // The connection layer may wrap the cancellation; either way the original exception surfaces.
        var thrown = await cancelled.Should().ThrowAsync<Exception>();
        (thrown.Which is OperationCanceledException || thrown.Which.Message.Contains("canceled", StringComparison.OrdinalIgnoreCase))
            .Should().BeTrue();
        _storage.AfterSave = null;
        AssertUntouched(old);
        (await RowAsync(old.Id)).Version.Should().Be(old.Version);

        _repo.UpdateFailure = new InvalidOperationException("database offline");
        var failed = async () => await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [1]);
        (await failed.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("database offline");
        AssertUntouched(old);
        (await RowAsync(old.Id)).StorageKey.Should().Be(old.StorageKey);
        _listener.Calls.Should().BeEmpty();
    }

    // The commit went through, so the update's own return is the evidence and the blob stays.
    [Fact]
    public async Task A_new_blob_the_row_already_points_at_is_never_deleted()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");
        _repo.AfterCommitFailure = new IOException("connection lost after commit");

        var act = async () => await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [8, 8]);

        (await act.Should().ThrowAsync<IOException>()).Which.Message.Should().Contain("after commit");
        var row = await RowAsync(old.Id);
        row.StorageKey.Should().NotBe(old.StorageKey);
        _storage.Blobs[row.StorageKey].Should().Equal(8, 8);
    }

    // The update fails before it reports a row, so only the re-read can tell the new blob is in use.
    [Fact]
    public async Task A_new_blob_the_row_points_at_is_kept_when_the_update_reports_failure()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");
        _repo.FailureAfterWrite = new IOException("reply lost");

        var act = async () => await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [8, 8]);

        (await act.Should().ThrowAsync<IOException>()).Which.Message.Should().Be("reply lost");
        var row = await RowAsync(old.Id);
        row.StorageKey.Should().NotBe(old.StorageKey);
        _storage.Blobs[row.StorageKey].Should().Equal(8, 8);
        _log.Entries.Should().NotContain(e => e.Level == LogLevel.Warning);
    }

    // The commit outcome is unknown, so the new blob is kept even though the re-read would show the old key.
    [Fact]
    public async Task A_failure_after_the_update_returned_keeps_the_new_blob_and_warns_once()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");
        _repo.RollbackFailure = new IOException("connection lost during commit");

        var act = async () => await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [8, 8]);

        (await act.Should().ThrowAsync<IOException>()).Which.Message.Should().Contain("during commit");
        var row = await RowAsync(old.Id);
        row.StorageKey.Should().Be(old.StorageKey);
        row.Version.Should().Be(old.Version);
        _storage.Blobs.Should().HaveCount(2);
        _storage.Blobs[old.StorageKey].Should().Equal(1, 2, 3);
        _storage.Blobs.Values.Should().Contain(b => b.SequenceEqual(new byte[] { 8, 8 }));
        var warning = _log.Entries.Where(e => e.Level == LogLevel.Warning).Should().ContainSingle().Subject;
        warning.Message.Should().Contain(old.Id.ToString())
            .And.Contain(_storage.Blobs.Keys.Single(k => k != old.StorageKey));
        _listener.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task An_unreadable_row_leaves_the_new_blob()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");
        _storage.AfterSave = () =>
            _db.DbMaintenance.DropTable(_db.EntityMaintenance.GetEntityInfo<File>().DbTableName);

        var act = async () => await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [8, 8]);

        await act.Should().ThrowAsync<Exception>();
        _storage.Blobs.Should().HaveCount(2);
        _log.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task Failed_delete_of_the_old_blob_is_logged_and_the_replace_succeeds()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");
        _storage.FailDelete = true;

        var result = await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [8, 8]);

        result.Should().NotBeNull();
        result!.StorageKey.Should().NotBe(old.StorageKey);
        _log.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains(old.StorageKey));
        _variants.Removed.Should().Equal(old.Id);
    }

    [Fact]
    public async Task A_matching_expected_version_succeeds()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");

        var result = await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [6, 6], old.Version);

        result.Should().NotBeNull();
        result!.Version.Should().Be(old.Version + 1);
    }

    // The update finds the row trashed, so it reports no row and the replace answers null (not found).
    [Fact]
    public async Task A_file_trashed_while_the_blob_is_saved_is_not_changed_and_leaves_no_new_blob()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");
        _storage.AfterSave = () => _db.Updateable<File>()
            .SetColumns(f => new File { DeletedAt = DateTime.UtcNow }).Where(f => f.Id == old.Id).ExecuteCommand();

        var result = await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [6, 6]);

        result.Should().BeNull();
        AssertUntouched(old);
        var row = await RowAsync(old.Id);
        row.StorageKey.Should().Be(old.StorageKey);
        row.FileName.Should().Be("a.bin");
        row.Version.Should().Be(old.Version);
        _variants.Removed.Should().BeEmpty();
        _listener.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Replace_inside_an_open_transaction_is_refused_and_changes_nothing()
    {
        var old = await SeedAsync("a.bin", "application/octet-stream");
        _db.Ado.BeginTran();
        try
        {
            var act = async () => await ReplaceAsync(old.Id, "b.bin", "application/octet-stream", [6, 6]);

            await act.Should().ThrowAsync<InvalidOperationException>();
        }
        finally
        {
            _db.Ado.RollbackTran();
        }

        AssertUntouched(old);
        var row = await RowAsync(old.Id);
        row.StorageKey.Should().Be(old.StorageKey);
        row.Version.Should().Be(old.Version);
        _listener.Calls.Should().BeEmpty();
    }
}
