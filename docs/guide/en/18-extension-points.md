# 18. Extension Points

StruoCMS exposes clean backend seams for search providers, post-write notifications, item business rules, custom deletion flows, file storage, domain errors, and GraphQL schema extensions — letting a fork plug in its own behavior without modifying core code.

For `search=` syntax and the built-in `LIKE` scan, see [Chapter 10: Querying: Filters, Sorting and Pagination](10-query-basics.md). For revision history and soft-delete semantics, see [Chapter 9: Revisions and Soft Delete](09-revisions-and-trash.md).

## Where extension interfaces sit in the architecture

The seams covered in this chapter belong to the replaceable layer outlined in "What can be swapped, what can't" in [Chapter 2: Architecture](02-architecture.md). Out of the box, the core registers only a `NullSearchProvider` (which never handles searches) and an `ItemChangeNotifier` with no listeners. To take over any seam, implement the interface and register it in DI (or configure the builder callback) without editing core code.

| Extension point | Purpose | Registration |
|---|---|---|
| `ISearchProvider` | Handle `search=` queries | Single override (`TryAdd`) |
| `IItemChangeListener` | Post-write downstream notifications | Additive (multiple) |
| `IItemWriteInterceptor` | Business rules on generic writes | Additive (multiple) |
| `ICollectionDeleteHandler` | Replace a collection's delete flow | First match wins |
| `IFileStorage` | Custom file byte storage backend | Single override (`TryAdd`; required for `custom`) |
| `IXmlEncryptor` | Custom DataProtection key encryption | `KeyManagementOptions` |
| `StruoDomainException` | Custom 4xx domain errors | Subclass and throw |
| `ConfigureGraphQl` | Extend GraphQL queries and mutations | `AddStruoCms` callback |

## Where your registrations go

Your fork owns `Program.cs`. The core wires itself up in two calls: `builder.AddStruoCms()` registers core services, and `app.UseStruoCmsAsync()` builds the request pipeline and runs startup checks. Register your custom services between them, right after `AddStruoCms()`.

Below is an excerpt of the shipped `src/Struo.Api/Program.cs` (the full file also configures the bootstrap logger and startup error handling):

```csharp
var cli = MigrationCli.Parse(args);
var builder = WebApplication.CreateBuilder(cli.HostArgs);

builder.AddStruoCms();
builder.Services.AddScoped<ISearchProvider, MySearchProvider>();
builder.Services.AddScoped<IItemChangeListener, MyIndexer>();

var app = builder.Build();
if (await app.TryRunStruoCommandAsync(cli)) return;
await app.UseStruoCmsAsync();
await app.RunAsync();
```

::: warning Caution: Configuration order and replacement contracts
- **Add configuration sources before `AddStruoCms()`**: `AddStruoCms()` immediately reads configuration to scan `Struo:ContentAssemblies`. Add external providers (such as Azure Key Vault) to `builder.Configuration` before calling it.
- **Overriding core defaults**: Any registration made after `AddStruoCms()` overrides the core default. In addition, the core uses `TryAdd` for `ISearchProvider`, `IItemChangeNotifier`, `IHtmlSanitizer`, `IPasswordHasher`, `IFileAccessPolicy`, and `IFileStorage`, so registrations placed before `AddStruoCms()` are preserved too.
- **Security contracts for replaced built-ins**:
  - `IPasswordHasher`: Must verify existing stored Argon2id hashes using constant-time comparison.
  - `IHtmlSanitizer`: The sole server-side defense against XSS in rich-text fields.
  - `IFileAccessPolicy`: Enforces access control on file downloads.
:::

## Search provider: `ISearchProvider`

`ISearchProvider` lets a fork connect Meilisearch, Elasticsearch, PostgreSQL full-text search, or any other engine to answer `search=` queries. Your provider returns candidate item ids; the core remains agnostic to the underlying index.

### Minimal implementation and registration

This example delegates `article` searches to a fork-owned client `IMyIndex` and lets all other collections fall back to the built-in `LIKE` scan:

