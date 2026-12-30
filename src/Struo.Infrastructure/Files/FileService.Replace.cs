using Microsoft.Extensions.Logging;
using Struo.Application.Changes;
using Struo.Application.Files;
using Struo.Application.Query;
using Struo.Domain.Auditing;
using Struo.Domain.Query;

namespace Struo.Infrastructure.Files;

public sealed partial class FileService
{
    /// <summary>
    /// Replaces the stored content of a file while its id, content type, status, folder, titles and every
    /// reference to it stay as they are. The new blob is saved under a new key and the row is switched to it
    /// by a version-guarded update; only then is the old blob removed. Returns null when the file does not
    /// exist or is trashed. Throws <see cref="ConcurrencyConflictException"/> when <paramref name="expectedVersion"/>
    /// is not the row's version or the row changed while the content was received, and
    /// <see cref="QueryException"/> when the upload is not the same kind of file (see <see cref="SameFileKind"/>)
    /// or its bytes do not match the file's stored content type. A failure leaves the original readable.
    /// Throws <see cref="InvalidOperationException"/> inside an open transaction: the old blob is deleted right
    /// after the update, which an outer rollback would not undo.
    /// </summary>
    public async Task<File?> ReplaceContentAsync(
        Guid id, Stream content, string fileName, string contentType, long length,
        long? expectedVersion = null, CancellationToken ct = default)
    {
        if (db.Ado.IsAnyTran())
            throw new InvalidOperationException("Replacing a file's content cannot run inside an open transaction.");
        NulCharacter.RequireNone("fileName", fileName);
        var current = await GetAsync(id, ct);
        if (current is null) return null;
        if (expectedVersion is { } expected && expected != current.Version)
            throw new ConcurrencyConflictException(ConcurrencyConflictException.StaleRecordMessage);
        if (!SameFileKind.Matches(current.FileName, current.ContentType, fileName, contentType))
            throw new QueryException(
                $"'{fileName}' is not the same kind of file as '{current.FileName}'. Replace a file with one of the same type.");

        // The stored type, not the declared one, drives the allow-list, the signature check and the blob.
        var replaced = await ReceiveAsync(
            content, current.ContentType, length,
            (buffer, mediaType, dims) => SwitchContentAsync(current, buffer, fileName, mediaType, dims, ct), ct);
        if (replaced is null) return null;

        await NotifyAsync(id, ItemChangeKind.Updated);
        await BlobCleanup.TryDeleteAsync(blobs, current.StorageKey, log);
        await TryRemoveVariantsAsync(id);
        return replaced;
    }

    // Returns null when the row was purged or trashed after it was read; the new blob is then discarded.
    private async Task<File?> SwitchContentAsync(
        File current, Stream buffer, string fileName, string mediaType, (int Width, int Height)? dims,
        CancellationToken ct)
    {
        var key = StorageKey.Create(fileName);
        await blobs.SaveAsync(key, buffer, mediaType, ct);

        // Set once the update has returned the row: from then on a failure may be a commit that lands anyway.
        var updateReturned = false;
        try
        {
            var next = WithNewContent(current, key, fileName, buffer.Length, dims);
            var updated = await repository.InTransactionAsync(async () =>
            {
                var result = await repository.UpdateAsync(FileCollection.Name, current.Id.ToString(), next, ct);
                updateReturned = result is File;
                return result;
            }, ct);
            if (updated is File file) return file;
        }
        catch
        {
            await SettleNewBlobAsync(current.Id, key, updateReturned);
            throw;
        }

        await SettleNewBlobAsync(current.Id, key, updateReturned);
        return null;
    }

    // After the row update returned, a failure may be a commit that lands anyway, so the blob is kept and
    // reported; otherwise it goes once the row is seen not to point at it.
    private async Task SettleNewBlobAsync(Guid fileId, string key, bool updateReturned)
    {
        if (!updateReturned)
        {
            await DiscardUnreferencedBlobAsync(fileId, key);
            return;
        }

        log.LogWarning(
            "Replacing file {FileId} failed after its row update returned; the commit outcome is unknown, so the new blob {StorageKey} is kept.",
            fileId, key);
    }

    private static File WithNewContent(File current, string key, string fileName, long size, (int Width, int Height)? dims) =>
        new()
        {
            Id = current.Id,
            StorageKey = key,
            FileName = ClampFileName(fileName),
            ContentType = current.ContentType,
            Size = size,
            Width = dims?.Width,
            Height = dims?.Height,
            Status = current.Status,
            FolderId = current.FolderId,
            CreatedAt = current.CreatedAt,
            CreatedBy = current.CreatedBy,
            UpdatedAt = current.UpdatedAt,
            UpdatedBy = current.UpdatedBy,
            Version = current.Version,
            DeletedAt = current.DeletedAt,
            DeletedBy = current.DeletedBy,
        };

    // The outcome of a failed update is not known (it may have committed), so the blob goes only once the
    // row is seen not to point at it; a row that cannot be read keeps the blob, which costs disk and nothing else.
    private async Task DiscardUnreferencedBlobAsync(Guid fileId, string key)
    {
        try
        {
            var row = await db.Queryable<File>().ClearFilter<ISoftDeletable>().In(fileId).FirstAsync(CancellationToken.None);
            if (row?.StorageKey == key) return;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Could not read file {FileId} to see whether it points at the new blob {StorageKey}; the blob is kept.", fileId, key);
            return;
        }

        await BlobCleanup.TryDeleteAsync(blobs, key, log);
    }
}
