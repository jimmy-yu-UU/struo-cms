# 15. Files, Media, and Image Transforms

This chapter explains how files are uploaded, stored, and delivered, and how images are transformed and cached on the fly at download time.

## The `file` collection and its translations

`File` and `MediaFolder` are built-in framework collections included in every StruoCMS installation, so the media library works out of the box with no extra configuration or code.

Writes to `File` run through a dedicated pipeline — `FilesController` (`api/files`), `FileService`, and `IFileStorage` — rather than the generic item endpoints used by other collections. Uploading involves byte storage, content-type verification, image-dimension detection, and live transforms, none of which belong in the generic CRUD path.

Reading, updating, and deleting `file` metadata still use the standard `api/items/file` and `api/items/mediaFolder` routes, so browsing, filtering, and sorting the media library are ordinary queries. See [Chapter 13: REST API Endpoint Reference](13-rest-endpoints.md) for grants and status codes on every endpoint.

::: info Info
Creating a `file` through the generic items API is always rejected because `File` declares `Creatable = false`. Because the check runs in the item use cases shared by REST and GraphQL, GraphQL's `createFile` mutation is rejected with the same error even when the input passes schema validation (REST returns `400`, GraphQL returns `200`, both with code `BAD_USER_INPUT`):

`Items cannot be created in collection 'file' through the generic items API.`

Upload files via `POST /api/files` instead.
:::

### Built-in fields and relations

`File`'s collection name is `file`, grouped under `System`, with collection-level `Hidden = true` (which controls visibility in the admin UI, separate from field-level `Hidden` in [Chapter 6: Field Types and Editors](06-field-types.md)).

| Field | Interface | Writable |
|---|---|---|
| `fileName` | Text | No |
| `contentType` | Text | No |
| `size` | Number | No |
| `width` | Number (nullable) | No |
| `height` | Number (nullable) | No |
| `status` | Select `draft`/`published` | Yes |

- **`fileName`**: The original filename recorded at upload time and the only own field declared `Searchable`. Filenames longer than 255 UTF-16 code units are truncated to fit the column while preserving the extension and never splitting a surrogate pair.
- **`contentType` and `size`**: The validated MIME type and the exact number of bytes stored.
- **`width` and `height`**: Populated only when raster dimensions can be read from the file header; all other uploads leave them `null`. JPEG dimensions follow Exif orientation (photos rotated 90° store swapped width and height to match display orientation); WebP and AVIF keep their coded dimensions.
- **`status`**: The only writable own field. It determines who can read the row and its bytes (see "Serving files and access control").
- **`folderId`**: A many-to-one `[CmsRelation]` (not a `[CmsField]`) targeting `mediaFolder`, rendered with `TreeSelect` and enforced with `OnDelete.Restrict` so non-empty folders cannot be deleted. It is intentionally writable: moving a file between folders is a standard item update.
- **`storageKey`**: Carries no `[CmsField]`, is never projected in responses, and cannot be modified through any write path.

### Translations and default status

Translatable `title` and `alt` fields live in the `FileTranslation` sidecar entity (table `struo_file_translations`, unique on `(fileid, locale)`), using the same `[CmsTranslations]` mechanism covered in [Chapter 7: Multilingual Content](07-i18n.md):

- On upload, the default locale's `title` is auto-populated from the filename without its extension. If stripping the extension yields an empty string (a filename consisting solely of an extension), the full filename is used instead. The result is truncated to 255 UTF-16 code units without splitting surrogate pairs.
- `alt` is never auto-filled, and no translation rows are auto-created for other locales.
- `FileTranslation.Title` is also `Searchable`, so `search=` on `file` matches both filenames and titles across all locales.

Newly uploaded files inherit `Struo:Files:DefaultStatus` (see [Chapter 4: Configuration Reference](04-configuration.md)), which defaults to `published` and can be set to `draft`. The field's own declared default (`"draft"`) is not used on upload. With the default `published`, a newly uploaded file is immediately readable by anyone who has its id, without a separate publish step.

::: tip Tip: Storing sensitive files
Although file ids are random GUIDs, sharing a link or writing a URL to logs exposes the id outside your deployment. If your deployment stores sensitive files, set `Struo:Files:DefaultStatus` to `draft`. The trade-off is that public files must be published individually.
:::

## Uploading files

Upload files via `POST /api/files` with `Content-Type: multipart/form-data`, providing a required `file` part and an optional `folderId` GUID part.