```csharp
using Struo.Application.Search;

public sealed class MySearchProvider(IMyIndex index) : ISearchProvider
{
    public async Task<SearchOutcome> SearchAsync(SearchRequest request, CancellationToken ct = default)
    {
        if (request.Collection != "article") return SearchOutcome.NotHandled;

        IReadOnlyList<string> ids = await index.LookupAsync(request.Term, request.Locale, ct);
        return SearchOutcome.Candidates(ids);   // an empty list is still a handled, zero-hit search
    }
}
```

Register it in `Program.cs` after `AddStruoCms()`:

```csharp
builder.Services.AddScoped<ISearchProvider, MySearchProvider>();
```

### Contract and query composition

`ISearchProvider` defines a single method: `Task<SearchOutcome> SearchAsync(SearchRequest request, CancellationToken ct = default)`.

- **`SearchRequest` members**:
  - `Collection`: Canonical camelCase collection name (normalized regardless of route casing).
  - `Term`: Raw value of `search=`, neither trimmed nor lowercased.
  - `Locale`: Effective locale for the query (explicit `locale=` or site default, computed even for non-translatable collections).
  - `SearchableFields`: Core-computed list of `Searchable`, non-`Hidden` fields (a hint only; providers may search whatever fields they index).
- **`SearchOutcome` states** (exposed via `Handled` and nullable `Ids`):
  - `SearchOutcome.NotHandled`: Core runs its built-in `LIKE` scan (always returned by `NullSearchProvider`).
  - `SearchOutcome.Candidates(ids)`: Replaces the `LIKE` scan with the returned root ids. **An empty list `Candidates([])` means "handled with zero matches"**, never a fallback to `LIKE`. Passing `null` throws immediately.
- **Invocation and composition**:
  - Called once per list request when `search=` is non-blank; never called on single-item `GET` or relation expansion.
  - Candidate ids are ANDed with `filter` and constrained by the active `deleted=` mode (trashed rows cannot leak through). Candidate order is ignored; `sort=` (or default ordering) determines result order.
  - Collection-level read authorization runs before the provider is invoked (there is no per-row authorization here, and `Hidden` is field-level). The list, facets, and aggregates all share the single resolved candidate set (see [Chapter 11](11-query-advanced.md)).
- **Registration and overrides**: Core uses `TryAdd`, so fork registrations win whether added before or after `AddStruoCms()`. Place the class in any assembly referenced by `Struo.Api` — do not add it to `Struo:ContentAssemblies` (which scans `[CmsCollection]` types only).
- **Lifetime**: Only one provider is resolved. Use `Scoped` or `Transient` lifetime (never `Singleton` unless completely stateless, to avoid capturing scoped dependencies). Keep indexes up to date using `IItemChangeListener` below.

::: warning Caution: Candidate ids as a trust boundary and engine outages
- **Trust boundary**:
  - **Supported keys and cap**: Candidate ids become typed SQL literals in `id IN (…)` (not parameterized). Only `Guid` and integer primary keys (`long`, `int`, `short`) are supported, and counts are capped by `Query:MaxSearchCandidates` (see [Chapter 4](04-configuration.md)).
  - **Contract-violation errors**: Unparseable ids, unsupported key types, or exceeding the cap are provider contract violations that return `500` `INTERNAL_SERVER_ERROR` (not `400`), logged at Error level server-side while exposing only a generic message to callers.
  - **Deduplication and input guard**: Duplicates are silently removed. Candidate ids bypass the query validator, which also clears any external candidate field at request start.
- **Engine outages**: When the search backend is unreachable, times out, or misses an index, throw `SearchUnavailableException` — REST returns `503` `SEARCH_UNAVAILABLE` ([Chapter 12](12-rest-conventions.md)), GraphQL returns HTTP `200` with the same error code ([Chapter 14](14-graphql.md)), and the raw exception message (which may contain internal hostnames) is logged server-side only. Alternatively, catch the error and return `NotHandled` to degrade gracefully to the built-in `LIKE` scan.
:::

## Change notifications: `IItemChangeListener`

`IItemChangeListener` hooks into the write side so a fork can sync search indexes, fire webhooks, or clear caches whenever items are created, updated, trashed, restored, or purged.

### Minimal implementation and registration

This listener removes both `Trashed` and `Purged` items from an external search index:

