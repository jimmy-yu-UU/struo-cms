using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Struo.Api.Auth;
using Struo.Api.Http;
using ErrorCodes = Struo.Api.Http.ErrorCodes; // disambiguates from the global `HotChocolate.ErrorCodes` using (GraphQl)
using Struo.Application.Files;
using Struo.Application.Security;
using Struo.Domain.Query;
// Alias to avoid importing the Struo.Infrastructure.Files namespace, whose `File` type would
// clash with ControllerBase.File(...) used by the download action.
using FileService = Struo.Infrastructure.Files.FileService;

namespace Struo.Api.Controllers;

[ApiController]
[Route("api/files")]
public sealed class FilesController(
    FileService files, IFileStorage storage, FileStorageOptions options, IFileAccessPolicy access,
    ImageTransformServices images, IPermissionService permissions, ILogger<FilesController> logger)
    : ControllerBase
{
    // The media library is the "file" collection. Mutations go through the dedicated file storage
    // pipeline rather than the generic ItemService, so RBAC must be enforced here too — otherwise any
    // authenticated caller (incl. a role-less SSO user) could upload or delete any file, bypassing the
    // per-collection grants that govern every other collection. That RBAC policy lives in
    // IFileAccessPolicy so it isn't duplicated with PermissionResolutionMiddleware.
    [HttpPost]
    [Authorize(AuthenticationSchemes = AuthSchemes.CookieOrBearer)]
    [TypeFilter<UploadBodyLimitFilter>]
    public async Task<IActionResult> Upload(CancellationToken ct)
    {
        var part = await ReadFilePartAsync(ct);
        if (part.Failure is not null) return part.Failure;
        var form = part.Form!;
        var file = part.File!;

        Guid? folderId = null;
        var folderRaw = form["folderId"].ToString();
        if (!string.IsNullOrEmpty(folderRaw))
        {
            // The folder id links a mediaFolder row: it needs read on mediaFolder, decided before the id is parsed or looked up.
            if (!permissions.CanRead(FileCollection.FolderName))
                throw Struo.Application.Query.RelationTargetReadGuard.ReadDenied(FileCollection.FolderName);
            if (!Guid.TryParse(folderRaw, out var parsedFolder))
                return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput, "Invalid 'folderId'.");
            // The all-zero id is the no-link value of a foreign key, so it names no folder, as an absent id does.
            if (parsedFolder != Guid.Empty) folderId = parsedFolder;
        }

        await using var stream = file.OpenReadStream();
        var created = await files.UploadAsync(stream, file.FileName, file.ContentType, file.Length, folderId, ct);
        return Created($"/api/files/{created.Id}", new
        {
            id = created.Id, fileName = created.FileName, contentType = created.ContentType,
            size = created.Size, width = created.Width, height = created.Height, status = created.Status,
            folderId = created.FolderId
        });
    }

    // Replaces the content of an existing file; the id, URL, content type, status, folder, titles and every
    // reference to the file stay as they are. The write grant is checked, and an over-cap body refused,
    // by UploadBodyLimitFilter before any of the body is read.
    [HttpPut("{id:guid}/content")]
    [Authorize(AuthenticationSchemes = AuthSchemes.CookieOrBearer)]
    [TypeFilter<UploadBodyLimitFilter>]
    public async Task<IActionResult> Replace(Guid id, CancellationToken ct)
    {
        var part = await ReadFilePartAsync(ct);
        if (part.Failure is not null) return part.Failure;
        var file = part.File!;
        var expectedVersion = ParseExpectedVersion(part.Form!["version"].ToString());

        // A browser does not know the type of a file it was given, so the declared type may be empty; the
        // service judges the upload by the same-kind rule rather than by the declared type alone.
        await using var stream = file.OpenReadStream();
        var replaced = await files.ReplaceContentAsync(
            id, stream, file.FileName, file.ContentType, file.Length, expectedVersion, ct);
        if (replaced is null) return NotFound();
        return Ok(new
        {
            id = replaced.Id, fileName = replaced.FileName, contentType = replaced.ContentType,
            size = replaced.Size, width = replaced.Width, height = replaced.Height, status = replaced.Status,
            folderId = replaced.FolderId, version = replaced.Version
        });
    }

    // The multipart `file` part of an upload or a replace, or the 400 that answers a request without one.
    private readonly record struct FilePart(IFormCollection? Form, IFormFile? File, IActionResult? Failure);

    private async Task<FilePart> ReadFilePartAsync(CancellationToken ct)
    {
        if (!access.CanWrite())
            throw new PermissionDeniedException("Write not permitted.");
        if (!Request.HasFormContentType)
            return new(null, null, ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput, "Expected multipart/form-data."));
        var form = await Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file");
        return file is null
            ? new(form, null, ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput, "Missing 'file' part."))
            : new(form, file, null);
    }

    // An absent or empty `version` field means no check; anything else must be one integer.
    private static long? ParseExpectedVersion(string raw)
    {
        if (raw.Length == 0) return null;
        return long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var version)
            ? version
            : throw new InvalidVersionException("version must be an integer.");
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var row = await files.GetAsync(id, ct);
        if (row is null) return NotFound();
        // A non-published file needs a signed-in caller holding the file write grant, not merely a
        // logged-in session (a role-less JIT/SSO user could otherwise fetch any draft). 404 (not 403)
        // so existence isn't leaked.
        if (row.Status != "published" && !access.CanReadUnpublished()) return NotFound();
        return Ok(new
        {
            id = row.Id, fileName = row.FileName, contentType = row.ContentType,
            size = row.Size, width = row.Width, height = row.Height, status = row.Status,
            folderId = row.FolderId
        });
    }

    [HttpGet("{id:guid}/content")]
    public async Task<IActionResult> Download(
        Guid id,
        [FromQuery] int? width, [FromQuery] int? height,
        [FromQuery] string? format, [FromQuery] string? fit, [FromQuery] int? quality,
        CancellationToken ct = default)
    {
        var row = await ReadServableRowAsync(id, ct);
        if (row is null) return NotFound();
        var query = new RawImageTransformQuery(width, height, format, fit, quality);

        try
        {
            return await ServeAsync(row, query, ct);
        }
        catch (FileBlobNotFoundException)
        {
            // A replace that committed after the row was read has already removed the old blob. The row
            // is read again with the same checks, and its content is served once if the key changed.
            // Nothing has been written to the response yet: the stream starts only after the blob opened.
            var current = await ReadServableRowAsync(id, ct);
            if (current is null) return NotFound();
            if (current.StorageKey == row.StorageKey) throw;
            return await ServeAsync(current, query, ct);
        }
    }

    // The row of a file the caller may read, or null. A non-published file needs a signed-in caller
    // holding the file write grant, not merely a logged-in session. 404 (not 403) so existence isn't leaked.
    private async Task<Struo.Infrastructure.Files.File?> ReadServableRowAsync(Guid id, CancellationToken ct)
    {
        var row = await files.GetAsync(id, ct);
        if (row is null) return null;
        return row.Status != "published" && !access.CanReadUnpublished() ? null : row;
    }

    private async Task<IActionResult> ServeAsync(
        Struo.Infrastructure.Files.File row, RawImageTransformQuery query, CancellationToken ct)
    {
        var id = row.Id;

        // On-the-fly image transform. Only when the caller actually asked for one (at least one
        // of width/height/format present), the content behind this row is a transformable image type, and
        // the feature is enabled. Otherwise fall straight through to the existing passthrough behavior below —
        // unchanged for every non-image file and for image requests with no transform params.
        var imageTransform = options.ImageTransform;
        var wantsTransform = imageTransform.Enabled
            && (query.Width is not null || query.Height is not null || query.Format is not null)
            && imageTransform.TransformableContentTypes.Contains(row.ContentType, StringComparer.OrdinalIgnoreCase);

        if (wantsTransform)
        {
            if (!ImageTransformRequestNormalizer.TryNormalize(query, imageTransform, out var req, out var requestError))
                return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput, requestError);

            // Version stamp: row.Version (AuditableEntity's optimistic-concurrency counter) rather than
            // UpdatedAt, because UpdatedAt is a non-nullable DateTime here (no "unset" sentinel to
            // reason about) and Version is already the codebase's existing monotonic per-row change
            // counter — it increments on every update, including a replace of the content, so stale
            // variants naturally miss instead of serving bytes from a since-replaced file.
            var fileVersion = row.Version.ToString();
            var key = images.Cache.DeriveKey(id, fileVersion, req);

            var cached = await images.Cache.TryGetAsync(key, ct);
            if (cached is not null)
                return File(cached, ImageContentTypes.ContentTypeFor(req.Format));

            var gated = await TransformUnderGateAsync(row, key, req, imageTransform, ct);
            if (gated.Response is not null) return gated.Response;
            var transformed = gated.Transformed!.Value;

            // The gate slot is already released: the cache write's size sweep must not hold it.
            try
            {
                await images.Cache.SetAsync(key, transformed.Bytes, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // An unwritable cache (disk full, read-only directory) costs only the caching.
                logger.LogWarning(ex, "Image variant {VariantKey} for file {FileId} could not be cached; serving it uncached.", key, id);
            }

            await RemoveVariantsOfPurgedFileAsync(id);
            return File(transformed.Bytes, transformed.ContentType);
        }

        // The admin SPA loads thumbnails/previews from this endpoint, so by default the API streams
        // the bytes itself. Redirecting to storage is an explicit deployment opt-in
        // (Struo:Files:PresignedRedirect) for setups where the browser can reach storage/CDN.
        if (options.PresignedRedirect)
        {
            var presigned = await storage.GetPresignedUrlAsync(
                row.StorageKey, TimeSpan.FromSeconds(options.S3.PresignTtlSeconds), ct);
            if (presigned is not null) return Redirect(presigned);   // 302 (S3/MinIO)
        }

        var contentType = ServableContentType(row.ContentType);
        var stream = await storage.OpenReadAsync(row.StorageKey, ct);
        return File(stream, contentType, fileDownloadName: row.FileName);
    }

    // A stored type is served as its bare media type (parameters dropped, so no non-ASCII or control
    // character reaches a header); a value that is not a media type is served as an opaque download.
    private static string ServableContentType(string stored) =>
        DeclaredContentType.TryNormalize(stored, out var bare) ? bare : "application/octet-stream";

    // Outcome of the gated transform: either a response to return as is, or the transformed image.
    private readonly record struct GatedTransform(IActionResult? Response, ImageTransformResult? Transformed);

    // Holds one transform slot while the source is read and transformed; the slot is released when
    // this method returns, before the caller writes the cache.
    private async Task<GatedTransform> TransformUnderGateAsync(
        Struo.Infrastructure.Files.File row, string key, ImageTransformRequest req,
        FileStorageOptions.ImageTransformOptions imageTransform, CancellationToken ct)
    {
        // The gate is taken before the source is read so waiting requests hold no source bytes.
        var anonymous = User.Identity?.IsAuthenticated != true;
        using var lease = await images.Gate.TryEnterAsync(anonymous, ct);
        if (lease is null)
        {
            Response.Headers.RetryAfter = Math.Max(1, imageTransform.QueueTimeoutSeconds)
                .ToString(CultureInfo.InvariantCulture);
            return new(ApiResults.Fail(StatusCodes.Status503ServiceUnavailable, ErrorCodes.ImageTransformBusy,
                "Image transforms are busy; retry shortly."), null);
        }

        // A request that waited here may find the variant stored by the one it queued behind.
        var cached = await images.Cache.TryGetAsync(key, ct);
        if (cached is not null)
            return new(File(cached, ImageContentTypes.ContentTypeFor(req.Format)), null);

        byte[] sourceBytes;
        await using (var src = await storage.OpenReadAsync(row.StorageKey, ct))
        using (var ms = new MemoryStream())
        {
            await src.CopyToAsync(ms, ct);
            sourceBytes = ms.ToArray();
        }

        // Header-only probe: a source with unreadable or oversized dimensions is served as is
        // instead of being decoded.
        using (var probe = new MemoryStream(sourceBytes, writable: false))
        {
            var dims = images.Dimensions.TryRead(probe, row.ContentType);
            if (dims is not { Width: > 0, Height: > 0 }
                || (long)dims.Value.Width * dims.Value.Height > imageTransform.MaxSourcePixels)
                return new(File(sourceBytes, ServableContentType(row.ContentType), fileDownloadName: row.FileName), null);
        }

        ImageTransformResult? result;
        try
        {
            result = images.Transformer.Transform(sourceBytes, req, imageTransform.MaxSourcePixels);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never silently swallow: log with enough context to investigate (corrupt upload,
            // unsupported source encoding, libvips failure, ...), then fall back to serving the
            // original bytes so the request still succeeds for the caller.
            logger.LogWarning(ex,
                "Image transform failed for file {FileId}; falling back to original bytes.", row.Id);
            return new(File(sourceBytes, ServableContentType(row.ContentType), fileDownloadName: row.FileName), null);
        }

        // The decoder's own header size is over the limit (e.g. a derived AVIF the probe misjudged).
        return result is null
            ? new(File(sourceBytes, ServableContentType(row.ContentType), fileDownloadName: row.FileName), null)
            : new(null, result);
    }

    // Default DELETE is trash (recoverable); ?purge=true is the permanent hard delete
    // (FileService.DeleteAsync — row + sidecar translations + blob + any `SiteSettings.LogoFileId`
    // reference + the relation rules: Restrict guard, SetNull of referencing keys, junction rows). Trash
    // applies the Restrict guard and clears the logo reference.
    [HttpDelete("{id:guid}")]
    [Authorize(AuthenticationSchemes = AuthSchemes.CookieOrBearer)]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] bool purge = false, CancellationToken ct = default)
    {
        if (!access.CanDelete())
            throw new PermissionDeniedException("Delete not permitted.");
        var ok = purge ? await files.DeleteAsync(id, ct) : await files.TrashAsync(id, ct);
        return ok ? NoContent() : NotFound();
    }

    [HttpPost("{id:guid}/restore")]
    [Authorize(AuthenticationSchemes = AuthSchemes.CookieOrBearer)]
    public async Task<IActionResult> Restore(Guid id, CancellationToken ct)
    {
        if (!access.CanDelete())
            throw new PermissionDeniedException("Delete not permitted.");
        return await files.RestoreAsync(id, ct) ? NoContent() : NotFound();
    }

    // A purge deletes the file row (the commit) and only then removes the file's variants; a write lands
    // its variant and only then checks the row. If the check runs before the commit, the purge's removal
    // runs after the variant landed and takes it; if it runs after, the row is gone and this removes the
    // variant. Neither order leaves one behind on this instance. A trashed row still exists, so trash
    // keeps its variants. Other instances clear their own local caches only. A failure here costs only
    // disk, so it never fails the response.
    private async Task RemoveVariantsOfPurgedFileAsync(Guid id)
    {
        try
        {
            if (!await files.ExistsAsync(id, CancellationToken.None))
                await images.Cache.RemoveAllForFileAsync(id, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not confirm or clean up the cached variants of file {FileId} after caching one.", id);
        }
    }
}