- **Permissions**: Requires a write grant on `file` (otherwise `Write not permitted.`). Including `folderId` also requires a read grant on `mediaFolder` (otherwise `Read not permitted on 'mediaFolder'.`).
- **Root folder**: Passing the all-zero GUID targets no folder; with the `mediaFolder` read grant, the file lands in the root.

A successful upload returns `201 Created`, a `Location` header pointing to the new file, and the projected file row in the response body:

<!-- capture: ch15-upload-swatch-201 -->
```text
$ POST /api/files (multipart: file=@swatch.png; type=image/png)
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Location: /api/files/760cd82c-5181-4a01-87f0-13a6756e19fc
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

{"success":true,"data":{"id":"760cd82c-5181-4a01-87f0-13a6756e19fc","fileName":"swatch.png","contentType":"image/png","size":6325,"width":64,"height":48,"status":"published","folderId":null}}
HTTP_STATUS:201
```

Even though the caller did not supply `width` or `height`, the server detects them from the image header during upload.

### Validation and storage rules

**1. Request shape validation (all return `400`/`BAD_USER_INPUT`)**

- Not multipart: `Expected multipart/form-data.`
- Missing `file` part: `Missing 'file' part.`
- Invalid `folderId` GUID: `Invalid 'folderId'.`
- Nonexistent folder: `Folder '{id}' does not exist.` (application-layer lookup, not a database foreign-key error)
- Empty file: `Empty file.`

**2. Size limits and buffering**

- **Two independent checks**: Uploads are capped by `Struo:Files:MaxUploadBytes` (see [Chapter 4: Configuration Reference](04-configuration.md))—first against the caller's declared `Content-Length`, and then by the buffering stream itself so an under-reported upload is never silently truncated.
- **Oversized response**: Exceeding either limit returns `413`/`PAYLOAD_TOO_LARGE` with `File exceeds the maximum size of {n} bytes.` and `error.details` containing `{"field":"file","message":"…","maxBytes":n}`.
- **Spill-to-disk buffering**: The buffering stream uses a 64 KB in-memory threshold before spilling to a temp file, preventing concurrent large uploads from exhausting RAM.

::: details Advanced details: Whole-request body cap and form-read failures
- On this endpoint only, the overall request body is capped at `Struo:Files:MaxUploadBytes` plus 64 KiB for multipart framing. Requests declaring a length over the cap are rejected before any bytes are read; chunked bodies without a declared length are read up to the cap before rejection. Both return the same `413`/`PAYLOAD_TOO_LARGE`, message, and `details`.
- An unreadable form (missing boundary, truncated body, or exceeding the form value count limit) returns `400`/`BAD_USER_INPUT` with `The request form could not be read.`.
- A body timeout while reading the form returns `408`/`BAD_USER_INPUT` with `The request body could not be read.`. Other server-side rejections during form read return `BAD_USER_INPUT` with the rejection's HTTP status (such as `400`).
- Unauthenticated callers (`401`) and callers lacking the `file` write grant (`403`) are rejected before the form is read.
- The admin image's nginx enforces its own size limit and responds first with an HTML error page; see [Chapter 20: Deployment](20-deployment.md).
:::

**3. Content type and header signature checks**

- **Format and normalization**: If the declared content type is missing, unparseable, a media range (such as `image/*`), or longer than 255 characters, upload fails with `400` (`The content type is missing or malformed.`). Valid types are stripped of parameters and lowercased to a bare media type (such as `image/png`) before allowlist checking, persistence, and response serialization.
- **Allowlist**: Checked against `Struo:Files:AllowedContentTypes` using the normalized bare media type. The compiled-in default is empty (unrestricted), while the shipped `appsettings.json` defines an allowlist (see [Chapter 4](04-configuration.md)). Deleting this key in a fork reverts to unrestricted. Disallowed types return `400` with `Content type '{x}' is not allowed.`.
- **Magic-byte verification**: Uploads declared as PNG, JPEG (including `image/jpg`), GIF, WebP, AVIF, or PDF have their leading header bytes verified against the declared type; mismatches return `400` with `File contents do not match the declared content type '{x}'.`. Types without a known signature (such as `text/plain`) pass through.
  - For AVIF, the `ftyp` box must carry major brand `avif` or `avis`, or major brand `mif1`/`msf1` with a compatible brand of `avif` or `avis`.