```csharp
using Struo.Application.Changes;

public sealed class MyChangeListener(IMyIndex index) : IItemChangeListener
{
    public async Task OnChangedAsync(IReadOnlyList<ItemChange> changes, CancellationToken ct = default)
    {
        foreach (var change in changes)
        {
            // Trashed rows are filtered out of reads, so remove them from the index alongside Purged rows.
            if (change.Kind is ItemChangeKind.Purged or ItemChangeKind.Trashed)
                await index.DeleteAsync(change.Collection, change.Id, ct);
            else
                await index.UpsertAsync(change.Collection, change.Id, ct);
        }
    }
}
```

Register as many listeners as needed, with a scoped lifetime; a singleton must keep scoped dependencies out of its constructor:

```csharp
builder.Services.AddScoped<IItemChangeListener, MyChangeListener>();
```

### Contract and coverage

`IItemChangeListener` defines one method: `Task OnChangedAsync(IReadOnlyList<ItemChange> changes, CancellationToken ct = default)`. Each `ItemChange` carries the canonical `Collection` name, string `Id` (lowercase for `Guid`), and `Kind`:

| Kind | When it fires |
|---|---|
| `Created` | An item is created |
| `Updated` | An item is updated or reverted from a revision |
| `Trashed` | Trashed with at least one row affected |
| `Restored` | Restored with at least one row affected |
| `Purged` | Purge target plus every cascaded child row |

- **No-op suppression**: Trashing an already-trashed item or restoring a live item affects zero SQL rows and emits no notification.
- **Purge fan-out**: Beyond the target and cascaded rows (`Purged`), every live row whose foreign key is set to `null` and every live parent losing a many-to-many junction row receives `Updated` (for example, purging a tag emits `Updated` for every live article referencing it). Already-trashed children whose foreign key is nulled are skipped (they receive `Restored` if later restored). If the same row is both nulled and purged in one purge, it appears once as `Purged`.
- **Protocol and file parity**: REST and GraphQL run identical core logic and emit identical notifications. File upload, trash, restore, and purge emit `Created`, `Trashed`, `Restored`, and `Purged` respectively (see [Chapter 15](15-files-and-media.md)).
- **Not covered**:
  - Dedicated store endpoints (account, credentials, tokens, passwords, login, site settings) do not notify listeners. Writing `user`, `role`, `permission`, or `userRole` through the generic items API *does* notify — coverage depends on the API path, not the collection.
  - Many-to-many writes notify only the side being actively edited.
  - External/ETL direct database writes outside the API do not notify.

::: warning Caution: Timing, failure semantics, cost, and recursion
- **Post-commit synchronous dispatch**: Listeners run only after the transaction commits, and `ItemChangeNotifier` **awaits every listener in registration order before returning the HTTP response**. Dispatch uses `CancellationToken.None` so client disconnects do not cancel notifications. Queue slow or durability-critical downstream work inside your listener.
- **Error isolation**: Each listener runs inside its own `try/catch`; a thrown exception is logged at Error level (type name, batch size, per-kind breakdown) without stopping later listeners, rethrowing, or retrying.
- **Post-notification steps can still fail**: Listeners succeeding does not guarantee a `2xx` response (for example, deleting a `user` revokes sessions afterward, and restore re-reads the row afterward).
- **Overhead**: With zero listeners registered, create, update, trash, and restore incur no extra work. Purge still runs its own relation lookups (one typed read per inbound SetNull relation, two per inbound many-to-many junction) regardless of listeners.
- **No recursion guard**: A listener that writes back through the generic path triggers a fresh notification cycle — design listeners to avoid loops.
:::

## Write interceptors: `IItemWriteInterceptor`

`IItemWriteInterceptor` injects business rules into the generic write path (covering both REST and GraphQL without editing `ItemService`), such as generating slugs, cross-field validation, writing audit rows, or enforcing append-only collections. The core's own rules for `file`, `user`, and `language` use this exact seam.

### Minimal example: Auto-generating a slug

```csharp
using System.Text.RegularExpressions;
using Struo.Application.Query;

public sealed class ArticleSlugInterceptor : IItemWriteInterceptor
{
    public bool AppliesTo(string collection) => collection == "article";

    public Task BeforeWriteAsync(ItemWriteContext context, CancellationToken ct)
    {
        if (context.Operation != ItemWriteOperation.Create) return Task.CompletedTask;

        var article = (Article)context.Entity;
        if (string.IsNullOrWhiteSpace(article.Slug))
            article.Slug = Regex.Replace(article.Title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return Task.CompletedTask;
    }
}
```

Registrations in `Program.cs` are additive — any number of interceptors can target the same collection:

```csharp
builder.AddStruoCms();
builder.Services.AddScoped<IItemWriteInterceptor, ArticleSlugInterceptor>();
```

### Contract and hook lifecycle

Implement `bool AppliesTo(string collection)` (receiving the canonical collection name) and override only the hooks you need (all default to no-ops):

| Hook | Runs | On exception |
|---|---|---|
| `BeforeWriteAsync` | Outside transaction, after body merge | Refuses the write |
| `InTransactionAsync` | Inside transaction, after writes | Rolls everything back |
| `AfterCommitAsync` | After commit, before listeners | Surfaces after commit |

`InTransactionAsync` runs after the main row, many-to-many links, and translations are written, and before the revision snapshot is captured. Every hook receives an `ItemWriteContext`:

- `Operation`: `Create`, `Update`, `Revert`, `Trash`, `Restore`, or `Purge` (reverts are flagged `Revert`).
- `Meta`: Collection metadata.
- `Entity`: Merged entity for create/update/revert (mutable in `BeforeWriteAsync`); existing row for trash/restore/purge.
- `Id`: Item id as a string (`null` during `BeforeWriteAsync` on create).
- `Existing`: Stored row prior to merge on update and revert (loaded only when at least one interceptor applies; `null` for other operations).
- `BodyKeys` and `Body`: Top-level request body property names and body object (empty/`null` for trash/restore/purge).
- `Changed`: In `AfterCommitAsync`, `false` when trash or restore was a no-op.

For trash, restore, and purge: nonexistent ids never reach interceptors; `BeforeWriteAsync` receives the existing row with no body; `InTransactionAsync` runs only if the row actually changed; `AfterCommitAsync` runs whenever the row existed (inspect `Changed` to filter real mutations).