- **Raster dimension detection**: Reads container header bytes without decoding pixels. PNG, GIF, WebP, and JPEG are identified by header bytes regardless of declared MIME type; all other types (including `image/svg+xml`) leave dimensions `null`.

**4. Storage key and transaction atomicity**

- Storage keys are always generated server-side as `{yyyy}/{MM}/{guid:N}{extension}` (using UTC year/month and a new GUID). The original filename never appears in storage paths, and callers cannot supply a key. The extension is kept only when it matches `.` followed by 1–16 ASCII alphanumeric characters; otherwise the storage key has no extension.
- The stored `size` is the actual byte count read by the buffering stream — never the caller's declared `Content-Length`. The stream is buffered to completion before being handed to storage so misreported sizes cannot corrupt metadata or persist truncated objects.
- The file row and its auto-filled default translation row are committed in a single transaction, ensuring a file never exists without its title.

## Storage backends: `local`, `s3`, and `custom`

`Struo:Files:Backend` selects one registered `IFileStorage` implementation: `"local"` (default), `"s3"`, or `"custom"`. Any other value fails startup immediately. Configuration keys and validation rules are documented in [Chapter 4: Configuration Reference](04-configuration.md); this section highlights behavioral differences.

| Behavior | `local` | `s3` |
|---|---|---|
| Persistence | Plain files under `Local:RootPath` | Objects in an S3 bucket |
| Stores `Content-Type` metadata | No (API serves DB `contentType`) | Yes (object metadata) |
| Presigned URL support | No | Yes |
| Missing blob handling | Missing file/dir → `404` | `NoSuchKey` → `404`; missing bucket → `500` |

- **`local` path safety**: Every path resolution verifies that the target stays inside `Struo:Files:Local:RootPath`. Any key attempting path traversal throws an exception before any I/O occurs.
- **`s3` presigned behavior**: Presigned `GET` URLs override response headers to force `Content-Disposition: attachment`, ensuring browsers download rather than inline-render types like SVG after following the redirect. The presigned URL scheme follows the configured endpoint: `http://` if the endpoint starts with `http://`, otherwise `https://`.
- **Missing blobs**: When a database row exists but its stored bytes are missing, both backends throw the same framework exception so callers receive a clean `404` instead of `500`. On `s3` this applies only to `NoSuchKey`; a missing bucket is a configuration error and still returns `500`.

::: info Info: Relative paths resolve against the content root
Both `Struo:Files:Local:RootPath` and the image-variant `Struo:Files:ImageTransform:CachePath` resolve relative paths against the **application content root**, independent of the process working directory. On Windows, drive-relative paths (such as `C:uploads`) are rejected at startup.
:::

### Custom storage backend: `custom`

Setting `Struo:Files:Backend` to `custom` prevents the core from creating any built-in storage backend and skips validation of Local and S3 connection keys (only the shared `PresignTtlSeconds` key is still checked). Your fork implements `IFileStorage` and registers it in `Program.cs` after `AddStruoCms()`; starting with `custom` and no registered `IFileStorage` fails startup with an error naming the key.

Even when keeping `local` or `s3`, a fork can still override `IFileStorage`: the core registers its default with `TryAdd`, so your registration takes precedence whether added before or after `AddStruoCms()`.

- **`IFileStorage.Describe()`**: Returns the line printed after `storage:` by `files:sweep` (defaults to the type name). Override it to report your container or root path, and **never include credentials or connection strings**. See [Chapter 18: Extension Points](18-extension-points.md) for a minimal Azure Blob example.
- **Presigned URL lifetime**: Custom backends returning presigned URLs read their TTL from `Struo:Files:S3:PresignTtlSeconds`, which is validated at startup against the `1`–`604800` second range for `custom` backends too.

### S3-compatible services: checksums and chunked uploads

Two configuration keys tune compatibility with third-party S3-compatible providers (see [Chapter 4](04-configuration.md)):

- **`Struo:Files:S3:ChecksumMode`**: Controls request/response checksums. The default `WhenRequired` attaches checksums only when required by the operation; set `WhenSupported` if your provider expects checksums on every operation.
- **`Struo:Files:S3:UseChunkEncoding`**: Controls streaming signatures. The default `true` signs uploads as `aws-chunked` streams; if an S3-compatible service rejects chunked uploads, set `false` to sign using the full payload's SHA-256 hash instead.

## Serving files and access control