::: details Advanced details: Execution order, validation pipeline, errors, and exclusions
- **Execution order**: Matching interceptors execute in registration order (core's first). Within one write: all `BeforeWriteAsync` → transaction (all `InTransactionAsync`) → all `AfterCommitAsync` → `IItemChangeListener` (on the delete-handler path, the handler notifies listeners first, then `AfterCommitAsync` runs).
- **Error mapping**:
  - `BeforeWriteAsync` and `InTransactionAsync`: Throwing `StruoDomainException` or `QueryException` returns its 4xx status (`ConflictException` → `409`, `PermissionDeniedException` → `401`/`403`, `QueryException` → `400`; unmapped exceptions return `500`). Throwing in `InTransactionAsync` rolls back the transaction.
  - `AfterCommitAsync`: The write is already committed; throwing skips remaining `AfterCommitAsync` hooks, still notifies listeners, and propagates an error to the caller. Its `CancellationToken` is decoupled from the HTTP request — use it for cache invalidation and avoid throwing.
- **Validation order on Create**: permission → `Creatable` → body shape → `MaxLength` and per-field validators → `BeforeWriteAsync` → scalar `Required` check.
  - `BeforeWriteAsync` can populate scalar `Required` fields (list-type `Required` fields are checked before the hook and cannot be filled there).
  - `ReadOnly` fields hold their class defaults and can be set by the hook.
  - **Values assigned by your hook are not re-checked by `MaxLength` or field validators** — produce valid values directly.
- **Exclusions**: Dedicated endpoints (`POST /api/files`, `POST /api/users`) bypass `ItemService` and run no interceptors. Children removed by a cascaded purge do not trigger interceptors (react to them via `IItemChangeListener`).
:::

## Delete handlers: `ICollectionDeleteHandler`

Interceptors augment deletion but cannot replace it. When deleting an item requires side effects the generic pipeline cannot express (such as removing external blobs — used by the core's `file` collection), implement `ICollectionDeleteHandler`.

- **Methods**: `AppliesTo(string collection)`, `TrashAsync(string id, CancellationToken ct)`, `PurgeAsync(string id, CancellationToken ct)` (returning `true` when the row existed), plus an optional `IsValidId(string id)` (returning `false` short-circuits to not found without querying).
- **Precedence**: The first matching handler wins. Because the core's `file` handler is registered inside `AddStruoCms()`, any custom handler for `file` must be registered **before** `AddStruoCms()` to take effect.
- **Lifecycle**: `ItemService` checks permissions and row existence, runs `BeforeWriteAsync`, and hands off completely. The handler owns the transaction, row removal, and `IItemChangeNotifier` dispatch; `InTransactionAsync` does not run. If the handler returns `true`, `AfterCommitAsync` runs with `Changed = true` (a handler cannot signal a no-op trash).

The example below uses core services `IItemRepository` and `ItemPurgePipeline` (`Struo.Application.Query`) plus `IItemChangeNotifier` and `ItemChangeSet` (`Struo.Application.Changes`) so Restrict guards, SetNull, cascade children, junction rows, translations, revisions, and change tracking match generic purges:

```csharp
public sealed class AttachmentDeleteHandler(
    IItemRepository repository, ItemPurgePipeline purge, IItemChangeNotifier notifier,
    IMyBlobs blobs, ILogger<AttachmentDeleteHandler> log) : ICollectionDeleteHandler
{
    public bool AppliesTo(string collection) => collection == "attachment";

    public bool IsValidId(string id) => Guid.TryParse(id, out _);

    public async Task<bool> TrashAsync(string id, CancellationToken ct) => await PurgeAsync(id, ct);

    public async Task<bool> PurgeAsync(string id, CancellationToken ct)
    {
        var changes = new ItemChangeSet();
        var removed = await repository.InTransactionAsync(
            () => purge.PurgeCoreAsync("attachment", id, new HashSet<(string Collection, string Id)>(), changes, ct), ct);
        if (!removed) return false;

        await notifier.NotifyAsync(changes.ToList(), CancellationToken.None);
        try
        {
            await blobs.RemoveAsync(id, CancellationToken.None);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Deleting the blob {Id} failed; the bytes are orphaned.", id);
        }
        return true;
    }
}
```

Blob deletion runs after commit and logs failures as warnings rather than reporting a committed delete as an error. Register in `Program.cs`:

```csharp
builder.Services.AddScoped<ICollectionDeleteHandler, AttachmentDeleteHandler>();
```

## Collections that cannot be created

When a collection should only be created through your fork's own dedicated endpoint rather than the generic items API, mark it `[CmsCollection(Creatable = false)]`. Generic create requests are then refused with `400` before inspecting the body. The core applies it to `file` (created via `POST /api/files`) and `user` (created via `POST /api/users`). See [Chapter 5: Defining Collections](05-collections.md) and `/api/schema`'s `creatable` field in [Chapter 13](13-rest-endpoints.md).

## File storage: `IFileStorage`

To store `file` bytes in a backend other than `local` or `s3`, set `Struo:Files:Backend` to `custom` (for example, `Struo__Files__Backend=custom`) and register your `IFileStorage` after `AddStruoCms()`. Startup fails with an error naming the key if none is registered.

Implementations must follow three contract rules:

1. Throw `FileBlobNotFoundException` on a missing key — never leak a vendor SDK exception.
2. Stream every stored blob from `ListAsync`.
3. Return a safe summary from `Describe()` for `files:sweep`, **never containing keys or connection strings**.

Minimal Azure Blob Storage example (`Azure.Storage.Blobs` belongs to your fork; assumes an existing container and omits SAS presigned URLs):

```csharp
using System.Runtime.CompilerServices;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Struo.Application.Files;
using Struo.Domain.Query;

public sealed class AzureBlobFileStorage(BlobContainerClient container) : IFileStorage
{
    public bool SupportsPresignedUrls => false;

    public Task<string?> GetPresignedUrlAsync(string key, TimeSpan ttl, CancellationToken ct = default) =>
        Task.FromResult<string?>(null);

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default) =>
        await container.GetBlobClient(key).UploadAsync(
            content, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, ct);

    public async Task<Stream> OpenReadAsync(string key, CancellationToken ct = default)
    {
        try
        {
            return await container.GetBlobClient(key).OpenReadAsync(cancellationToken: ct);
        }
        catch (RequestFailedException ex) when (ex.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            throw new FileBlobNotFoundException(key);   // contract: never leak backend exceptions for missing keys
        }
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default) =>
        await container.GetBlobClient(key).DeleteIfExistsAsync(cancellationToken: ct);

    public async IAsyncEnumerable<StoredBlob> ListAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var blob in container.GetBlobsAsync(cancellationToken: ct))
            yield return new StoredBlob(blob.Name, blob.Properties.LastModified?.UtcDateTime ?? DateTime.MaxValue);
    }

    // Printed by files:sweep: container and account only — never keys or connection strings.
    public string Describe() => $"azure blob, container {container.Name}, account {container.AccountName}";
}
```

Register in `Program.cs` after `AddStruoCms()`:

```csharp
builder.AddStruoCms();
builder.Services.AddSingleton(new BlobContainerClient(builder.Configuration["Azure:Storage:ConnectionString"], "media"));
builder.Services.AddSingleton<IFileStorage, AzureBlobFileStorage>();
```

See [Chapter 15: Files, Media, and Image Transforms](15-files-and-media.md) for built-in backend behavior and `files:sweep`.

## Key protection: `IXmlEncryptor`

To protect the DataProtection key ring without `DataProtection:Certificate`, configure `KeyManagementOptions.XmlEncryptor` after `AddStruoCms()` with your own `IXmlEncryptor` (returning an `EncryptedXmlInfo` that names its matching `IXmlDecryptor`).

::: info Info
The startup key-protection warning and `RequireKeyProtection` inspect only `DataProtection:Certificate:Path`, so a fork using a custom encryptor still sees the warning and should leave `RequireKeyProtection` off.
:::

## Your own errors: `StruoDomainException`

To define custom client-facing errors, subclass `StruoDomainException` with an error code, HTTP status in `400`–`499`, and message. Both REST and GraphQL forward them unchanged. See [Chapter 12](12-rest-conventions.md#your-own-error-codes) for conventions and validation rules.

## Extending the GraphQL schema: `ConfigureGraphQl`

`ConfigureGraphQl` is a builder hook receiving HotChocolate's `IRequestExecutorBuilder` after the core schema is registered and before the server builds, letting forks add query fields, mutations, and custom object types using HotChocolate's native API.

```csharp
using HotChocolate.Types;

public sealed record BuildInfo(string Version);

[ExtendObjectType("Query")]
public sealed class BuildInfoQuery
{
    public BuildInfo GetBuildInfo() => new("1.4.2");
}
```

Register via the `AddStruoCms()` callback in `Program.cs`:

```csharp
builder.AddStruoCms(cms => cms.ConfigureGraphQl(graphQl => graphQl
    .AddTypeExtension<BuildInfoQuery>()));
```

Callers can then query `{ buildInfo { version } }` at `/graphql` alongside generated fields.

::: danger Security Warning: Guard your own Mutation fields
StruoCMS attaches authentication and permission checks to the **fields it generates**, not to the `Mutation` type itself. Any mutation field your fork adds runs for anonymous callers unless you explicitly enforce authentication and authorization in its resolver (HTTP CSRF middleware still applies).

Because your callback executes after the core's, changing builder settings (introspection, cost/depth rules, DI scopes) overrides the core defaults.
:::

Example mutation requiring a signed-in caller:

```csharp
[ExtendObjectType("Mutation")]
public sealed class BuildInfoMutation
{
    public string RefreshBuildInfo([Service] IHttpContextAccessor accessor) =>
        accessor.HttpContext?.User.Identity?.IsAuthenticated == true
            ? "refreshed"
            : throw new GraphQLException("Sign in to run this mutation.");
}
```

Custom names must not collide with the generated schema, or startup fails with `GraphQL name collision`. Heavier fork queries may need higher limits on `GraphQl:MaxExecutionDepth`, `GraphQl:MaxFieldCost`, `GraphQl:MaxTypeCost`, `GraphQl:MaxFieldCycleDepth` (max occurrences of one field along a path), or `GraphQl:MaxBatchSize` (max variable sets per request); see [Chapter 14: GraphQL API](14-graphql.md).

## What's next

With backend extension points covered, [Chapter 19: Admin Customization](19-admin-customization.md) returns to the Vue SPA to distinguish what can be customized via metadata from what requires editing `frontend/src`.