`GET /api/files/{id}` and `GET /api/files/{id}/content` carry no `[Authorize]` attribute, allowing anonymous requests so published file metadata and bytes can be embedded directly in public pages without a session.

### Visibility model

File delivery uses an unlisted-link model:

- **`status == published`**: Readable by anyone who knows the id; the id itself is the only secret.
- **`status != published`**: Requires both an authenticated caller **and** a write grant on `file`. There is no separate "read unpublished" flag — the rule derives from the standard three collection grants.
- **Listing the library (`GET /api/items/file`)**: Uses the standard `file` read grant. When a read-only role or `public` is granted read access on `file`, `/api/items/file` and GraphQL expose draft file metadata (filename, title, UUID, and so on), while file bytes and `/api/files/{id}` still return `404` for drafts.

Compare an anonymous request versus an authenticated admin request for the same draft file:

<!-- capture: ch15-get-draft-anon-404 -->
```text
$ GET /api/files/6ee78e4c-c929-495a-976c-2e2738cf54a5
{"success":false,"error":{"code":"NOT_FOUND","message":"Resource not found."}}
HTTP_STATUS:404
```

The error examples in this manual omit `traceId`, which every error response includes; see [Chapter 12](12-rest-conventions.md#the-response-envelope).

<!-- capture: ch15-get-draft-admin -->
```text
$ GET /api/files/6ee78e4c-c929-495a-976c-2e2738cf54a5
{"success":true,"data":{"id":"6ee78e4c-c929-495a-976c-2e2738cf54a5","fileName":"note.txt","contentType":"text/plain","size":19,"width":null,"height":null,"status":"draft","folderId":null}}
HTTP_STATUS:200
```

When access is denied, the response is always `404` (never `403`) so draft existence is never leaked. Trashed files also return `404` on both endpoints via the standard soft-delete query filter.

::: warning Caution: Why drafts require the write grant
Because `public` forms every caller's grant floor, granting public read on `file` makes `CanRead("file")` true for both anonymous and signed-in callers, rendering it ineffective as a gate. Drafts represent an editing state, so access is tied to the write grant. If a super-admin grants `public` write access on `file`, all signed-in callers can view drafts (anonymous requests still receive `404`).
:::

### Download headers and `PresignedRedirect`

- **Untransformed downloads**: Served as attachments with `Content-Disposition` carrying the original filename. If an existing row holds a stored `contentType` that cannot be normalized to a valid media type, downloads serve it as `application/octet-stream`. Successfully transformed images omit `Content-Disposition` and carry the transformed `Content-Type` (failed-transform fallback is covered below).
- **`Struo:Files:PresignedRedirect`**: Disabled by default so admin thumbnails render with no extra setup and the storage endpoint can remain private. When enabled and no transform is requested, downloads return a `302` redirect to a presigned URL. On the `local` backend this setting is a no-op and downloads stream as usual.
- **Security headers**: Every API response includes `X-Content-Type-Options: nosniff`, adding a layer of defense alongside attachment disposition. With `PresignedRedirect` enabled, the browser follows the `302` directly to the storage service, which controls response headers; the presigned URL sets `Content-Disposition: attachment` only and cannot add `nosniff`.

### Making a file private

Switch a file's `status` to `draft` in the admin media library (toggle off **Published** and save), or update it via the generic items API:

```text
PUT /api/items/file/{id}
{"status":"draft","version":3}
```

This requires the `file` write grant and the current optimistic-concurrency `version`. Any value other than `published` or `draft` returns `400`. Setting `status` back to `published` makes the file publicly readable by id again. To make all new uploads private by default, set `Struo:Files:DefaultStatus` to `draft`.

::: warning Caution: Brand logos must be published
Site Settings rejects saving a non-`published` logo (`400`), and if a saved logo is later changed to `draft`, the public config endpoint stops resolving it and falls back to the default logo. Because draft files return `404` to both anonymous pages and read-only media-library users, publish any logo uploaded from Settings in the media library before saving when `DefaultStatus` is `draft`.
:::

## Media folders

`MediaFolder` is the second built-in collection: a self-referencing categorization tree completely decoupled from storage keys, with collection-level `Hidden = true` for the same reason as `File`. Folder CRUD runs through `api/items/mediaFolder`, never `FilesController`.

- **Delete protection**: Deleting a folder that still contains active files or child folders is blocked by standard `OnDelete.Restrict`, returning `409`/`CONFLICT` with `Cannot delete 'mediaFolder/{id}': referenced by 'file'.`.
- **Trashed files**: Files sitting in the trash do not block folder deletion. Purging the folder clears their `folderId` to `null`, so restoring them later places them in the library root.
- **Cycle guard**: Moving a folder under one of its own descendants is rejected (`400`); see [Chapter 8: Relations](08-relations.md).
- **Admin media library permissions**: Users without a read grant on `mediaFolder` see a flat list of files in the admin media library, with folder controls and **Move to…** hidden. Non-super-admins holding `mediaFolder` grants can view and manage folders according to their read, write, and delete grants.

## Live image transforms

Image transforms run on the download endpoint via query parameters: `GET /api/files/{id}/content?width=&height=&format=&fit=&quality=`.

A request transforms **only** when all three conditions hold; otherwise it falls straight back to the original stream or redirect (for example, `?width=50` on an SVG returns the SVG untouched):

1. Transforms are enabled (`Struo:Files:ImageTransform:Enabled`, default `true`).
2. At least one of `width`, `height`, or `format` is supplied.
3. The row's `contentType` is in `TransformableContentTypes` (JPEG, PNG, WebP, AVIF, and GIF by default).

### Parameters

| Parameter | Value | Out of range or omitted |
|---|---|---|
| `width` | Integer | Clamped 1–`MaxWidth`, snapped to a size step |
| `height` | Integer | Clamped 1–`MaxHeight`, snapped to a size step |
| `format` | One of `AllowedFormats` | Other values `400`; omitted outputs WebP |
| `fit` | `inside` or `cover` | Other values `400`; omitted defaults to `inside` |
| `quality` | Integer | Rounded to a multiple of 10 (10–100) |

All limit keys (`MaxWidth`, `MaxHeight`, `AllowedFormats`, `DefaultQuality`, `SizeSteps`) are documented in [Chapter 4: Configuration Reference](04-configuration.md).

Here is an example requesting a width above `MaxWidth`:

<!-- capture: ch15-content-width5000-png -->
```text
$ GET /api/files/760cd82c-5181-4a01-87f0-13a6756e19fc/content?width=5000&format=png
HTTP/1.1 200 OK
Content-Length: 6538
Content-Type: image/png

# decoded PNG IHDR: width=64, height=48
# body: 6538 bytes (binary, not shown)
HTTP_STATUS:200
```

`width=5000` is clamped to `MaxWidth` rather than rejected. Because the clamped value still exceeds the 64×48 source and resizing never upscales, the output keeps the original dimensions.

### Snapping, formats, and fallback behavior

- **Format matching**: Checked case-insensitively against `AllowedFormats` only when explicitly specified (`?format=WEBP` is valid; unlisted values return `400` `Unsupported format '{x}'.`). Omitting `format` always outputs WebP (`Content-Type: image/webp`) and never preserves the source encoding.
- **Quality**: Caller-supplied `quality` is rounded to the nearest multiple of 10 (10–100); omitting it uses the configured `DefaultQuality` verbatim.
- **Size snapping (`SizeSteps`)**: Bounds the number of distinct cached variants. With default steps, `width=100` snaps to 128, so `width=65` and `width=128` share one variant; values above the highest step snap to that step.
- **`fit=cover` vs. `fit=inside`**:
  - `fit=cover` crops only when both dimensions are provided: width snaps to a step, and height is derived from the requested aspect ratio rounded to a multiple of 8 pixels (`width=300&height=200&fit=cover` produces 320×216). With a single dimension, `cover` scales proportionally inside the frame without enlarging.
  - `fit=inside` snaps each provided side independently.
  - Providing only `height` reads the source width from the header (without decoding pixels) so the unconstrained side scales accurately.
  - Providing neither dimension (adjusting only `format` or `quality`) skips resizing and re-encodes at the original resolution.
- **Decoding efficiency**: Resizing runs on libvips. Encodings supporting shrink-on-load (JPEG, WebP) scale memory roughly with output size; PNG has no shrink-on-load path and decodes in full.
- **Error fallback**: If a transform throws (corrupt source, unsupported encoding, or libvips failure), the exception is logged at Warning level with the file id and the original bytes are served with the original content type and attachment `Content-Disposition`. The request still succeeds, and the headers distinguish fallback responses from transformed ones.

::: warning Caution: Source pixel limits and concurrency caps
- **Source pixel cap (`MaxSourcePixels`)**: Source dimensions are read from the header before decoding (GIF uses its frame canvas; AVIF uses its largest declared image). Sources exceeding `MaxSourcePixels`, unreadable headers, and derived AVIF images (grids or overlays) are served verbatim without transforming, preventing decompression bombs. libvips checks dimensions against `MaxSourcePixels` a second time before decoding any pixels.
- **Concurrency and queue limits**: At most `MaxConcurrentTransforms` run concurrently. Anonymous requests may hold at most `MaxConcurrentTransforms - 1` slots so authenticated requests (session cookie or bearer token) always have at least one slot available. Waiting beyond `QueueTimeoutSeconds` returns `503` (`IMAGE_TRANSFORM_BUSY`) with a `Retry-After` header.
:::

### Variant caching

Transformed variants are cached on disk under `Struo:Files:ImageTransform:CachePath` (see [Chapter 4](04-configuration.md); relative paths follow the content-root rule above).

- **Cache layout and key**: Variants live under `<file id>/<version hash>/<sha256>`. The key combines the file id, a hash of the row's optimistic-concurrency `version` counter (not `UpdatedAt`, so any row update advances it), and a lowercase-hex SHA-256 of labeled lines containing file id, `version`, and the snapped/rounded `width`, `height`, `format`, `fit`, and `quality`.
- **Cross-version cleanup**: Writing a variant for a `version` deletes that file's variants for other versions.
- **Atomic writes and stale temp files**: Writers stream to a temp file in the same directory (prefixed with `.`, ending in `.tmp`) before moving it into place, preventing concurrent readers from seeing partial files (a read losing a race against a concurrent write is treated as a cache miss, not an error). Temp files do not count toward the size cap; any temp file older than one hour (e.g., after a process crash) is considered stale.
- **Purge cleanup**:
  - Permanently deleting a file (`?purge=true`, via media library or items API) deletes all its variants after row removal (failures log one warning without failing the delete); trash and restore leave variants untouched.
  - If a file is purged while a transform is in flight, the transform checks row existence after writing and removes the file's variants if the row is gone (trashed rows still exist, so trashing does not remove variants).
- **Size cap and eviction**: Capped by `CacheMaxBytes` (default 2 GB; `<= 0` disables the cap and eviction sweeps). Every hit marks the variant as recently used; exceeding the cap evicts least-recently-read variants down to 90% of the cap. A variant evicted while another request reads it triggers a cache miss and re-transform.

Cleanup timing depends on whether a size cap is active:

| Item | With a cap | With no cap |
|---|---|---|
| Stale temp files of any file | At start, every sweep | At start only |
| Stale temp files of file written | Every write | Every write |
| Empty file/version dirs > 1h old | At start, every sweep | At start only |
| Leftover variants after purge | Evicted by LRU over cap | Kept until manual cleanup |

::: details Advanced details: Directory pruning, write retries, and startup tidying
- **Empty directory pruning**: Only `<file id>` and `<file id>/<version hash>` directories that are empty and unchanged for over an hour are pruned; `CachePath` itself is never removed, and newly created directories being written to are untouched. Older-version variants that fail to delete during a write are left for subsequent writes, permanent deletes, or LRU eviction.
- **Write retries**: The first attempt creates missing directories. If a directory disappears mid-write, the writer retries up to five times total:
  - Only `<version hash>` is missing (e.g., removed by another version's write): recreates it and retries. After five failures, logs one warning, treats it as a cache miss, and still returns the transformed image.
  - `<file id>` is also missing (file purged or empty directory pruned): does not recreate, logs no warning, treats it as a cache miss, and still returns the transformed image.
- **Startup background tidying**: On startup, the API tidies `CachePath` once in the background: it removes files in the two-hex sharded layout (`<2 hex>/<64 hex>`, where the directory equals the filename's first two characters) and matching `.<64 hex>.<32 hex>.tmp` files along with their emptied directories, then processes stale temp files and empty directories per the table above. All other files/directories are untouched, and symbolic links or junctions are neither followed nor removed.
- **Reserved directory names**: Canonical lowercase-GUID directories belong exclusively to the cache and are deleted in full when the matching file is purged; store nothing else inside them.
:::

::: info Info: Per-replica local cache
The variant cache always resides on each API replica's local disk (even with `Backend = s3`) and is not shared across replicas. Purges and new-version writes clear only the cache of the replica that handled the request; other replicas retain their copies until LRU eviction (or indefinitely when uncapped). Total disk usage scales as `CacheMaxBytes × replicas`. Because cached variants can always be rebuilt, ephemeral local storage is suitable.
:::

## NetVips and LGPL

The image transform pipeline builds on NetVips, an MIT-licensed managed wrapper. StruoCMS loads native libvips dynamically at runtime through NetVips — never statically or directly linked.

Native libvips binaries ship via the `NetVips.Native` package family under LGPL-3.0-or-later. In the API image, this binary sits as a standalone file at `/app/libvips.so.42` for the image's platform, and StruoCMS embeds none of libvips's source code. Optional dependencies bundled by the package family carry their own licenses, detailed in `THIRD-PARTY-NOTICES.md`.

`THIRD-PARTY-NOTICES.md` lists third-party components in the images whose declared license is not MIT, ISC, BSD, or 0BSD, along with their license terms (it is neither a complete inventory of image contents nor everything a distributor may require). The API image places it at `/app/THIRD-PARTY-NOTICES.md`, while the admin image carries its own notice file for the frontend bundle (see [Chapter 20: Deployment](20-deployment.md)). Pinned package versions live in `Directory.Packages.props`.

::: warning Caution: Native libvips is loaded at startup
The host sets `NetVips.BlockUntrusted` while registering file services, which loads native libvips at startup **even when image transforms are disabled**. A host without a usable libvips fails at startup rather than on the first transform request.
:::

## Trash and permanent deletion for files

General soft-delete mechanics (query filters, `deleted=` modes, and revision interaction) are covered in [Chapter 9: Revisions and Soft Delete](09-revisions-and-trash.md). This section covers file-specific behavior.

### Trashing and restoring

- **`DELETE /api/files/{id}`**: Soft-deletes the file using the standard atomic repository operation, keeping both the stored blob and translation rows intact for later restoration. If the file is the current brand logo, the same transaction clears that reference so public settings never serve a dead URL.
- **`POST /api/files/{id}/restore`**: Clears the deletion timestamp to restore the file.
- **Permissions and status codes**: Both endpoints require the `file` **delete grant** (not write; missing grant returns `Delete not permitted.`), returning `204` on success and `404` if not found. Only `DELETE` (trash and purge) checks `OnDelete.Restrict` references and returns `409` `CONFLICT`; `restore` does not check references.

### Permanent deletion (`?purge=true`)

`DELETE /api/files/{id}?purge=true` permanently deletes the file row, translation rows, cached image variants (see "Variant caching" above), and stored blob:

- **Relation rules**: Identical to other collections — `Restrict` references block the purge, `OnDelete.SetNull` references are nulled, and many-to-many junction rows targeting the file are removed. Brand-logo references are cleared inside the transaction.
- **Trash-then-purge flow**: Purge re-queries the row with the soft-delete filter disabled, supporting the standard flow of trashing first and purging later.
- **Blob removal**: Runs best-effort outside the database transaction. If storage deletion fails, the database row is already gone and any orphaned bytes can be cleaned up with [`files:sweep`](20-deployment.md#removing-orphaned-blobs).

Because `purge` binds as a boolean, only `true` (case-insensitive) triggers permanent deletion; values like `?purge=1` fail model binding:

<!-- capture: ch15-delete-purge-1-400 -->
```text
$ DELETE /api/files/6ee78e4c-c929-495a-976c-2e2738cf54a5?purge=1
{"success":false,"error":{"code":"VALIDATION","message":"One or more validation errors occurred.","details":[{"field":"purge","message":"The value '1' is not valid."}]}}
HTTP_STATUS:400
```

### Change notifications and generic path parity

- Upload, trash, restore, and purge are handled directly by `FileService` and emit their own change notifications (see [Chapter 18: Extension Points](18-extension-points.md)). A purge emits one batch: `Purged` for the file, plus `Updated` for every live item whose reference was nulled and every parent that lost a junction row. Clearing the brand-logo reference is not reported as a separate site-settings change.
- Deleting a file via the generic items API (`DELETE /api/items/file/{id}`) or GraphQL delegates to the exact same file lifecycle, preserving identical behavior including `409` checks.

## What's next

With files and media covered, proceed to [Chapter 16: Authentication and SSO](16-authentication.md) to learn how credentials, sessions, bearer tokens, and external identity providers work.
