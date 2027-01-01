# Changelog

## 1.3.0 — unreleased

This version has no new migration and no breaking change.

### Added

- A fork's own buttons can download a file. `apiClient.getFile(path)` fetches an endpoint that returns
  the bytes and resolves to `{ blob, fileName }`; `saveFile(file, fallbackName)` from `@/lib/saveFile`
  opens the browser's download. A failed response throws `ApiError` like every other `apiClient`
  method, and a 204 or an HTML page without `Content-Disposition` counts as an unexpected response.
  Do not use `getFile` for `/files/{id}/content`: with `Struo:Files:PresignedRedirect` on and a storage
  that can sign URLs it redirects to the storage, and the browser can block that redirect through the
  storage's CORS rules or the admin's Content-Security-Policy.
- When `Struo:Cors:AllowedOrigins` is set, the API exposes `Content-Disposition` and `Retry-After` to
  those origins, so an admin served from another origin can read a download's file name and the
  rate-limit wait.

- The admin is usable on phones and tablets, from 320px wide, by touch, mouse or keyboard:
  - Save stays at the bottom of the screen on the create and edit pages below 768px.
  - With the caret in a table, the editor's table button lists the table actions (rows, columns, delete)
    instead of the insert grid, at every width. An **Edit alt text** button appears while an image is
    selected. A long press on a table cell or an image opens its menu, and images can be resized by touch.
  - The media library has a **Select** button: tap files and folders, then move them together.
    Ctrl, ⌘ and Shift clicks work as they did. The selection toolbar stays in view while the list scrolls.
  - The interface language can be changed from the account menu at 520px and below.
  - The login page has an **Interface language** select below the card, at every width. A message on
    screen changes language with the page, and what was typed stays.
  - Checkboxes, close buttons, sort buttons and other small controls answer to a larger area on
    devices with a touch screen. They look the same.
- `pnpm e2e:layout` checks that every page and dialog it knows can be reached at seven window sizes, with
  a mocked API. CI runs it in a job of its own, `layout`: Chromium, Firefox and WebKit each get a job
  that serves the admin image and needs no API or database. The `e2e` job runs the `core` tests in
  Chromium only. `pnpm e2e:typecheck` type-checks the `core` and `layout` Playwright specs (not `e2e/sample`), which `pnpm build` leaves out.

### Changed

- A list with many columns scrolls inside its own box. It does not widen the page any more, so the
  header buttons stay on screen.
- Long JSON, tables, links and names in the edit page, dialogs, messages and the media library scroll,
  wrap or are cut with an ellipsis inside their own box, so the buttons beside them stay reachable.
- The media library's list view hides type, size, dimensions and upload date when the list is
  narrower than 840px. They are in the file's detail dialog.
- Changing the view or searching in the media library clears the selection. A file or folder that leaves
  the list for another reason, a delete or a move for example, leaves the selection too.
- A move that fails for some of the files says how many moved and how many failed.

### Fixed

- The folded sidebar scrolls when the collections do not fit the window.
- A sign-in that fails while the interface-language list is open shows its message as soon as the list
  closes, and the message takes the focus so that a screen reader announces it.
- In Safari and on Android, the editor's toolbar did nothing on an untouched text that ends in a code
  block or a table.
- A click on an image's resize handle without dragging stored the width the image had on that screen.
- While a scrolled list reloaded, its loading veil covered the top bar.
- In Safari, a field with an error could end up under the top bar after a failed save.

## 1.2.0 — 2027-01-01

This version has no new migration and no breaking change.

### Added

- A fork can add its own buttons to the admin's list and edit pages. Register them in
  `frontend/src/extensions/index.ts`, which the template ships empty and a fork owns: `listActions`
  for the list page header, `rowActions` for each list row and `formActions` for the edit page
  header. A button opens a dialog or runs a function, and is tied to the collections it names. The
  trash view and the create page have none.
  - Without `visible`, a button shows only to users with write permission on the collection;
    `visible: () => true` shows it to everyone who can open the page. Hiding a button does not
    protect anything: the API endpoint it calls must check permissions itself.
  - The action calls `context.refresh()` after it changed data; the page does not reload on its own.
  - A fork's requests use `apiClient` with paths built by `apiPath`, like the rest of the admin's
    source. The registry throws at startup on a duplicate id, a button with no collection, a row
    button without an icon, or one with both or neither of a dialog and a function.
  - On the list page `context.query` is a `URLSearchParams` with the filter, sort and locale
    parameters the list request sends, without paging.

### Changed

- Header action buttons wrap onto a new line on narrow screens.
- Packages: HtmlSanitizer is 11.0.103, Scalar.AspNetCore 3.6.0 and TanStack Table 9.3.8. The
  frontend's test and build tools move past the published advisories for `postcss-selector-parser`,
  `minimatch` and `glob`; none of them is part of the built admin.

## 1.1.0 — 2026-12-31

This version has no new migration and no breaking change.

### Added

- The content of a file in the media library can be replaced in place. The admin's file details dialog
  has "Replace file"; the API is `PUT /api/files/{id}/content`, a `multipart/form-data` request with
  `file` and, optionally, `version` (the file's current version; another value answers `409`
  `VERSION_CONFLICT`). It needs write permission on `file` and answers the fields of an upload plus
  `version`.
  - The id, URL, content type, status, folder, the title and alt text in every language, and every
    reference stay the same. The file name, size and dimensions become those of the new file.
  - Only the same kind of file is accepted: the same extension in any case, or the same content type
    other than `application/octet-stream`; when neither file has an extension, the same content type
    is enough. Anything else answers `400`. The content is checked and stored under the original
    file's content type.
  - The old content is not kept and cannot be recovered. When a replacement fails, the original stays
    readable.
  - Item write interceptors (`IItemWriteInterceptor`) do not run; an `IItemChangeListener` receives
    `Updated` for the file.
- `FileService.ReplaceContentAsync` does the same for a fork's own code. It cannot be called inside an
  open transaction and throws `InvalidOperationException` there.

### Changed

- The admin image's nginx applies `CLIENT_MAX_BODY_SIZE` to `/api/files/{id}/content` as well. A
  deployment with its own reverse proxy that raises the request size for `/api/files` only adds this
  path; otherwise the proxy refuses a large replacement.
- The admin's file previews and thumbnails request `?v=<version>`, so the browser fetches a file again
  after its content is replaced. A copied file URL and the image URLs in rich text do not carry it.

## 1.0.1 — 2026-12-28

A maintenance release: package and base-image updates. The core's own code and its database schema are
the same as in 1.0.0, so there is no migration to run.

### Changed

- HotChocolate is 16.8.3. GraphQL accepts an empty selection set, which 1.0.0 refuses with a
  validation error: `{ articles { } }` answers `{ "data": { "articles": {} } }`. A fork with its own
  GraphQL types, directives or type interceptors reads HotChocolate's 16.7 to 16.8 migration guide.
- Scalar.AspNetCore, which serves the API explorer, moves from 2.21.0 to 3.5.2.
- Other backend packages: the `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` packages,
  `Microsoft.Data.Sqlite` and `System.Security.Cryptography.Pkcs` are 10.0.16, HtmlSanitizer is
  11.0.90 and AWSSDK.S3 is 4.1.100.2.
- Admin: Vue is 3.5.48, vue-i18n 11.4.29, Pinia 4.1.1, TanStack Table 9.3.3 and TipTap 3.35.3.
- The frontend image builds on `node:24.24.0-alpine` and runs on `nginx:1.30.9-alpine`.
- Dependabot proposes no 11.x major for the packages versioned with .NET, nor for `Npgsql` and
  `Serilog.AspNetCore`, while the project targets .NET 10. The reason is in
  `docs/ai/decisions/dotnet-versioned-packages-stay-on-10x.md`.

## 1.0.0 — 2026-12-10

The changes since 1.0.0-rc.4. The breaking changes since v0.41.0 are listed in the `1.0.0-rc` sections.

### Changed

- Removing a user's API access token and changing a user's password clear the token's issue time and
  last-used time together with the token, as making the user a super-admin does.
- HtmlSanitizer is 11.0.26. The core sanitizer works from an explicit list of tags and attributes, so
  what it lets through is the same.

### Security

- `Microsoft.Bcl.Cryptography` is pinned to 10.0.16. GHSA-jhxf-6qff-p2jg (CVE-2026-128145, high, a
  denial of service in .NET) covers the 10.0.2 that `Microsoft.IdentityModel.Tokens` brings in, and
  NuGet audit fails the package restore for it with `NU1903`. 1.0.0-rc.4 and earlier versions lack the
  pin, so `dotnet restore`, `dotnet build` and the image builds fail on them; they restore again once
  1.0.0 is merged.

## 1.0.0-rc.4 — 2026-12-10

### Changed

- A write that makes a user a member of a super-admin role clears that user's API access token, in the
  same transaction that ends their cookie sessions. A token issued before the promotion answers `401`;
  a super-admin issues a new one for the account afterwards. A user who already is a super-admin, a
  membership in any other role, and a removal from the super-admin role leave the token in place. An
  integration that runs on the token of an account being promoted needs the new token.
- A validation error detail may carry `kind`. It is `"required"` on a detail whose `field` is the field
  whose value is missing, for an item's own fields and for a required translation, and absent on every
  other detail. REST `error.details[]` and the GraphQL `details` error extension both carry it. An
  interceptor of a fork that reports its own details compiles as written. When it reports a missing
  value for a field the form has no input for, the detail carries `Kind = QueryErrorKinds.Required`
  for the admin to word it as a missing value; for a detail without `Kind` the save banner shows the
  server's message.
- `Kind` is a trailing positional parameter of `QueryErrorDetail` and of `ValidationDetail`. Code that
  deconstructs either type by position, or matches it with a positional pattern
  (`var (field, locale, message) = detail;` for example), adds the new position.

### Fixed

- Admin: a save refused for a field the form has no input for is worded as a missing value only when
  the server marks it so (`kind: "required"`). A refusal of another sort naming such a field, an
  out-of-range or malformed value reported by a fork's interceptor for example, shows the server's
  message in the save banner instead of asking the operator to supply a value.
- An item update of a `user` saved from a copy read earlier leaves the API access token and its
  timestamps as they are in the database, so it cannot write back a token that a password change, a
  token removal or a promotion cleared in between.

## 1.0.0-rc.3 — 2026-12-09

> [!CAUTION]
> **Breaking**
>
> - A caller who is not a super-admin makes a user a member only of a role whose grants it holds.
>   Creating a `userRole` item, moving one to another role or user, and adding a role through `roles`
>   on a `user` write answer `403 FORBIDDEN` when the role has a read, write or delete flag on for a
>   collection on which the caller does not hold that flag. The GraphQL `createUserRole`,
>   `updateUserRole` and `updateUser` mutations follow the same rule. A flag held through the `public`
>   role counts as held. Removing a membership, sending the roles a user already has, and assigning a
>   role without grants are not limited, and a super-admin is not limited. A user administrator who
>   assigned roles with more access than their own gets `403`: a super-admin makes the assignment, or
>   gives the administrator the grants first.
> - The `UserRoleWriteInterceptor` constructor takes
>   `(IEntityRegistry, SuperAdminGuard, ISuperAdminPromotionSessions, RoleAssignmentCeiling)`, and the
>   `UserWriteInterceptor` constructor takes
>   `(IEntityRegistry, IUserSessionRevocationService, SuperAdminGuard, RoleAssignmentCeiling, ISuperAdminPromotionSessions, IUserCredentialStore?)`.
>   A fork that builds `UserRoleWriteInterceptor` itself passes `ISuperAdminPromotionSessions` in place
>   of `IUserSessionRevocationService` and adds `RoleAssignmentCeiling`; one that builds
>   `UserWriteInterceptor` itself adds `RoleAssignmentCeiling` and `ISuperAdminPromotionSessions` after
>   `SuperAdminGuard`. A fork coming from before v0.40.0
>   that builds `PermissionWriteInterceptor` itself passes
>   `(IEntityRegistry, SuperAdminGuard, IMetadataProvider, GrantCeiling)`.
> - Core migration `202612090000` adds the `sessiongeneration` column to the users table. Apply it with
>   `./struo migrate` before the new version serves requests: every login and every cookie request reads
>   the column.

### Changed

- A write that makes a user a member of a super-admin role ends that user's sessions through a session
  generation. The users table keeps a counter, a cookie session carries the value it was issued under,
  and every cookie request compares the two on the user read it already makes. The promotion increments
  the counter inside its own transaction, so a session issued before it is refused on its next request
  even when removing the stored sessions fails, and so is a sign-in that read the account before the
  promotion and finished after it. Removing the stored sessions is cleanup: a failure is logged and the
  write reports success, without `SESSION_REVOCATION_FAILED`. The upgrade itself ends no session: one
  issued before it counts as generation zero. Without `Redis:ConnectionString` sessions live in the
  process, so the restart that comes with any upgrade ends them. Bearer tokens are not affected.
- An enabled OIDC provider may use an `http` Authority in the Development environment when its host is
  loopback (`localhost`, `127.0.0.1`, `[::1]`), so a local identity provider works without TLS. Any
  other `http` Authority, and any `http` Authority outside Development, stops the host at startup.
- Admin: when a save is refused for a field that the form has no input for and the schema does not
  list (a required `Hidden` field, for example), the save banner says so in the interface language
  and names the field, instead of showing the server's English sentence.

### Fixed

- A `U+0000` character in a read request is a client error on every backend instead of a `500` on
  PostgreSQL. `filter` paths and values, `search`, `sort`, `fields`, facets, aggregate and the deep
  tree on REST and GraphQL, an item id, and the `email` inputs of the login-lock endpoints answer
  `400 BAD_USER_INPUT` without repeating the value. A password login whose email holds it fails like
  an unknown email (`401`, counted toward the lock). An external login whose email or name holds it
  is refused before any account lookup.

## 1.0.0-rc.2 — 2026-12-09

> [!CAUTION]
> **Breaking**
>
> - An enabled OIDC provider whose `Oidc:Providers:<id>:AllowedEmailDomains` entry can never match
>   stops the host at startup: an entry with leading or trailing white space, white space inside, an
>   `@` or a `*`. So does an `AllowedTenantId` with leading or trailing white space. The message
>   names the key and its environment variable
>   (`Oidc__Providers__<id>__AllowedEmailDomains__<index>`). Write a bare domain such as
>   `example.com`, and the tenant id without spaces. A disabled provider is not checked.
> - An enabled OIDC provider whose `Oidc:Providers:<id>:Authority` is not an absolute `https` URL
>   stops the host at startup. Set `Oidc__Providers__<id>__Authority` to the provider's `https`
>   address; a provider served over `http` (a local Keycloak, for example) needs an `https`
>   address in front of it.
> - The `UserRoleWriteInterceptor` constructor takes an `IUserSessionRevocationService`. A fork that
>   builds the interceptor itself passes the service.
> - A caller who is not a super-admin grants a role only what it holds. `PUT /api/roles/{id}/permissions`,
>   a create or update of a `permission` item over REST and the GraphQL `createPermission` and
>   `updatePermission` mutations answer `403 FORBIDDEN` when they turn on a read, write or delete flag
>   for a collection on which the caller does not hold that flag. A flag the grant already had stays
>   on, and turning a flag off or removing a grant is not limited; a grant moved to another role or
>   collection counts as new. A role editor who handed out access they lack gets `403`: a super-admin
>   makes that change, or gives the editor the grant first.
> - The `RolesController` and `PermissionWriteInterceptor` constructors take a `GrantCeiling`. A fork
>   that builds either itself passes it.
> - A field with `Interface = FieldInterface.Password` is write-only. REST never returns its value: not
>   in an item read or list, the response of a create or update, an expanded relation, a junction
>   payload, a translation map or a revision snapshot. A `filter`, `sort`, `fields`, `facets`,
>   `aggregate` or relation path that names it is refused the way a `Hidden` field is. The field stays
>   in `/api/schema` and stays writable; a revert restores its stored value. A client that read the
>   value back over REST keeps its own copy, or declares the field with another interface.
> - `Searchable = true` on a `Password`-interface field stops the host at startup. Remove the flag.
> - These settings used to start the host and now stop it at startup, with a message naming the key:
>   - a `DataProtection:Certificate:Path` file, or a `DataProtection:Certificate:Previous` entry, that
>     holds no private key. Such a file encrypted the key ring with keys nothing could decrypt again;
>     export the PKCS#12 file with its private key.
>   - a `Database:ConnectionString` that sets `UseAffectedRows=true` when `Database:DbType` is `MySql`
>     (MariaDB included). Updates rely on the connector reporting matched rows; remove the option or
>     set it to `false`. The `migrate` commands refuse it as well.
> - A GraphQL request that selects one relation more than once under the same parent (through aliases)
>   with different `filter`, `sort`, `limit` or `offset` is refused with `BAD_USER_INPUT`. Every such
>   selection used to receive the rows of the first one. Selections with the same arguments are
>   answered as before; a client that needs two different slices sends two queries.

### Added

- Startup warnings in Production: an S3 `Struo:Files:S3:Endpoint` that is an `http://` URL on a
  non-local host; a `DataProtection:ApplicationName` that is still the template's default project
  name, which shares the data-protection keys with every project that kept it (run
  `./struo project:init <Name>` or set the key); a host assembly that still carries the template's
  user-secrets id.
- A startup warning for a `Required` field the admin form has no input for: a `Uuid`-interface field
  that is not the key of a relation or of a junction collection, or a `Hidden` field of a non-nullable
  value type. A create from the admin fails on it unless an API client or a write interceptor supplies
  the value. When the server should produce the value, declare the field `ReadOnly = true` and give
  the property an initial value.

### Changed

- `make:migration --entity <Type>` for a collection entity with a translation sidecar writes one
  migration that creates the entity's table and then the sidecar's table with its `(fk, locale)`
  unique index; `Down` deletes the sidecar first. The command prints a line naming both tables. A
  script that runs `make:migration` a second time for the sidecar type after this release generates a
  second migration creating the same table, and `migrate` fails on it: drop the second run. Naming a
  sidecar type directly generates the sidecar's table alone.
- `make:migration --entity <Type>` prints one line per many-to-many junction type of the collection,
  saying its table is not in the migration and naming the `make:migration --entity <junction type>`
  run it needs.
- A write that makes a user a member of a super-admin role they did not belong to ends all of that
  user's sessions once it is committed, so a session issued under narrower permissions does not
  carry over; the user signs in again. This covers the `roles` of a `user` update and a `userRole`
  row that is created or moved. A user who already belonged to a super-admin role keeps
  their sessions, and removing a membership revokes nothing. When revoking the sessions fails, the
  response is `500` with the code `SESSION_REVOCATION_FAILED` and the change stays committed.
- The admin's `Password` input starts empty. An update leaves an input the editor did not type in out
  of the request, so the stored value is kept, and a required `Password` field does not block that
  update. An update that omits the key keeps the stored value over the API as well; sending `null`
  clears a nullable field.
- The `400` for a missing required field and for a field with an invalid value carries `details`
  naming the field, over REST and GraphQL. A row of a repeater names the repeater field. Messages
  and statuses are unchanged.
- A request string that contains the character U+0000 is refused with `400 BAD_USER_INPUT` naming the
  field, on every database: in an item write (own fields, translations, repeater rows, key-value
  entries, tags, junction payload), an uploaded file's name, the brand name and a user created through
  `POST /api/users`. On PostgreSQL such a request answered `500`; the other databases stored the
  character. A `Json`-interface field is not checked.
- The tests of the brand-name and application-name defaults configure the values themselves and do
  not depend on `src/Struo.Api/appsettings.json`. A fork that sets `Branding:Name` or
  `DataProtection:ApplicationName` in that file keeps `Struo.Tests` green. The check that the
  template itself ships neither key is in `Struo.Tests.Template`, the template's own guards; it
  fails in such a fork, which deletes that project.
- Admin: the role permission matrix disables the read, write and delete boxes the signed-in editor
  may not turn on, which are the flags the editor does not hold on that collection. A flag the role
  already has can be turned off. A super-admin sees every box enabled.
- Admin: a `400` that names a field is shown where the editor can act on it. A refusal naming a
  relation's foreign key appears on the relation input. A refusal naming a field the form has no
  input for appears in the save banner as a localized sentence naming the field. A required field
  that was sent blank shows the admin's own localized message.
- Admin: on an existing item, a `Password` input says that leaving it blank keeps the stored value.

### Fixed

- An `AllowedEmailDomains` pin compares the whole domain of an address that has exactly one `@`
  with a local part. An address with a second `@` (`a@evil.com@example.com`) is refused; it passed
  a pin on `example.com`.
- The startup warning about an unrestricted OIDC sign-in names the environment variable for
  `AllowedEmailDomains` in the form that binds, `Oidc__Providers__<id>__AllowedEmailDomains__0`.
  The comment in `appsettings.json` says that an array key takes one variable per element.
- A repeater row is dropped as blank when every sub-field a request can set is blank. A row type with
  a `ReadOnly` value-type sub-field never counted as blank.
- Sorting by a relation path that ends in a translatable field (`sort=category.name`) orders by the
  value at the query locale. It answered `500`.
- Sorting by a relation path that ends in `id` orders by the target's declared primary key when that
  key's property is not called `Id`. It answered `500`.
- GraphQL: the `locale` of a `create…` or `update…` mutation applies to the file fields of the
  returned node, and a mutation that names an unknown, disabled or ill-formed `locale` is refused
  before anything is written. It used to commit the write and then return the error.
- GraphQL: the arguments of a nested to-many field accept a variable inside an object or list literal
  (`filter: { status: { eq: $s } }`) and an optional variable the request does not supply.
- GraphQL: the nested relations selected under every `items` alias of a list field are expanded.
- `FileService.UploadAsync` called with a `length` smaller than the stream refuses a stream over
  `MaxUploadBytes` (`413`). For some image types it stored the file without its tail.
- `./struo make:migration <Name> --output <dir>` creates `<dir>` and its missing parents. A new fork
  has no `src/Struo.Api/Migrations` directory, and the first run exited `2` there. An `--output` that
  is a file still exits `2`.
- Admin: a many-to-one left blank on create is left out of the request. The admin sent `null` for
  its key, which a non-nullable key refuses with `400`; the key takes its default value.

### Removed

- The startup warning about a `Password`-interface field that is not `Hidden`.

## 1.0.0-rc.1 — 2026-12-07

### Added

- `./struo project:init <Name>` gives a project built on the template its own identity. It renames
  the solution file at the repository root to `<Name>.slnx`, writes the project name into
  `struo.project.props`, and replaces the template's user-secrets id there with a new one, so two
  projects on one machine do not share user secrets. An id that is already the project's own is
  kept. `<Name>` is 1 to 64 ASCII letters, digits, `.`, `_` or `-`, starting and ending with a
  letter or digit. The command edits files only and needs no database; a failed step undoes the
  ones before it. The values are compiled into the assemblies and take effect at the next build.
  After it, set the project's user secrets again.
- `struo.project.props` at the repository root holds the project name (`StruoProjectName`) and the
  user-secrets id (`StruoUserSecretsId`). The file belongs to the fork: the template keeps its two
  values as they are, so an upstream merge does not touch a fork's values.

### Changed

- `Branding:Name` and `DataProtection:ApplicationName` are not set in `appsettings.json`; each
  defaults to the project name, which is `StruoCMS` until `project:init` changes it. A configured
  value, and a value a fork sets in code after `AddStruoCms()`, take precedence as before. A fork
  that edited either key in `appsettings.json` gets a merge conflict on that line: keep the fork's
  value. Changing the project name of a deployment that has signed-in users signs them out once,
  unless `DataProtection__ApplicationName` is set to the earlier name.
- `src/Struo.Api/Struo.Api.csproj` takes `UserSecretsId` from `struo.project.props`. A fork that
  changed the id in the project file puts its id in `StruoUserSecretsId` instead.
- Nothing depends on the name of the solution file. The test helper `RepoRoot` finds the repository
  root by `struo.project.props`.

### Fixed

- A `<Version>` with a prerelease suffix, such as `1.0.0-rc.1`, builds. The host's file version is
  the numeric part of the version.

## 0.41.0 — 2026-12-06

> [!CAUTION]
> **Breaking**
>
> - A first command-line argument that is a bare word starts no host: one that is not a command
>   (`migrat`, `migrate-status`, `bogus:cmd`) prints `Unknown command` to stderr and exits with
>   code 2. It used to be ignored, and the web host started. An argument that starts with `-` or
>   `/`, or contains `=` (`--urls …`, `--Key:Sub=v`, `Key:Sub=v`), is host configuration as before.
>   A fork that passes its own bare word as the first argument handles it before
>   `MigrationCli.Parse` in `Program.cs`. A fork that keeps its own `Program.cs` adds the
>   `StruoCmsCommands.TryRejectUnknownCommand` call from the template's, so the command is rejected
>   before the host is built.
> - The blog sample is no longer a project. `samples/Struo.Sample.Blog` and
>   `samples/Struo.Sample.Blog.Tests` are removed from the repository and from `StruoCMS.slnx`; the
>   sample ships as template files in `templates/samples/blog/` that `./struo sample:install` copies
>   into the host project. A fork that changed no file under `samples/` merges this release without a
>   conflict: the merge deletes the two sample projects and their solution entries and adds
>   `templates/samples/blog/`, so there is nothing to resolve, and `./struo sample:install` brings the
>   sample back as source files. A fork that changed a file under `samples/` finds its edits carried
>   into the renamed files under `templates/samples/blog/` and `tests/Struo.Tests.SampleTemplate/`, or
>   conflicts there, and a modify/delete conflict on a project file. To keep the sample as a project,
>   it restores its `samples/` directory from its own side (`git checkout HEAD -- samples` during the
>   merge), takes the release's version of the files under `templates/samples/blog/` and
>   `tests/Struo.Tests.SampleTemplate/`, and adds the two projects back to its solution file, because
>   the merge removes them; its `ProjectReference` and `Struo:ContentAssemblies` entry keep working.
>   Or it moves the entity files and the migration into `src/Struo.Api/Content/` and
>   `src/Struo.Api/Migrations/` without changing the migration's version, so the database sees the
>   same migration. Do not run `sample:install` against a database that already holds the sample's
>   tables.
> - The template guards `Host_project_has_no_project_reference_into_samples` and its test-project
>   counterpart are named `…_into_templates` and check `templates/`.
> - The manual is not part of this repository. `docs/guide/`, `docs/scripts/`, `docs/.vitepress/` and
>   the `docs/` package files are removed; `docs/` holds `ai/` only. The manual is published at
>   <https://jimmy-yu-uu.github.io/struo-cms-official-site/> and written in the repository
>   `struo-cms-official-site`, which also holds the capture tool and the manual's build checks.
>   Merging this release deletes the files a fork left unchanged; a file the fork edited comes up as
>   a modify/delete conflict, where the fork chooses to keep it.
> - A fork that keeps its own manual: the documentation guards read a manual only from the directory
>   `STRUO_MANUAL_ROOT` names, so without the variable `docs/guide/` is not checked. Set
>   `STRUO_MANUAL_ROOT=docs/guide` where `dotnet test` runs. Every `.md` file under that directory is
>   then checked, a `changelog.md` among them.
> - `.github/dependabot.yml` has no entry for `/docs`. A fork that keeps the VitePress project there
>   adds the entry back to keep its dependency updates.
> - The `docs` job is removed from `.github/workflows/ci.yml`. A fork whose branch protection
>   requires a check named `docs` removes that requirement, or keeps its own job.
> - The changelog files are `CHANGELOG.md` and `CHANGELOG.zh-TW.md` at the repository root.
> - The standing gates are four: `dotnet build`, `dotnet test`, and `pnpm test` and `pnpm build` in
>   `frontend/`. `pnpm build` in `docs/` is not one of them.

### Added

- `./struo <command>` (`.\struo <command>` on Windows) runs a command from the repository root
  without naming the host project; `./struo` alone starts the host. It runs
  `dotnet run --project src/Struo.Api -- <command>`, which keeps working as it is.
  `STRUO_HOST_PROJECT` names a renamed or moved host project, and `STRUO_RUN_OPTIONS` adds
  `dotnet run` options such as `--no-build`.
- Through the wrapper, a relative `make:migration --output` resolves against the directory the
  command was run from.
- `./struo sample:install` copies the blog sample (six entity files and one migration) into the
  host project's `Content/Blog/` and `Migrations/` directories, in the host's namespace. The files
  are the fork's own from then on. It overwrites nothing: an existing file, collection, entity type,
  table name or `CreateBlogSchema` migration stops it with exit code 2.
- In `src/Struo.Api`, the `Content/` and `Migrations/` directories belong to the fork, like
  `Program.cs`. The template keeps them empty, so an upstream merge does not touch them. A separate
  content class library listed in `Struo:ContentAssemblies` works as before.

### Changed

- `AGENTS.md`, `docs/ai/` and comments in the code name manual chapters by title and state the rules
  an agent needs themselves, so they read the same in a fork without the manual. `AGENTS.md`,
  "Where to read more", gives the manual's address, the form of a snapshot address for a fork on an
  older core, and `llms.txt`.
- A `STRUO_MANUAL_ROOT` value that is not a directory fails the documentation guards. Without the
  variable they check `AGENTS.md`, `CLAUDE.md`, `docs/ai/` and the code.
- A step of the CI `backend` job that runs in the template repository only fails when a tracked
  file other than the two changelogs names a `docs/guide` path.
- The startup messages of `DatabaseTlsWarnings` and `ColumnDeclarationCheck` name the manual
  chapter by title.
- `make:migration` names the full path in the message for an output directory that does not exist.

### Fixed

- `make:migration --output ""` is a usage error with exit code 2.

## 0.40.0 — 2026-12-04

> [!CAUTION]
> **Breaking**
>
> - An existing local account in a super-admin role does not sign in through an external (OIDC)
>   provider by default; a new sign-in is refused. A session that exists at the upgrade keeps working
>   until it expires. A super-admin who signs in only through SSO and has no password cannot sign in
>   again once that session ends: set `Oidc__Providers__<id>__AllowSuperAdminSignIn=true` before
>   upgrading, or give the account a password first.
> - An address taken from the `preferred_username` claim (when there is no `email` claim) never
>   counts as a verified email. A provider with `RequireEmailVerified` set to `true` no longer maps
>   such a sign-in to an existing local account.
> - These settings used to start the host and now stop it at startup, with a message naming the key
>   ([Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration)):
>   - A `REPLACE_ME` placeholder from the shipped settings left in place.
>   - A `Struo:Cors:AllowedOrigins` entry that is not an explicit origin: the wildcard `*`, a path,
>     an empty or zero-padded port, or the scheme's default port written out
>     (`https://example.com:443`). Write it the way the browser sends `Origin`.
>   - An S3 `Endpoint` that is not an absolute `http`/`https` URL, has surrounding whitespace, or
>     carries credentials; a `PresignTtlSeconds` out of range.
>   - A `Struo:Files:AllowedContentTypes` entry that can never match an upload: one with parameters
>     (`text/plain; charset=utf-8`), with surrounding whitespace, or a media range (`image/*`). Write
>     the bare media type.
>   - A blank or placeholder `AllowedTenantId`, or a blank entry in `AllowedEmailDomains`, on an
>     enabled OIDC provider.
>   - A storage, image cache, log or certificate path written drive-relative (`C:uploads`).
> - Relative storage, image cache, log and certificate paths resolve against the content root, not
>   the process working directory. A deployment that starts the host from another directory makes
>   these paths absolute, or moves the existing files under the content root.
> - A `[CmsField]` property of a Repeater sub-type declared as a non-nullable value type (`int`,
>   `bool`, `DateTime`, `Guid`, …) stops the host at startup with a message naming the property.
>   Make it nullable (`int?`); a Repeater is stored as JSON, so no migration is needed
>   ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections)).
> - A create that does not send the key of a `Required` field of a non-nullable value type answers
>   `400`. It used to store the type's default (`0`, `false`). Server-filled and read-only fields are
>   not checked. Send the key from the client ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections)).
> - A filter, sort or aggregate on a many-to-one foreign key needs read permission on the target
>   collection, and answers `403` without it. Only the permission on the collection holding the key
>   was checked. Grant the roles that need such queries read on the target
>   ([Chapter 17](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/17-roles-and-permissions)).
> - A `permission` row written through the item API must name a known collection, or the write
>   answers `400`; the name is stored in the collection's declared casing.
> - An upload whose `Content-Type` cannot be parsed answers `400`; the stored type is the bare media
>   type. A download whose stored type is not a valid media type is sent as
>   `application/octet-stream` ([Chapter 15](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/15-files-and-media)).
> - The number of variable sets one GraphQL request carries is bounded by `GraphQl:MaxBatchSize`
>   (default 50). A larger request is refused; a fork that needs larger batches raises the key
>   ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql)).
> - The admin's `Date` interface stores the calendar day (`YYYY-MM-DDT00:00:00Z`) and the `Time`
>   interface the clock time (`1970-01-01THH:mm:00Z`), both independent of the editor's time zone.
>   The stored value used to depend on the editor's time zone. Existing values are not rewritten; a
>   fork that uses these interfaces decides whether its stored data needs correcting.
> - The Docker build context excludes `appsettings.Production.json` and SQLite database files. A
>   deployment that baked production settings into the image through that file uses environment
>   variables or a mounted settings file; the bootstrap admin password comes from
>   `Auth__BootstrapAdmin__Password` or a secret manager ([Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment)).
> - The new migration `AddFileStorageKeyIndex` creates an index on the `storagekey` column of
>   `files`. On a large table writes can be blocked while the index builds; upgrade off-peak
>   ([Chapter 21](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/21-schema-and-upgrades)).
> - Every command of a migration runs under `Database:MigrationCommandTimeoutSeconds` (default 300
>   seconds, `0` for no limit), which takes precedence over a command timeout written in the
>   connection string. Raise the key for a migration that needs longer.
> - The built-in log file starts a new file when `Struo:Logging:FileSizeLimitBytes` (default 1 GiB)
>   is reached and keeps only `Struo:Logging:RetainedFileCountLimit` files (default 31). Raise the
>   key to keep more.
> - The `ExternalLoginService` constructor takes a `SuperAdminGuard`; the one taking only an
>   `IExternalUserStore` is removed. A fork that builds the service itself passes the guard.

### Added

- `Oidc:Providers:{id}:AllowSuperAdminSignIn`, `GraphQl:MaxBatchSize`,
  `Database:MigrationCommandTimeoutSeconds`, `Struo:Logging:FileSizeLimitBytes` and
  `Struo:Logging:RetainedFileCountLimit` ([Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration)).
- Startup warnings: an enabled OIDC provider that neither requires a verified email nor restricts
  the tenant or domain; in Production, a `Redis:ConnectionString` that reaches a non-local server
  without TLS; in every environment, a `Redis:ConnectionString` written as a URI; a
  `Password`-interface field that is not `Hidden`.
- The admin's `Password` interface renders a masked input.
- The admin shows a not-found page for an unknown address.

### Changed

- The rate limiter runs ahead of permission resolution.
- Concurrent `/health/ready` checks share one database probe; a probe stuck for more than four
  timeouts is abandoned and the next check starts a fresh one.
- A trash runs its soft-delete `UPDATE` before reading `Restrict` references. A purge reads only
  the columns it needs and sends `IN` lists in chunks of 900.
- A nested one-to-many list sorts by a translatable field; expansion, sorting and link checks use
  the collection's declared primary key.
- The admin's tree relation picker loads every page (up to 1,000 rows), can clear its value, and
  resolves the labels of selected items in one batched lookup.

### Fixed

- An update of a soft-deletable collection without a version column does not write a row that is
  already in the trash; it answers not found. On MariaDB with `innodb_snapshot_isolation` on, the
  same race answers a retryable `409`.
- Two simultaneous first external sign-ins no longer fail because one of them lost the account
  create; the loser signs in as the account the winner created.
- A language write locks the language rows inside its transaction before the language invariants
  are checked.
- A file-typed GraphQL field loads the file at the query locale and with its nested selection.
- Replacing the brand logo file refreshes the cached public config.
- Creating a user with an email or name over its declared length answers `400`.
- A storage key and an extension do not accept a trailing line break. An upload declared as
  `image/avif` whose contents are not AVIF is refused.
- The admin's media library reads folder permissions under the server's collection name
  `mediaFolder`; a user without read on folders sees a flat file list.
- The admin form's required check skips fields the user cannot edit and checks required and
  maximum length on every Repeater row. A Repeater row does not send keys whose value is null.
- Admin: an item that fails to load shows the error with a retry, not a blank form; a schema load
  failure is no longer shown as a missing collection; a chunk-load failure does not reload when
  `sessionStorage` is unavailable; a sign-in whose session cookie was not kept shows a message;
  the API base URL is normalised once and the brand logo loads through it.
- Admin: Ctrl/Cmd+B inside an input or the rich-text editor does not toggle the sidebar.
- Admin accessibility: breadcrumbs are links with real addresses; a folder card opens from a named
  button; the upload file input takes keyboard focus; the revision drawer has a description and
  marks the selected revision; password and file URL labels no longer wrap the button beside them.

## 0.39.0 — 2026-12-02

### Changed

- The manual matches the code in the places a review found it did not. No behavior changed.
  - [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment#when-the-database-is-unavailable): on a frozen PostgreSQL
    server a request on a pooled connection waits the command timeout plus the connect timeout
    once when the connection string carries `GSS Encryption Mode=Disable` or `SSL Mode=Disable`,
    and twice otherwise. The chapter named only the first key. Measured with the server's SSL on
    and off; whether the connection uses SSL does not change it.
  - [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment): the nginx template sets `X-Forwarded-Proto` in four places,
    and all four take `$scheme` when the admin nginx faces clients directly. The chapter said two.
  - [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration): the shipped `appsettings.json` has a `Query` section with
    `MaxOffset`, and lists 18 types under `Struo:Files:AllowedContentTypes` where the code
    default is empty. A request on a database that stopped responding waits
    `Database:CommandTimeoutSeconds` plus the driver's margin of Chapter 20, not that key alone.
  - [Chapter 17](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/17-roles-and-permissions): the revision history of an item in the trash also
    needs `canDelete`.
  - [Chapter 19](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/19-admin-customization): `VITE_API_BASE_URL` is read in `apiClient.ts` only.
  - [Chapter 21](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/21-schema-and-upgrades): `migrate:status` lists six migrations on the shipped
    configuration; `CreateBlogSchema` is there when the sample assembly is listed.

## 0.38.0 — 2026-12-01

### Changed

- `POST /api/items/{collection}` answers `500` and stores nothing when the row it wrote cannot be
  read back inside the transaction; it answered `201` with the values built from the request. No
  built-in path leads there. A write interceptor that deletes the row it was handed does. A row an
  interceptor moves to the trash in the transaction is read back and answered as stored.
- The manual is rewritten for readability: all 25 chapters and both READMEs, in both languages,
  use shorter sections, lists and tables. The behavior they describe is the same.

## 0.37.0 — 2026-12-01

### Changed

- The request log line of a `503` that reports an unavailable database or search provider is a
  Warning. It was an Error, written next to the Warning the failure itself writes. An alert on
  Error-level lines no longer counts these; the `503` of `/health/ready` and every other `5xx`
  stay an Error ([Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment#when-the-database-is-unavailable)).
- `/graphql` answers a request no GraphQL handler takes with `404` and one error with `NOT_FOUND`
  in the `errors` shape: a `POST` of a media type the GraphQL server does not read, such as
  `text/plain`, a `GET` without `query`, the schema route while the schema is closed. The `404`
  had no body
  ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql#error-shapes)).
- `POST /api/items/{collection}` answers a field that has no column
  (`[SugarColumn(IsIgnore = true)]`) with what the property itself yields, as a read and an update
  do. It answered with the value sent, which is not stored
  ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections)).
- An upload whose `folderId` is the all-zero GUID lands in the root, as an upload without
  `folderId` does. It was refused with `400` and `Folder '{id}' does not exist.` The read grant on
  `mediaFolder` is still asked first ([Chapter 15](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/15-files-and-media)).
- In the admin UI, the pages the item form shows in place of a form (an unknown collection, an item
  that is not found, an address whose id the collection cannot hold, no permission to create) have a
  page heading. The page for an id the collection cannot hold folds the server's sentence under
  "Details"; it was printed below the page's own sentence.
- The Traditional Chinese interface addresses the reader as 您 throughout and uses full-width
  parentheses.
- In the admin UI, a caller who may create in a collection but not read it stays on the form after
  a save: the form is emptied and a message says the item was created. The save led to the list,
  which told the caller they had no access.
- "Reload latest" on a conflict notice of the item form shows a message that the latest version has
  been loaded.

### Fixed

- `POST /api/items/{collection}` answers the item as the database stores it, and
  `IItemUseCases.CreateAsync` returns the same. The answer carried `createdAt` with more fractional
  digits than a database other than SQLite keeps, so it did not equal the next read (measured on
  PostgreSQL 17, MySQL 8.4, MariaDB 11.8 and SQL Server 2025).
- In the admin UI, a request the database or the search index cannot serve shows a sentence in the
  interface language, with the wait `Retry-After` names. The list, a save and the media library
  showed the server's English sentence, and the sign-in page a general failure with focus left on
  the page body; a failed sign-in leaves focus on its message (measured in Chromium, Firefox and
  WebKit with the database unreachable).
- A JSON field whose text does not parse shows a sentence in the interface language that names the
  field. It showed the parser message of the browser, in English.
- The breadcrumb and the notification region are named in the interface language for assistive
  technology. They were named "breadcrumb" and "Notifications".
- Refreshing a media library that already shows files shows a loading status. Only `aria-busy` was
  set, with nothing to see.
- On a role's form, a failed re-read of the permissions drops the unsaved ticks, and the form's Save
  sends no permissions. The table left the screen while the ticks stayed, and Save sent them
  (measured in Chromium). The failure sentence takes focus and has a Retry button.
- In the media file dialog, focus stays on the conflict notice while "Reload latest" runs and moves
  to the error when it fails, and the notice takes focus as soon as a save meets a conflict. Focus
  was on the page body in each case (measured in Chromium).

## 0.36.0 — 2026-11-30

### Fixed

- On MySQL and MariaDB, the `ISqlSugarClient` of an async flow stays usable after the server ends
  its session during a write outside a transaction. The connection was left broken, and every later
  command of that flow failed with `Cannot Open when State is Broken` (measured on MySQL 8.4 and
  MariaDB 11.8). A request has its own flow, so the next request was not affected; work that keeps
  one flow across many commands, such as a fork's background job, was.
- On the item form, "Reload latest" on a conflict notice (a save conflict, a permissions conflict, a
  refused revert) moves keyboard focus to the page title. The button left the page with its notice,
  and focus ended on the page body (measured in Chromium, Firefox and WebKit).

## 0.35.0 — 2026-11-30

> [!CAUTION]
> **Breaking**
>
> - A `[CmsField]` on a property that is not public (private, protected, internal, or an explicit
>   interface implementation) or on a static property stops the host at start with a
>   `MetadataException` that names the property. Collection classes, translation classes, Repeater
>   child types and their base classes are all checked. A non-public property was not read, so its
>   field silently did not exist; a static property made creating an item throw. Both were measured
>   on SQLite below the HTTP layer. Make it a public instance property, or remove `[CmsField]`
>   ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections)).
> - A fork's own options validation registered with `ValidateOnStart()` runs before the startup
>   migration. A validator that reads the database must not depend on migrated tables.
> - The admin SPA's `DataTablePagination` component requires its `ready` prop. A fork whose own views
>   use the component passes `:ready`: `true` once the total is known, `false` until the first total
>   has arrived. Without it, the type check of `pnpm build` fails.
> - A fork that added its own interface-language catalog adds the `core` namespace to it (the labels
>   of the core collections, fields, relations, options and groups), with the key structure of
>   `en.ts`. Without it, the type check of `pnpm build` and the key-symmetry test both fail
>   ([Chapter 19](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/19-admin-customization#ui-language)).
> - An override of a base class property stops the host at start when the base declaration carries
>   `[SugarColumn]` and the override does not repeat it; the `MetadataException` names the override
>   and the base declaration that carries the attribute. Collection classes, translation classes and
>   many-to-many junction types are checked. The ORM reads only the override's own `[SugarColumn]`,
>   so the two sides disagreed about the column: with `IsNullable = true` on the base the column was
>   `NOT NULL` and a create with `null` failed in the database; with `IsIgnore = true` on the base
>   the ORM created a column the API treated as absent. Repeat `[SugarColumn(...)]` on the override.
>   A property declared again with `new` is not an override ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections)).
> - A `[CmsField]` property of a base class that a derived class overrides without repeating
>   `[CmsField]`, or hides with a `new` member that carries none, stops the host at start.
>   `[CmsField]` is not inherited, so the field silently did not exist and a value sent for it was
>   ignored. Repeat `[CmsField(...)]` on the override or the `new` member; a collection that does
>   not want the field must not inherit the base class that declares it
>   ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections)).
> - A writable `[CmsField]` (one without `ReadOnly = true`) that a write cannot bind stops the host
>   at start. A field of a collection class needs a public setter (`set` or `init`), or a
>   non-public setter with `[JsonInclude]`; a field of a Repeater child type needs a public setter,
>   or a parameter of the same name and type on the type's one public constructor; a field of a
>   translation class needs a setter. Such a field was listed as writable and the value sent for it
>   was not stored; a translation field with no setter made the write throw. Add a public setter, or,
>   outside a translation class, declare `[CmsField(ReadOnly = true)]` when the server computes the
>   value ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections)).
> - A navigation property of a base class that a derived class overrides without repeating
>   `[CmsRelation]`, or hides with a `new` member that carries none, stops the host at start.
>   `[CmsRelation]` is not inherited, so the relation silently did not exist: the schema did not list
>   it, a write did not link it, and a read that named it failed (measured on SQLite below the HTTP
>   layer). Repeat `[CmsRelation(...)]`, `[Navigate(...)]` and `[SugarColumn(IsIgnore = true)]` on the
>   override or the `new` member; a collection that does not want the relation must not inherit the
>   base class that declares it ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)).
> - `[CmsField(ReadOnly = true)]` on a field of a translation class stops the host at start. A
>   `translations` payload wrote the field on create and on update all the same, and only the GraphQL
>   input type left it out (measured on SQLite below the HTTP layer). Remove `ReadOnly = true`, or
>   declare the property on the parent entity when server code owns the value
>   ([Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n)).
> - On create, a `ReadOnly` field of a collection class stores the value the class gives the
>   property: `public string Source { get; set; } = "import";` stores `import`. The value was replaced
>   with `null` whenever the type can hold `null`, and a non-nullable `string` column then failed the
>   create in the database (measured on SQLite below the HTTP layer). A value a write interceptor sets
>   still wins. An interceptor that tests such a field for `null` to decide whether to fill it sees
>   the initial value: test for that value, or remove the initializer
>   ([Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types)).
> - A property with `[CmsField(ReadOnly = true)]` that is also the foreign key of a many-to-one
>   relation is not changed by an update or a revert, and the GraphQL create and update inputs do not
>   list the key. An
>   update body that named the key cleared a nullable foreign key to `NULL` and wrote the value sent
>   into one that cannot be `null`; a revert to an earlier revision cleared a nullable foreign key to
>   `NULL` too (measured on SQLite below the HTTP layer). Remove `ReadOnly = true` when clients are
>   meant to set the key; set it in a write interceptor when the server owns the value
>   ([Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types)). The same holds for a relation whose foreign key is an audit
>   field such as `CreatedBy`: an update and a revert cleared it to `NULL`. Both kinds of relation
>   are reported as not editable in the schema, so the admin relation picker is disabled
>   ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)).
> - `[CmsField(ReadOnly = true)]` on a Repeater sub-field that a request body can still set stops the
>   host at start: one with a public setter (`set` or `init`), a matching constructor parameter, or
>   `[JsonInclude]`. A REST create and update stored the value sent for it, while the GraphQL item
>   input left the sub-field out (measured on SQLite below the HTTP layer). Remove `ReadOnly = true`,
>   or make the property get-only when the type computes the value
>   ([Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types)).
> - A junction collection whose key is `ReadOnly`, an audit field or a soft-delete column stops the
>   host at start. Such a key passed the startup check when a many-to-one relation of the junction
>   named it, although a request body never sets it. Use properties a body can set as the two keys,
>   declared as writable `[CmsField]`s ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)).
> - A `[CmsField]` on `DeletedAt` or `DeletedBy` of a soft-deletable class stops the host at start:
>   the delete and restore operations own those columns. Remove `[CmsField]`
>   ([Chapter 9](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/09-revisions-and-trash)).
> - A create or an update that names a link needs a read grant on the collection the link points at:
>   a many-to-many relation (an empty `[]` included), a many-to-one foreign key (`null` included),
>   either key of a junction row, a `File`, `Image` or `Files` field (inside `translations` too), and
>   `folderId` on an upload. Without it the write is refused with `403` and
>   `Read not permitted on '{target}'.`, before any id is looked at. A link write needed the write
>   grant only, so a caller could link and unlink rows of a collection they could not read. On update,
>   a file field, a junction key or a foreign key that is also a declared field and not `Hidden`,
>   sent with the value it already holds, is let through; a key the server does not write (a
>   `ReadOnly` or system field, a soft-delete column) is not checked. A revert
>   leaves out the links the caller could not write and applies the rest; the admin's confirmation
>   lists the fields that are left out. Give read on the target to a
>   role that writes such links; assigning roles to a user needs read on `role`
>   ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations#what-a-link-write-requires)).
> - A many-to-one foreign key, a junction key or a file id that names no row, or a row in the trash,
>   is refused with `400` `BAD_USER_INPUT`: `The id in '{key}' does not exist in '{target}'.` Such an
>   id was stored. On update only an id the stored value does not already hold is checked, and a
>   revert is not checked. An all-zero GUID in a GUID key, an empty string in a string key and `0` in
>   a number key that cannot hold `null` mean "no link" and are not checked. A client that writes the
>   id of a row it creates afterwards creates that row first
>   ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations#what-a-link-write-requires)).
> - `GET /api/items/{collection}/{id}/revisions/{n}` and the GraphQL revision query show no more links
>   than an item read shows the caller: a many-to-many relation, and a many-to-one foreign key that is
>   not a declared field, are left out when the caller cannot read the target, and a payload-carrying
>   relation is reduced to ids when the caller cannot read the junction collection. The snapshot was
>   returned whole. Give read on the target to a role that reviews revisions
>   ([Chapter 9](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/09-revisions-and-trash)).
> - A foreign key whose field is `[CmsField(Hidden = true)]` cannot be named by a reader: `filter`,
>   `sort`, `fields`, `facets` and `aggregate` answer `400` `Unknown field '{key}' on collection
>   '{collection}'.`, and the GraphQL create, update and filter inputs do not list it. It was accepted
>   everywhere, unlike a hidden field that is not a key (measured on SQLite through the HTTP
>   pipeline). A collection whose only GraphQL input was such a key does not start. Query through the
>   relation (`filter[relation.field]`, `facets=relation`), or remove `Hidden = true`
>   ([Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types)).
> - A one-to-many relation whose child key field is `Hidden = true` stops the host at start unless
>   the child collection declares a many-to-one relation back to the parent on that key: the admin
>   list of the relation cannot filter by a hidden key. Declare the relation on the child, or remove
>   `Hidden = true` ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)).
> - A junction collection key whose field is `Hidden = true` stops the host at start. The GraphQL
>   inputs did not list such a key, and a row created through GraphQL stored an empty key (measured
>   on SQLite). Remove `Hidden = true` from the key; the collection-level `Hidden` takes the junction
>   out of the sidebar ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)).
> - A `File` or `Image` field that is also the key of a relation stops the host at start with a
>   `MetadataException` that names the relation and the key. A relation named like the field without
>   its `Id` suffix already stopped the host, with the GraphQL library's
>   `The following field ... is declared multiple times`; under another name, or with `Hidden = true`
>   on the field, the host started (measured on SQLite). Remove the relation, since the field already
>   resolves to the file, or give the key a non-file interface ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)).
> - The response of `POST`, `PUT`, `restore` and `revert` on `api/items/{collection}` carries the
>   item only for a caller who can read the collection. A caller with the write grant (the delete
>   grant for a restore) and no read grant gets `{ id, version }`, or `{ id }` on a collection with
>   no `version`; the status code and the `Location` header are unchanged. Each of those writes
>   answered the item's own fields, an update with an empty body included, so the write grant alone
>   read any item of the collection. The GraphQL mutations `create<X>`, `update<X>`, `restore<X>`
>   and `revert<X>` answer that caller `id` and `version`, and `null` for every other field, with no
>   `errors`; they answered the item's scalar fields. A client that reads fields from the response of
>   a write needs the read grant ([Chapter 13](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/13-rest-endpoints),
>   [Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql)).
> - A request the database cannot serve answers `503` with the code `DATABASE_UNAVAILABLE`, the
>   message `The database is temporarily unavailable.` and a `Retry-After` header, on REST and on
>   `/graphql`. These requests answered `500` with `INTERNAL_SERVER_ERROR`. It covers a connection
>   that cannot be opened, a connection lost while a command runs, and an error the driver marks as
>   transient, which on PostgreSQL includes the command timeout. On MySQL, MariaDB and SQL Server a
>   command that reaches the command timeout still answers `500`. An alert that counts `500` no
>   longer sees the others, so count `503` as well. A client that retries on `503` should wait for
>   `Retry-After`, and a write that answered `503` may have been applied
>   ([Chapter 12](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/12-rest-conventions),
>   [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment#when-the-database-is-unavailable)).
> - The constructor of `StruoExceptionHandler` takes an `IOptions<DatabaseOptions>`. A fork that
>   constructs the handler itself passes it; the container registration needs no change.

### Added

- `CollectionMetadata.ServerOwnedKeyNames()`: the names a request body never sets, which are the
  system and `ReadOnly` fields, and `deletedAt` and `deletedBy` on a soft-deletable collection.
- `IM2MDescriptorSource.JunctionKeyLinks(junctionCollection)` and the record `JunctionKeyLink`: the
  two keys of a junction collection and the collection each one points at. The interface member has
  a default implementation that returns no keys.
- `RelationTargetReadGuard` (`Require`, `ReadDenied`), the read check a link write goes through
  ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations#what-a-link-write-requires)), and the constant
  `FileCollection.FolderName`.
- `CollectionMetadata.OffersForeignKey(relation)`: whether a reader may name the foreign key of a
  many-to-one relation, which is not the case when a `Hidden = true` field carries that name.
- `WriteResponse.ForCaller` (`Struo.Application.Query`) narrows the result of an item write to the
  id and the version for a caller who cannot read the collection; `WriteResponse.Identity` is that
  narrowed form on its own. A fork's own controller that returns the result of an `IItemUseCases`
  write passes it through `ForCaller`.
- `Database:CommandTimeoutSeconds` (default `300`, 1 to 86400), how long one database command may
  run, and `Database:UnavailableRetryAfterSeconds` (default `5`, 1 to 3600), the `Retry-After` of
  a `503` `DATABASE_UNAVAILABLE` response. A value outside the range fails startup
  ([Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration)).
- `DatabaseUnavailableException`, `DatabaseUnavailable.IsMatch(exception)`,
  `ErrorCodes.DatabaseUnavailable`, `DomainErrorMap.DatabaseUnavailableMessage` and
  `DomainErrorMap.IsDatabaseUnavailable(exception)`.

### Changed

- A request to `/graphql` that fails on the server before it reaches the GraphQL server (for
  example, the credential store cannot be reached during authentication) answers HTTP `500` in the
  GraphQL `errors` shape, with `INTERNAL_SERVER_ERROR` and the masked message; it answered in the
  REST error envelope. The status, code, message and the error-level log entry are unchanged
  ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql#error-shapes)).
- A related list in a form shows no range before its first total arrives; when the parent item
  changes, the list is cleared and loaded again.
- With the admin UI in `zh-TW`, the names of the seven core collections (`file`, `language`,
  `mediaFolder`, `permission`, `role`, `user`, `userRole`), the labels of their fields and
  relations, the options of `file.status` and the `System` group name are shown in Chinese, and so
  are the four audit fields of every collection; they were always shown in the English the server
  sends. A label the fork changed and the other labels of the fork's own collections are shown as
  the server sends them. API responses are unchanged
  ([Chapter 19](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/19-admin-customization#ui-language)).
- The item form shows a relation or file field whose target the signed-in user cannot read as a
  disabled input with a note, and leaves it out of what it saves.
- A field name declared twice in one GraphQL type of a collection stops the host at start with a
  `MetadataException` that names the collection, the type, the field and both declarations. The
  host stopped with the GraphQL library's `The following field ... is declared multiple times`
  ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql)).
- The admin list of a one-to-many relation filters through the child collection's many-to-one
  relation back to the parent when it declares one, and by the child key otherwise.

### Fixed

- `deletedAt` and `deletedBy` of a soft-deletable collection are never set from a request body. A
  collection that declared a many-to-one relation on `DeletedBy` let a create or an update store
  the value sent for it (measured on SQLite through the HTTP pipeline). Such a relation is reported
  as not editable, and the GraphQL inputs do not list the key
  ([Chapter 9](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/09-revisions-and-trash)).
- A many-to-one foreign key that also carries a writable `[CmsField]` without `Hidden = true` is
  listed once in the GraphQL create, update and filter inputs, with the type the field gives it. The
  key was declared twice and the host failed to start with
  `The following field ... is declared multiple times`; measured for `Guid?`, `int?`, `long?` and
  `string?` keys ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)).
- With `Database:MigrateOnStartup` set to `true` and an invalid value in a setting bound with
  `ValidateOnStart`, the host fails to start before it connects to the database and applies no
  migration. It applied the migrations first and then failed on that value; measured for
  `RateLimiting:Login:PermitLimit`, `RateLimiting:LoginConcurrency:PermitLimit`, `Query:MaxLimit`
  and `Api:MaxJsonBodyBytes` ([Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration)).
- A cookie-authenticated `POST /graphql` without the `X-Struo-CSRF` header is answered in the
  GraphQL `errors` shape:
  `{"errors":[{"message":…,"extensions":{"code":"FORBIDDEN","traceId":…}}]}`.
  It was answered in the REST error envelope. The status `403`, the code and the message are
  unchanged ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql#error-shapes)).
- On the role form, the reason a disabled Delete button is disabled is shown as a note on the page,
  and the button points at it with `aria-describedby`. The reason was only in the button's `title`,
  and a disabled button receives no pointer events, so it never showed.
- A permissions save that meets a role someone else has changed (`409`): when the form has no
  unsaved edits, the form takes the latest content and a notice about the permissions is shown,
  which goes away once the permissions are saved or reloaded. The notice shown was "This item was
  changed by someone else", and it stayed after the permissions were saved. A form with unsaved
  edits keeps the item's conflict notice.
- When a save meets a conflict, the conflict notice takes keyboard focus (item form, permissions,
  revert, media file dialog). On the item form and in the media file dialog, focus was left on the
  page body.
- When the item id in the address is not a valid id, the form page shows a sentence that says so,
  the server's message and a button back to the list. It showed the "Edit" header and the server's
  sentence. The collection-not-found and item-not-found pages each have a button back as well.
- The token section of the user form and its messages say "API access token" throughout, as the
  password section does ([Chapter 16](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/16-authentication)).
- While the media library loads, its results are marked `aria-busy`, and the first load shows a
  loading text.
- A media thumbnail that has the file name next to it has an empty alternative text, so the name is
  not repeated.
- Sentences of the Traditional Chinese interface use full-width punctuation throughout (40 strings).
- When a revert is refused because the item changed (`VERSION_CONFLICT`), keyboard focus stays on
  the notice the form shows. Focus reached the notice and then, as the confirmation dialog and the
  revision drawer finished closing, ended on the page body (measured in Chromium, Firefox and
  WebKit).

## 0.34.0 — 2026-11-25

> [!CAUTION]
> **Breaking**
>
> - The scanner stops the host at start, with a `MetadataException` that names the relation and what
>   to declare, for relation declarations that started the host and then failed, were ignored or
>   damaged data; each was measured on SQLite below the HTTP layer, so the HTTP answers were not
>   observed ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)):
>   - `[CmsRelation]` on a property with no `[Navigate]`, or on a property that is static or not
>     public: the relation was not served, and expanding or filtering by its name answered "Unknown
>     relation". Add the `[Navigate]`, make it a public instance property, or remove `[CmsRelation]`.
>   - A key in `[Navigate]` that names a property with `[SugarColumn(IsIgnore = true)]`: the
>     expansion read back `null` or nothing, and filters, link writes and purges failed with "no such
>     column". Name a property that is stored in a column.
>   - A one-to-many child key written in another letter case than the property. This spelling
>     worked; key names are case-sensitive in every position. Write the key as the property is
>     spelled, with `nameof`.
>   - A many-to-many whose parent key and target key are the same junction property: links stored
>     the wrong ids, the expansion was empty and a purge of the owner left junction rows. Give the
>     junction one key property per side.
>   - `SortField` on a relation that is not a many-to-many, where it had no effect, or naming no
>     property of the junction type, a property in another letter case or one with `IsIgnore`, where
>     the order of the links was ignored. Remove it, or name a junction property stored in a column.
>   - `SortField` naming a junction key or the junction's primary key: with integer keys the
>     position overwrote the key, so links pointed at other rows and were not removed with their
>     owner; with `Guid` keys every link write threw. Give the junction a property of its own for
>     the order.
>   - `SortField` naming a property with no setter, or of a type other than `short`, `ushort`, `int`,
>     `uint`, `long`, `ulong`, `float`, `double`, `decimal` or `string`: a `DateTime`, `Guid`, enum
>     or `char` property, and one with no setter, failed on the first link write; a `bool` lost the
>     order; a `byte` or `sbyte` overflowed past 256 or 128 links. Give the property a setter and one
>     of those types.
>   - `OnDelete = Cascade` or `SetNull` on a one-to-many or many-to-many relation: it had no effect.
>     Remove it.
>   - A relation whose property is typed with a class that only has the name of a collection, when
>     the key does not have the type of that collection's primary key, or, for a one-to-many, when
>     the collection's class does not declare the child key: expansion, sorting, link writes and
>     purges threw, or filters matched nothing. With a key of the collection's type the declaration
>     passes, whatever the class of that name declares.

### Changed

- A `/graphql` request whose body read fails without a client-error status from the server, a
  cancellation aside, answers `500` in the GraphQL `errors` shape, with `INTERNAL_SERVER_ERROR` and
  the masked message. It answered `500` in the REST envelope
  ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql#error-shapes)).

## 0.33.0 — 2026-11-24

> [!CAUTION]
> **Breaking**
>
> - The scanner stops the host at start, with a `MetadataException` that names the class or the
>   relation and what to declare, for three declarations that started the host and failed later;
>   each was measured on SQLite below the HTTP layer, so the HTTP answers were not observed
>   ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections), [Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)):
>   - A collection that does not have exactly one property marked
>     `[SugarColumn(IsPrimaryKey = true)]`. With no marked property and no `Id`, creating, reading
>     and updating an item threw `NullReferenceException`. With an `Id` that is not marked, including
>     an override of a marked `Id` that leaves the attribute out, or with two marked properties, items
>     were created and every read, update and delete by id threw. Mark exactly one property.
>   - A many-to-many whose parent key or target key in `[Navigate]` is written in another letter case
>     than the property of the junction type, or, when the junction is not a collection, names no
>     property of it: writing a link through the relation threw. Write the key as the property is
>     spelled, with `nameof`.
>   - A many-to-one or one-to-one whose foreign key in `[Navigate]` is written in another letter case
>     than the property: reads, writes and filters worked, and the purge of the target under
>     `SetNull` threw `InvalidOperationException`. Write the key as the property is spelled.

### Fixed

- `GET /graphql` with a `variables` or `extensions` query parameter that is not JSON, or is JSON
  of a kind the server does not take, answers `400` with `BAD_USER_INPUT` and writes no error-level
  log entry. It answered `400` with `INTERNAL_SERVER_ERROR` for a value that is not JSON, and
  `500` (`200` under `Accept: application/json`) with no code for a string, a number or a Boolean;
  both wrote an error-level log entry. A `variables` array whose elements are not objects or `null`
  is refused the same way; it answered `INTERNAL_SERVER_ERROR` when the query used a variable and
  was executed when the query used none ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql#error-shapes)).
- A `POST /graphql` body with a declared length that the server cannot read answers with
  `BAD_USER_INPUT` and the message `The request body could not be read.`, as a body without a
  declared length does: `408` when the client stops sending and the read times out. It answered
  `400` with `INTERNAL_SERVER_ERROR` and wrote an error-level log entry
  ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql#error-shapes)).
- A `multipart/form-data` request to `/graphql` answers `415` with `BAD_USER_INPUT` and a message
  that points at the upload endpoint. It answered `400` with the GraphQL server's code `HC0077`
  without a `GraphQL-Preflight` header; with the header, a request with no boundary or a truncated
  body answered `400` with `INTERNAL_SERVER_ERROR` and a well-formed one answered `500`
  ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql#error-shapes)).
- A REST request body the server cannot read answers `408` when the read times out and `400` when
  the body arrives broken, such as a chunk with a bad size, with `BAD_USER_INPUT` and the message
  `The request body could not be read.`, and one warning-level log entry. Both answered `500` and
  wrote an error-level log entry ([Chapter 12](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/12-rest-conventions#json-body-size)).

## 0.32.0 — 2026-11-24

> [!CAUTION]
> **Breaking**
>
> - The scanner stops the host at start, with a `MetadataException` that names "Class.Property", the
>   property type and the declared type, when an explicit `ColumnDataType` puts a `decimal` on a
>   binary floating-point type, a `decimal` on `decimal`, `numeric`, `dec` or `fixed` with no
>   precision, or a `bool` on a string type; each combination used to start the host and then return
>   rounded values or fail on read
>   ([Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types#column-types-that-contradict-the-property) has the table):
>   - A `decimal` or `decimal?` with `real`, `float`, `float4`, `float8`, `double` or
>     `double precision`, with or without a length or precision such as `float(53)`. The column
>     rounds the value. Measured on PostgreSQL 17, SQL Server 2022, MySQL 8.4 and MariaDB 11.8: a
>     single-precision type (`real` on PostgreSQL and SQL Server, `float` on MySQL and MariaDB)
>     returned 12345.6789 as 12345.68 or 12345.7, a double-precision type returned
>     12345678901234.5678 as 12345678901234.6, and filter counts, facet buckets and sums on the
>     column were wrong. `real`, `float` and `double` followed by `unsigned` or `zerofill` are
>     rejected too: on MySQL and MariaDB `float unsigned`, `float zerofill`, `double unsigned` and
>     `real unsigned` returned the same rounded values. Use `decimal(18,4)` or another
>     decimal type with an explicit scale, or remove `ColumnDataType`; a table that exists needs a
>     migration when the column type changes.
>   - A `decimal` or `decimal?` with `decimal`, `numeric`, `dec` or `fixed` and no precision or scale,
>     also with `unsigned` or `zerofill` after it. The column has scale 0: MySQL and MariaDB create
>     `decimal(10,0)`, and SQL Server creates a type of scale 0 for `numeric` and `dec`, so 12345.6789
>     was read back as 12346. A name with a precision, such as `decimal(18,4)`, passes. Write the
>     precision and scale, or remove `ColumnDataType`; a table that exists needs a migration when the
>     column type changes.
>   - A `bool` or `bool?` with `varchar`, `nvarchar`, `char`, `nchar`, `character`,
>     `character varying`, `bpchar`, `text`, `ntext`, `tinytext`, `mediumtext` or `longtext`. The
>     value was stored as `0` or `1` (`false` or `true` on PostgreSQL); where the database accepted
>     the write, reading the row and a facet over the column then failed on SQLite, PostgreSQL, SQL
>     Server, MySQL and MariaDB, and on PostgreSQL a filter failed too. Use `boolean` (PostgreSQL,
>     MySQL, MariaDB) or `bit` (SQL Server), or remove `ColumnDataType`; a table that exists needs a
>     migration when the column type changes.
>   - Every other pair passes, including `decimal(18,4)` and `numeric(18,4)` on a `decimal`;
>     `bit`, `boolean`, `tinyint` and the integer types on a `bool`; the array types such as
>     `float4[]` and `text[]`; and a `double` or `float` property on a floating-point column.
> - The scanner stops the host at start, with a `MetadataException` that names "Class.Property", when
>   a `[CmsField]` with `Searchable = true` or `Sortable = true` sits on a property with
>   `[SugarColumn(IsIgnore = true)]`. Such a property has no column; the host used to start, and a
>   request that filtered or sorted by it answered `500`. Remove `Searchable` or `Sortable` from the
>   property, or remove `IsIgnore` so it is stored in a column; a table that exists needs a migration
>   when a column is added ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections)).
> - The scanner stops the host at start, with a `MetadataException`, when the key of a `[CmsRelation]`
>   has a type other than the primary key it points at, each compared without `?`, so `int` against
>   `long` is refused too; the message names the relation as "Class.Property", the key and the
>   primary key each with its class and type, and the type to declare
>   ([Chapter 8](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/08-relations)). The keys are the many-to-one foreign key, the one-to-many child
>   key, and the parent key and the target key of a many-to-many junction. Declare the key with the
>   type of the primary key (`long` or `long?` for a `long` primary key); a table that exists needs a
>   migration when the column type changes. These pairings started the host and went wrong later;
>   each was measured on SQLite below the HTTP layer, so the HTTP answers were not observed:
>   - Many-to-one, `int?` key against a `long` primary key: the `deep` expansion of the relation
>     returned `null`. Writing the key, filtering on it or on a field of the target, and purging the
>     target under Restrict, SetNull and Cascade behaved as declared.
>   - Many-to-one, `string` key against a `Guid` primary key: the `deep` expansion and every purge of
>     the target threw `InvalidOperationException`; writing the key and filtering worked.
>   - Many-to-one, `Guid` key against a `long` primary key: the `deep` expansion and every purge of
>     the target threw `InvalidOperationException`, and a filter on a field of the target matched no
>     row.
>   - One-to-many, `int?` child key against a `long` primary key: the `deep` expansion returned an
>     empty list for a parent that had a child.
>   - Many-to-many, junction key of type `int` against a `long` primary key, on the parent side or
>     the target side: the link was stored, and the `deep` expansion returned an empty list.
>   - Many-to-many, junction parent key of type `string` against a `Guid` primary key: the write of a
>     link threw `InvalidOperationException`.

### Added

- `GraphQl:MaxFieldCycleDepth` sets how many times one field (a type and a field name) may appear
  along one path of an operation; the default is `3`, the value the GraphQL server applied before,
  and a value below `1` or above `65535` stops the host at start, with the key in the message
  ([Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration), [Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql)).
- `migrate` and a `Database:MigrateOnStartup` start say whether the run that applied the core seed
  created the bootstrap admin. `migrate` prints one more line after the `Applied` lines: the admin's
  email, or that `Auth:BootstrapAdmin:Email` is not set and which directory the configuration files
  were read from. The start writes the same text to the log, at `Information` when the admin was
  created and at `Warning` when it was not. Exit codes are unchanged, and
  `--contentRoot <directory>` reads the configuration files from another directory
  ([Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment)).
- `FieldMetadata.Ignored` is `true` for a `[CmsField]` on a property with
  `[SugarColumn(IsIgnore = true)]`, and `GET /api/schema` lists it as `ignored` on every field
  ([Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections)).
- New public members: `GraphQlOptions.MaxFieldCycleDepth`, `FieldMetadata.Ignored`,
  `CoreSeedData.ContentRootPath`.

### Changed

- A disabled control in the admin (an input, textarea, select, checkbox, switch, radio button,
  number field, or a button) shows the default cursor, where some of them showed the `not-allowed`
  cursor. Greying and the rest of the disabled styling are unchanged.

### Fixed

- In 0.31.0, a `POST` whose JSON body the server cannot read as a GraphQL request (for example an
  empty `query`, no `query` at all, a body that is not JSON, a `query`, `operationName` or
  `extensions` of the wrong type, or `variables` that is a number or a string) was answered with
  `400` and the error
  `An internal error occurred.`, code `INTERNAL_SERVER_ERROR`, and the API wrote an error-level log
  entry for it. The status is the same `400`, and the error now has the code `BAD_USER_INPUT` and
  the GraphQL server's own message, such as `Request must contain either a query or a document id.`,
  with no `data` key; nothing is logged at error level ([Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql)).
- In 0.31.0, an upload whose request body timed out while the server read the multipart form was
  answered with `500` `INTERNAL_SERVER_ERROR`. It is `408` with `BAD_USER_INPUT` and the message
  `The request body could not be read.`, and the server logs a warning
  ([Chapter 15](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/15-files-and-media)).
- In 0.31.0, filtering, sorting, faceting or aggregating by a `[CmsField]` on a property with
  `[SugarColumn(IsIgnore = true)]`, or ending a relation path in one, answered `500`
  `INTERNAL_SERVER_ERROR`, and the same filter in GraphQL answered `INTERNAL_SERVER_ERROR`. REST now
  answers `400` with the message of an unknown field, and the GraphQL filter input type has no
  entry for the field, so the request is rejected before it runs and the answer has no `data` key;
  `fields=` selects it ([Chapter 10](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/10-query-basics)).

## 0.31.0 — 2026-11-23

> [!CAUTION]
> **Breaking**
>
> - GraphQL reads and writes go through `IItemUseCases`, the interface REST uses, so a replacement
>   registered for it serves both. The GraphQL data source class is renamed from
>   `ItemServiceGraphQlDataSource` to `ItemUseCasesGraphQlDataSource`; a fork that registers it by the
>   old name renames the registration to `ItemUseCasesGraphQlDataSource`.
> - `IItemUseCases.QueryAsync` and `GetAsync` require delete permission when called with
>   `DeletedFilter.Only` or `With`, where they used to check read permission only and left the delete
>   check to the REST controller and the GraphQL resolver. A fork's own implementation of the interface
>   must call `DeletedAccessGuard.EnsureCanViewDeleted` for those two values. REST and GraphQL responses
>   are unchanged.
> - `UserCredential` and `ExternalUserMatch` take a required `Email` parameter, the email stored on the
>   database row. A fork that implements `IUserCredentialStore` or `IExternalUserStore`, or builds
>   either type itself, supplies it; `FindByEmailAsync` still returns the row the database found.
>   `ExternalLoginFailure` gains `AccountMismatch`, which a fork that switches over it must handle.
> - The eight numeric keys of `RateLimiting:Login`, `RateLimiting:LoginAccount`,
>   `RateLimiting:LoginConcurrency` and `RateLimiting:Password` are validated at start whatever
>   `Enabled` says; a value out of range stops the host, with the full key and the allowed range in the
>   message (ranges in [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration)). Such values used to let the host start. While
>   `Enabled` was true, an invalid value of `Login` or `LoginConcurrency` made every login request answer
>   `500`, and one of `Password` did the same to every password-change request; nothing was limited
>   while `Enabled=false`. A `LoginAccount` `PermitLimit` of `0` or below let the first attempt of a
>   window through and answered `429` to the rest on the in-memory and distributed-cache throttle, and
>   answered `429` to every attempt on the Redis throttle; a `WindowSeconds` of `0` or below never
>   locked. A fork that sets such a value changes it to one in range; no value means "no limit", so a
>   limiter is switched off with `Enabled=false`.
> - On MySQL, MariaDB and SQL Server, an account whose stored email differs from the address the user
>   types, or the address the OIDC provider sends, by something the collation folds but trimming and
>   lowercasing do not (accents, full-width forms, invisible characters) can no longer sign in: password
>   login answers as for an unknown account, and external login is refused with
>   `external_login_AccountMismatch`. Check for such rows before upgrading and correct the stored email.
> - The OIDC remote sign-out endpoint `/signout-oidc-{id}` is removed, and so is
>   `OidcProviderOptions.RemoteSignOutPathFor`; a fork that references the method deletes the reference.
>   The API answers `404` on that path and leaves the session alone. A front-channel logout URL
>   registered with the provider is removed there. `signin-oidc-{id}` and `signout-callback-oidc-{id}`
>   are unchanged. The admin image's nginx template and the Vite dev proxy no longer forward paths that
>   start with `/signout-oidc`; a rule for them in your own reverse proxy can go.
> - The scanner accepts two `[Navigate]` forms on a `[CmsRelation]` property, `(NavigateType, foreignKey)`
>   for many-to-one and one-to-many and `(junctionType, parentKey, targetKey)` for many-to-many, and
>   stops the host at start on any other, naming the entity class and the property. The others are a
>   second key after `NavigateType`, a `whereSql` or `mappingSql` argument (even `null`), the two class
>   keys of a many-to-many, a `NavigateType` other than `OneToOne` or `ManyToOne` on a single-entity
>   property and `OneToMany` on a list property, a junction form on a single-entity property, a null,
>   empty or blank key or junction type, and a subclass of `Navigate`. They used to start, with the
>   scanner reading only the first key and the query layer treating it as pointing at the target's
>   primary key: `deep` expansion and deleting the target answered `500`, a one-to-many `(Id, ParentId)`
>   expanded to an empty array, a filter on the relation answered `500` or matched nothing, and a
>   `whereSql` condition was ignored. A fork that declares one rewrites it to a supported form; a
>   relation to a non-primary-key column is not supported. A `[Navigate]` without `[CmsRelation]` is not
>   a relation and never stops the host for its shape; a many-to-many one is read only for its junction
>   type, as before.
> - A `string` field with no `MaxLength` is limited to the width of its column: 255, or the
>   `Length` of its `[SugarColumn]`, also when that sets a `ColumnDataType` (a long-text interface
>   needs the explicit `ColumnDataType` for its `Length` to count, and an interface stored as JSON
>   ignores `Length`). A column that states no length has no limit: multi-value interfaces,
>   `[ColumnShape]`, `IsJson = true`, LongText interfaces with no `ColumnDataType`, an explicit
>   `ColumnDataType` with no `Length`; a length written inside the type string, as in
>   `varchar(500)`, is not read, so such a field needs `Length`, or `MaxLength` on the field.
>   `Hidden`, `Time` and a `Uuid` declared on a `string` had no limit, so a value over 255
>   characters was stored on SQLite and answered `500` on PostgreSQL, MySQL and SQL Server; it is
>   now a `400`, `Field '{name}' exceeds maximum length 255.` A fork whose migration made such a
>   column wider than 255 declares `[SugarColumn(Length = n)]` on the property, and the default
>   `MaxLength` follows it; setting only `[CmsField(MaxLength = n)]` stops the host at start, see
>   the next entry. No core field is affected and `schema/core-collections.json` is unchanged.
> - An explicit `[CmsField(MaxLength = n)]` wider than the column width the property declares stops
>   the host at start with a `MetadataException` naming the entity class and the property, the
>   declared `MaxLength` and the column width. The width is 255, the `Length` of the `[SugarColumn]`,
>   or the `Length` beside a `ColumnDataType` (not on an interface stored as JSON); a `MaxLength`
>   equal to it starts as before, and a column that states no length is not checked. Fields of
>   collection entities, translation entities and junction payloads are covered; a `Repeater`
>   sub-field lives inside a JSON value, has no column of its own, and is not checked, and neither
>   is a property with `[SugarColumn(IsIgnore = true)]`. Such a field used to start: a value over
>   the column width passed write validation and answered `500` on PostgreSQL, MySQL and SQL
>   Server, and was stored on SQLite. A fork that declares one lowers `MaxLength`, or widens the
>   column with `[SugarColumn(Length = n)]` or `[ColumnShape(ColumnShape.LongText)]`; only when the
>   declaration is widened and the table already exists with the narrower column does it also need
>   a migration that widens the column, and lowering `MaxLength`, or adding the matching
>   `[SugarColumn(Length = n)]` to a column that is already that wide, needs none. The comparison
>   uses the width declared on the property, not the width of the database column. Neither a core
>   field nor the Blog sample is affected.
> - The query DSL and the metadata scan are stricter about what a request or a declaration may
>   hold, so each case below answers `400`, stops the host at start, or compares differently, and a
>   client, a fork or a stored query changes what the case names ([Chapter 10](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/10-query-basics)
>   lists the operators each field takes):
>   - `_contains`, `_starts_with` and `_ends_with` on a field that is not text answer `400` in REST,
>     `POST /query` and GraphQL, date-time fields included. A text field is a `string` property; a
>     field stored as JSON (a multi-value interface, or a structured type on `Hidden`) keeps them and
>     matches its stored text. They used to answer `200` with a match on the column's text form that
>     differed per backend, and `500` on PostgreSQL. The admin list offers "contains" on text
>     interfaces only, so it also leaves it out for `Select`, `Radio` and `Password` fields, which the
>     API accepts it on when the property is a `string`. Send `_eq` or a range instead (`_gte` with
>     `_lt`; to match a date, `_gte` the day and `_lt` the next).
>   - `_eq` with the text `null` or `[null]` on a `string` property or a field stored as JSON compares
>     the column with that text. It used to test for NULL (`null`), or to count the rows holding the
>     text and return none (`[null]`). A client that relied on `_eq=null` to find NULL rows sends
>     `_null` or `_nnull`.
>   - `_eq` with the text `null` or `[null]` on a `DateOnly`, `TimeOnly` or `TimeSpan` column answers
>     `400` and points to `_null` or `_nnull`, because the ORM reads exactly those two texts as a null
>     test; every other value is unchanged. The two words used to test for NULL or to return no row. A
>     client that relied on them sends `_null` or `_nnull`.
>   - The value of `_contains`, `_starts_with` and `_ends_with`, and the term of `search=` when the
>     database runs it, is matched as plain text on SQLite, PostgreSQL, MySQL, MariaDB and SQL Server:
>     `%`, `_`, `[` and a backslash in it stand for themselves ([Chapter 10](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/10-query-basics)).
>     They used to be read as pattern characters: `%` and `_` were wildcards on all five, `[` opened a
>     character class on SQL Server, and a backslash escaped the next character on PostgreSQL, MySQL
>     and MariaDB. Upper and lower case compare as before, and no operator reads a pattern. A client
>     that relied on `%` or `_` (or `[ab]` on SQL Server) matching more than itself sends the fixed
>     part of the text with `_starts_with` or `_ends_with`, lists the exact values with `_in`, or
>     filters on another field.
>   - A JSON `null` as the value of any operator but `_null` and `_nnull` answers `400` and says to
>     use those two. It used to compare the column with `NULL`, with `0`, `false` or the earliest
>     date, or answer `500` for a `Guid`; GraphQL still skips an operator whose value is `null`. A
>     client that sends `null` sends `_null` or `_nnull`.
>   - A JSON object as a value, alone or inside a list, and a list given to an operator other than
>     `_in`, `_nin`, `_null` and `_nnull` answer `400`. The object used to be compared as its raw JSON
>     text, and a text field joined the list with commas; a query string is unchanged, since it
>     carries strings and `_in`/`_nin` read a comma list. A client sends a string, a number or a
>     boolean, and a list only to `_in` or `_nin`.
>   - A `POST /query` body whose `filter` or `deep` is not an object (nor each relation inside
>     `deep`), or whose `sort` or `fields` is not an array of strings, answers `400` and names the
>     key, also inside a `deep` relation; `null` for a key means the key is not given. Such a key used
>     to be ignored, so the caller got every row. A caller that sent one fixes the body so the key has
>     its kind, or leaves the key out.
>   - A `POST /query` body key the parser does not read, at the top level or inside a `deep` relation
>     entry, answers `400` that names the key and lists the accepted ones (`fields`, `filter`, `sort`,
>     `limit`, `offset`, `search`, `deep`, `facets`, `aggregate` in the body; the same without
>     `search`, `facets` and `aggregate` in a relation entry); a key that is not valid text gets the
>     not-valid-text answer instead. Such a key, a misspelled `filter` for one, used to be ignored, so
>     the caller got every row. A caller that sent one corrects or removes the key.
>   - `Searchable = true` on a field whose column is not text (a number, boolean, `Guid`, enum or
>     date-time property), or on a Repeater sub-field, stops the host at start with a
>     `MetadataException` that names the property. It used to start: every `search=` request on that
>     collection answered `500` on PostgreSQL in the first case, and the flag did nothing in the
>     second. No core or Blog field is affected. A fork removes `Searchable` from that field, or makes
>     the property a `string`.
>   - `Searchable = true` together with `Hidden = true` stops the host at start with a
>     `MetadataException` that names the property, whatever the property type. A hidden field is never
>     searched, so the declaration used to do nothing. No core, Blog or fixture field declares both. A
>     fork removes `Searchable` or `Hidden = true` from that field.
> - The scanner rejects contradicting column declarations at startup with a `MetadataException` that
>   names "Class.Property" and the two declarations, for the `[CmsField]` properties of collections,
>   translation entities and junction payloads in every environment (a `Repeater` sub-field and a
>   property with `[SugarColumn(IsIgnore = true)]` are not checked, except that an `object` inside a
>   Repeater child type is rejected), so a fork that declares one of these combinations can no longer
>   start the host; [Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types#declarations-rejected-at-startup) has the rules and
>   defines the terms multi-value interface, single-value interface and structured type used below:
>   - A multi-value interface (`MultiSelect`, `CheckboxGroup`, `Tags`, `KeyValue`, `Files`,
>     `Repeater`) with `[ColumnShape]`. The column is the framework's JSON long-text type either way,
>     so it does not change; remove `[ColumnShape]`.
>   - A multi-value interface with an explicit `ColumnDataType`. The column is the framework's JSON
>     long-text type either way, so it does not change; remove `ColumnDataType`.
>   - `[ColumnShape]` with `ColumnDataType`. The column follows `[ColumnShape]`; to keep it, remove
>     `ColumnDataType`, or to use your own type remove `[ColumnShape]` instead and the column type
>     changes with it.
>   - `IsJson = true`, or a structured-type property, with `ColumnDataType`. The column becomes the
>     framework's JSON long-text type once `ColumnDataType` is gone, and a table built with another
>     type needs a migration that changes the column to long text; remove `ColumnDataType`.
>   - `IsJson = true` with `[ColumnShape]`. The column becomes the framework's JSON long-text type
>     once `[ColumnShape]` is gone, and a table built with another type needs a migration that changes
>     the column to long text; remove `[ColumnShape]`.
>   - A structured-type property with `[ColumnShape]` and no `IsJson`. The column becomes the
>     framework's JSON long-text type once `[ColumnShape]` is gone; remove `[ColumnShape]`, and when
>     the table was built with a shape type other than long text, add a migration that changes the
>     column to long text.
>   - A structured-type property on a single-value interface (for example `Text` or `Select`; a
>     `[CmsField]` without `Interface` is `Text`), with no `IsJson`. The earlier release started the
>     host and derived a `varchar(1)` column for the property (`varchar(max)` on SQL Server). On
>     SQLite, PostgreSQL, MySQL, MariaDB and SQL Server a `List<string>` property with two elements
>     failed to write and one with a single element read back empty (SQLite and SQL Server accepted
>     any element, PostgreSQL, MySQL and MariaDB only one of at most one character), and a
>     `Dictionary<string, string>` or custom class property failed every write. A table that has the
>     `varchar(1)` column needs a migration that changes it to long text: `migrate:check` reports it
>     as an error on PostgreSQL, MySQL and MariaDB, SQLite does not compare types, and SQL Server's
>     `varchar(max)` is a warning only. On `Hidden` the field leaves the GraphQL schema, is not a
>     column of the admin list, and is a read-only display in the admin form, while REST still returns
>     and accepts it; a multi-value interface brings its own admin editor. The rows the earlier
>     release wrote hold text that is not JSON: on SQLite and PostgreSQL they held the element's text,
>     or `-1` for an empty list on SQLite, and the current release failed to read them. Move the
>     property to a multi-value interface or to `Hidden`, which makes the column the framework's JSON
>     long-text type, or declare a single-value property, which gives the column the property's type
>     and needs a migration for a table that exists, and rewrite such rows as JSON before the current
>     release reads them: a JSON array holding the element keeps it, `[]` discards it.
>   - A structured-type property on a single-value interface, with `IsJson = true`. The column is JSON
>     long text and stays so, so no migration is needed. On `Hidden` the field leaves the GraphQL
>     schema, is not a column of the admin list, and is a read-only display in the admin form, while
>     REST still returns and accepts it; a multi-value interface brings its own admin editor. Move the
>     property to a multi-value interface or to `Hidden`.
>   - A `Json` interface property that is not a `string` (a list or a number, for example), with or
>     without `IsJson`. The `Json` interface stores raw JSON text in a long-text column, and a table
>     built with another type needs its own migration; declare the property as `string`.
>   - A property declared `object`, or declared as a non-generic collection (`ArrayList`, `Hashtable`,
>     `IList`, any type that implements `IEnumerable` without `IEnumerable<T>`), whose elements are
>     untyped. A structured replacement type on `Hidden` or a multi-value interface is the framework's
>     JSON long-text type, and a table whose column has another type needs a migration that changes it
>     to long text; a single-value replacement type gives the column that type, and a table whose
>     column has another type needs a migration. Declare the concrete type of the value (`string`, a
>     `List<>`, a custom class).
>   - A property whose type contains `object` or a non-generic collection as a type argument
>     (`Dictionary<string, object>`, `List<object>`), as an array element type, or as a public
>     property of a custom class or struct, at any depth; the properties of a `Repeater` child type
>     count too, with or without `[CmsField]`. The property stays structured, so its column stays the
>     framework's JSON long-text type and no migration is needed, except for a table the earlier
>     release built with a `varchar(1)` column, which needs a migration that changes it to long text.
>     Declare the type argument, the element or the property with its concrete type.
>   - A `Nullable<T>` (`Guid?`, `int?`) or `string?` property with
>     `[SugarColumn(IsNullable = false)]`. A nullable property always gets a nullable column, so
>     removing `IsNullable = false` changes nothing; for NOT NULL declare the property non-nullable
>     (`Guid`, `string`), which changes the column and needs a migration for a table that exists.
> - The scanner checks the type of each `[CmsField]` property, its column shape, and its `IsJson` and
>   `[CmsOptions]` declarations, and throws a `MetadataException` that names "Class.Property" when one
>   does not fit; each declaration below used to start the host and then fail later or store a wrong
>   value, so a fork that has one can no longer start the host, and [Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types) has
>   the type each interface accepts.
>   - A property type the interface does not accept; the match is on the exact type (the check covers
>     the properties of collections, translation entities and junction payloads, and `Repeater`
>     sub-fields; a property with `[SugarColumn(IsIgnore = true)]` is not checked, and neither are the
>     sub-fields of a `Repeater` property that carries it). Examples are `List<string>` on `Tags`,
>     `int` on `Text`, an enum on `Select`, and `string[]` or `IList<string>` on `MultiSelect`.
>     Declare a type the interface accepts (`List<TagItem>` for `Tags`), or change to an interface
>     that accepts the type.
>   - A type no interface accepts: `DateOnly`, `TimeOnly`, `TimeSpan`, `char`, `DateTimeOffset`, an
>     enum, `short`, `byte`, the unsigned integers, and the `Nullable<T>` of each. Use `DateTime`
>     (`Date`, `Time` or `DateTime`) for `DateOnly` and `DateTimeOffset`; `DateTime` (`Time`) or a
>     `string` (`Text`) for `TimeOnly` and `TimeSpan`; `string` for `char`; `string` with `Select` or
>     `Radio` and the values in `[CmsOptions]` for an enum; `int` or `long` for the small integers. A
>     table that already exists needs a migration when the column type follows the property type.
>   - `[SugarColumn(IsJson = true)]` on a single-value property, on any interface. The value is stored
>     as JSON text and read back with an extra layer of quotes; remove `IsJson`, or declare a
>     structured type.
>   - `[ColumnShape(LongText)]` on a property that is not `string`, or `Timestamp` or
>     `TimestampWithTimeZone` on one that is not `DateTime` or `DateTime?`. Remove `[ColumnShape]`, or
>     declare the matching type.
>   - `MultiSelect` or `CheckboxGroup` without `[CmsOptions]`, or with a `[CmsOptions]` that lists no
>     value. With no options every value is rejected; add `[CmsOptions]` listing the allowed values.
> - The scanner stops the host at start, with a `MetadataException` that names "Class.Property", the
>   property type and the declared type, when an explicit `ColumnDataType` contradicts the property's
>   CLR type in one of the combinations below; each combination used to start the host and then
>   misbehave ([Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types#column-types-that-contradict-the-property) has the
>   table):
>   - A `DateTime` or `DateTime?` with `timestamptz`, `timestamp with time zone` or `datetimeoffset`
>     and no `[ColumnShape]`. Only the shape makes the framework read and write the column as a UTC
>     instant, on PostgreSQL and SQL Server. Without it the database took the clock digits of the
>     value, in the PostgreSQL server's time zone and as UTC on SQL Server. Measured on PostgreSQL 17
>     and SQL Server 2022:
>     - On PostgreSQL with a server time zone that is not UTC (`Asia/Taipei`), a `Kind = Utc` value
>       was stored at the wrong instant: 05:06 UTC as 21:06 UTC of the day before. A JSON request
>       body is read as `Kind = Utc`, so the API alone caused it. `Kind = Unspecified` was stored
>       the same way. With a UTC server time zone, and on SQL Server, both were stored correctly.
>     - A `Kind = Local` value written by server-side code (a hook, an interceptor, a seed) was
>       stored off by the host's UTC offset on SQL Server and on PostgreSQL with a UTC server time
>       zone. On a host at UTC+8, 13:06 local time (05:06 UTC) was stored as 13:06 UTC.
>     - PostgreSQL returned the column as `Kind = Local` values on every read, whoever wrote the
>       row, where the shaped column returns `Kind = Utc`.
>     - On SQL Server, a facet over the column and a facet over a zone-less `DateTime` column in
>       the same process made each other fail with a bind error, in either order.
>   - The fix for the `DateTime` case is to declare `[ColumnShape(ColumnShape.TimestampWithTimeZone)]`
>     and remove `ColumnDataType`. A table built with `timestamptz` on PostgreSQL or
>     `datetimeoffset` on SQL Server already has the column type the shape gives, so the column
>     needs no migration. Rows already written keep the instant they were stored at, and the fork
>     has to correct those that are off.
>   - An `int` or `int?` on `bigint` or `smallint`, and a `long` or `long?` on `int`, `integer` or
>     `smallint`. These are the integer type names SQL Server has and reads as integer types that
>     share one entry of the ORM's reader cache. On SQL Server, a facet of such a column failed with
>     a bind error when a facet of a column of the property's own width had already run in the same
>     process; the reverse order, reads and filters worked, and no other backend failed. The check
>     is the same on every backend. Declare the property with the column's width (`long` for
>     `bigint`, `int` for `int` and `integer`) or remove `ColumnDataType`. A table that exists needs
>     a migration when the column type changes.
>   - An `int`, `int?`, `long` or `long?` on `tinyint(1)`. The MySQL driver reads a `tinyint(1)`
>     column as a boolean, on MySQL and on MariaDB, so a stored 7 came back as 1 from a read and a
>     facet, while a filter for 7 still matched the row. Write `tinyint` with no length.
>   - Every other pair passes, including `tinyint`, `mediumint`, `int2`, `int8`, `int unsigned`,
>     `bigint unsigned`, the array types such as `int[]`, and `timestamp with local time zone`. The
>     type name is compared by its words, without letter case; a length or precision in parentheses
>     is ignored except for `tinyint(1)`; a word wrapped whole in brackets, double quotes or
>     backticks counts as one word; and words after the type such as `not null` are column
>     modifiers. The check covers the `[CmsField]` properties of collections, translation entities
>     and junction payloads; a property with `[SugarColumn(IsIgnore = true)]` is not checked, and
>     `[ColumnShape]` beside `ColumnDataType` is rejected by its own rule.
> - The `[Navigate]` foreign-key name on a `[CmsRelation]` property must be a property, or the host
>   fails at startup with a message that names the relation, the foreign key and the type to look in.
>   For many-to-one and one-to-one it is a property of the declaring entity, for one-to-many a
>   property of the list's element type, compared without regard to case; the keys of a many-to-many
>   are not part of the check. Startup did not check it, and queries and writes failed later. Name a
>   property that exists, or add the key property to the type.
> - A type that cannot load in a scanned assembly (a content assembly, the framework's or the host's)
>   stops the host at start with a `MetadataException`. The cause is a missing or mismatched dependency;
>   the message names the assembly, the number of failed types, the type names the loader reports and
>   the distinct loader errors, five of each at most, then a count of the rest. A `[CmsCollection]` type
>   that loads but whose members or attributes cannot be read is reported with its name and assembly
>   instead. Such a type used to be skipped without a log: with an internal `[CmsCollection]` type the
>   host started with the collection missing and `/api/items/{name}` answered `404`, with a public one
>   startup failed later, in the migration step, with an error that named no collection, and a relation
>   that targeted it failed with `Relation '{a.b}' targets unknown collection`. A fork that has such an
>   assembly deploys the missing dependency or removes the type. The public
>   `MetadataScanner.SafeGetTypes` is renamed `LoadTypes`, since it no longer tolerates a failure; a
>   fork that calls it renames the call.
> - A request the database picks as a deadlock victim now answers `409 CONFLICT`, where it used to
>   answer `500`. The error codes per database:
>   - PostgreSQL: `40P01`
>   - MySQL and MariaDB: `1213`
>   - SQL Server: `1205`
>   - MariaDB also: `1020` (record changed since last read)
>
>   The message is fixed: `The request lost a database deadlock.` This holds for every write, not
>   only tree moves. A deadlock inside the write transaction writes nothing. A deadlock in work done
>   after the commit (a write interceptor's `AfterCommitAsync`) leaves the write applied, so check
>   before sending the request again. A client or monitor that treats `500` as the deadlock signal
>   handles `409` instead. Lock wait timeouts and SQLite's `database is locked` are unchanged.
> - The self-reference cycle check runs inside the write transaction and uses row locks. It is now
>   two steps: `SelfReferenceCycleGuard.LockMovedRowAsync` before the row write and
>   `EnsureNoCycleAsync` after it (its signature changed). Both must be called inside a transaction.
>   The second takes only what the first returned in the same transaction.
>   Because the check follows the row write, some answers change:
>   - A stale `version` plus a cycle: `409 VERSION_CONFLICT`, where it used to be `400`.
>   - A row another request deleted after it was loaded, plus a cycle: `404`, where it used to be
>     `400`.
>   - A unique-key violation on the row write, plus a cycle: `409 CONFLICT`, where it used to be
>     `400`.
>   - The cycle check itself can lose a deadlock: `409`.
>
>   An update that does not change the self-reference key locks only the row being updated.
>   An update that changes it also locks the new parent and its whole ancestor chain.
> - `IItemRepository` gains four members. Their defaults throw `NotSupportedException`:
>   - `GetByIdLockedAsync`: reads one row inside a transaction and locks it, returning the latest
>     committed values. It throws `InvalidOperationException` without a transaction.
>   - `CountTrashedWhereInAsync`: counts the matching rows in the trash with a COUNT, loading no
>     entity.
>   - `SetForeignKeyNullForTrashedAsync`: sets the foreign key to `null` on rows in the trash only.
>   - `IsForeignKeyNullable`: says whether the column accepts NULL, from the ORM's column metadata.
>
>   A fork that implements or wraps `IItemRepository` implements or forwards all four. Otherwise two
>   things fail:
>   - Updating a row of a self-referencing collection.
>   - Purging a row that an `OnDelete.Restrict` relation points at, unless a live referencing row
>     blocks it first.
> - Purging an item now deals with the rows in the trash that point at it through an
>   `OnDelete.Restrict` relation. Their foreign key used to stay, pointing at a row that no longer
>   existed.
>   - A nullable key is set to `null` in the purge transaction.
>   - A key that cannot be null makes the purge answer `409 CONFLICT` and change nothing, until those
>     rows are purged.
>   - Whether a key can be null follows the column itself, as the ORM builds it (nullable annotations
>     and `[SugarColumn(IsNullable = ...)]`).
>
>   A fork with a soft-deletable collection that has such a non-null key checks its purge flows.
>   The core and the sample have none.
> - A duplicate language code answers `409` `CONFLICT` on every backend.
>   - SQLite and PostgreSQL: a duplicate that differs only in letter case answered `400` and now
>     answers `409` with the same message (`Language code '{code}' already exists.`). The other
>     backends, and an identical code, already answered `409`.
>   - The code format, at-least-one-enabled and exactly-one-default rules still answer `400`. The
>     unique index on `struo_languages` is unchanged.
>   - An `ILanguageCollectionRules` implementation throws `ConflictException` for a duplicate code and
>     `QueryException` for any other violation.
> - The fix for a login racing "revoke all sessions" changes these public types.
>   - `IUserSessionStore`: `RemoveAllForUserAsync` is removed and
>     `RemoveByTicketKeysAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken)` is added;
>     it deletes only the index rows of the given keys. A fork that implements the interface changes
>     it; the built-in `SqlSugarUserSessionStore` already has.
>   - `IAuthService`: gains `ConfirmUnchangedAsync(AuthResult, CancellationToken)`. It says whether
>     the password hash a login verified is still the stored one and the user still exists and is
>     active. A fork with its own implementation adds the method.
>   - `AuthResult`: gains a third positional member, `Proof` (an optional `PasswordProof`). The
>     constructor and `AuthResult.Ok` have new signatures, so an assembly compiled against the earlier
>     ones is rebuilt. Code that deconstructs a result into two values (`var (id, failure) = result`)
>     takes three (`var (id, failure, _) = result`).
>   - `PasswordProof` (new type): a fork with its own `IAuthService` returns
>     `AuthResult.Ok(userId, PasswordProof.From(storedHash))` on success, where `storedHash` is the
>     hash from the database that the password was verified against. `ConfirmUnchangedAsync` reads
>     the user again, decides with `proof.Matches(currentStoredHash)` (an ordinal comparison), and
>     checks that the user exists and is active. Nothing public reads the hash, and `ToString()`
>     prints only the type name.
>   - `AuthController`: the constructor takes new `SessionCookieName` and `ILogger<AuthController>`
>     parameters; a fork that builds the controller itself adds them. `Login` calls
>     `ConfirmUnchangedAsync` after the session is written. The built-in `AuthService` answers `false`
>     for a result that carries no `PasswordProof`.
> - The image variant cache keeps one directory per file, which changes these public types.
>   - `IImageVariantCache`: gains `RemoveAllForFileAsync(Guid fileId, CancellationToken)`, which
>     deletes all variants of one file. The `SetAsync` contract gains a rule: writing a variant of a
>     file also deletes that file's variants of other versions. The key `DeriveKey` returns is now
>     three parts, `<file id>/<version hash>/<variant hash>`, so it always carries the file id. A
>     fork with its own implementation adds the method, follows the rule and accepts the new key
>     shape.
>   - `FileService`: the constructor takes a new optional last parameter,
>     `IImageVariantCache? variantCache`, and the class gains the public method
>     `ExistsAsync(Guid id, CancellationToken)` (a file in the trash exists).
>   - `DiskImageVariantCache`: gains the public method `RunMaintenance()`, which the API calls in
>     the background at every start. Files are laid out as
>     `<CachePath>/<file id>/<version hash>/<variant hash>`.
>
> At the first start after the upgrade, the API deletes, in the background, the cache files under
> `CachePath` shaped `<2 hex>/<64 hex>`, the `.<64 hex>.<32 hex>.tmp` temp files beside them, and
> the directories that leaves empty. It touches nothing else. Those variants are not moved; they are
> transformed again on the first request.
>
>   A directory named like a canonical lowercase GUID belongs to the cache, and everything in it is
>   deleted when that file is permanently deleted.
> - On MySQL and MariaDB, `AsString` and `AsFixedLengthString` columns are utf8mb4 instead of the
>   national types (`NVARCHAR`, `NCHAR`), which both servers store as utf8mb3, and `migrate` converts
>   the string columns of the core tables where the database and those tables default to utf8mb4. A
>   new database needs nothing; on an existing one, find your case below before you run `migrate`.
>   - The database and the core tables already default to utf8mb4: the core migration
>     `ConvertStringColumnsToUtf8Mb4` (`202611170000`) alters 22 columns, the 21 string columns of the
>     core tables and the `description` column of the version table. On MySQL 8.4 it rebuilds the
>     seven tables that have an indexed string column (`struo_users`, `struo_roles`,
>     `struo_languages`, `struo_file_translations`, `struo_permissions`, `struo_revisions`,
>     `struo_user_sessions`), and the time grows with their size; on MariaDB 11.8 it converts them
>     without a rebuild. Back up the database, stop the API, and run `migrate` when those tables can
>     be unavailable.
>   - Collation: a column converted by `migrate` or by
>     `ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4` changes collation, and which comparisons
>     change depends on the collation it had. Converting from `utf8mb3_general_ci` (the MySQL 8.4
>     default, and a MariaDB column whose collation is `utf8mb3_general_ci`) changes German sharp s,
>     full-width letter and zero-width space comparisons and the order of punctuation in sorted
>     results on both servers, and trailing-space comparisons on MySQL 8.4 only, not on MariaDB.
>     Converting from `latin1_swedish_ci` changes the sharp s comparison with `ss` and the order of
>     punctuation on both servers, and trailing-space comparisons on MySQL 8.4 only; latin1 cannot
>     store a full-width letter or a zero-width space. Converting from `utf8mb3_uca1400_ai_ci` (the
>     MariaDB 11.8 default) changes none of them. Whether each pair of values is equal before and
>     after is in the tables in
>     [Chapter 24](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/24-upgrading-from-0-8#comparison-after-the-conversion). Before you convert, look
>     in the unique columns for pairs of values that become equal, and check the code that relies on
>     those comparisons.
>   - Duplicate values: if `migrate` or a `CONVERT TO` statement stops with
>     `Duplicate entry '<value>' for key '<table>.<index>'`, two values of that unique column are
>     equal under the new collation; the message names the value and the index. A conversion can stop
>     here when it makes some pair of values equal, a row that goes from "no" to "yes" in the
>     tables of Chapter 24: A, B, D and E do, and C makes none equal. Find the pairs, here for
>     `struo_roles.name` (add the other key columns for a composite index). Use in the query the
>     collation the column will have: the one in the statement's `COLLATE`; for a `CONVERT TO` without
>     `COLLATE`, the default of the character set (`utf8mb4_0900_ai_ci` on MySQL,
>     `utf8mb4_uca1400_ai_ci` on MariaDB); for a column `migrate` re-declares, the default collation
>     of its table:
>
>     ```sql
>     SELECT a.name AS value_a, b.name AS value_b
>     FROM struo_roles a JOIN struo_roles b
>       ON CONVERT(a.name USING utf8mb4) COLLATE utf8mb4_0900_ai_ci
>        = CONVERT(b.name USING utf8mb4) COLLATE utf8mb4_0900_ai_ci
>       AND a.id < b.id;
>     ```
>
>     Change or delete one value of each pair, then run `migrate`, or the statement, again.
>   - The database or a core table does not default to utf8mb4: `migrate` and
>     `Database:MigrateOnStartup` read those defaults before they apply anything. If one is not
>     utf8mb4 they apply nothing, change nothing, exit `1` or stop the host, and print what they found
>     and the statements to run. A database whose default is utf8mb3 or latin1 is refused, for example
>     one created without `CHARACTER SET utf8mb4` on a server whose default is latin1. This is
>     `migrate` on an empty latin1 database:
>
>     ```
>     $ dotnet run --project src/Struo.Api -- migrate
>     migrate failed: migrations on MySQL and MariaDB need utf8mb4 as the default character set of the database and the framework tables, and the items below do not have it, so nothing was applied or changed.
>     Database `struo` has the default character set latin1.
>     Run these statements, then run 'migrate' again:
>     ALTER DATABASE `struo` CHARACTER SET utf8mb4;
>     Convert tables of your own that do not default to utf8mb4 with ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4;
>     'migrate:check' lists their columns.
>     ```
>
>     Each core table that does not default to utf8mb4 adds a
>     `Table ... has the default collation ...` line and an
>     `ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4` statement. When the database itself is
>     already utf8mb4 and only tables are not, the message has no `ALTER DATABASE` and each
>     `ALTER TABLE` ends in the collation of the database. The last two lines of the message give the
>     `ALTER TABLE` statement for tables of your own that do not default to utf8mb4, with the same
>     `COLLATE` as the table statements, and say that `migrate:check` lists their columns. Run the
>     statements the message prints, as
>     [Chapter 24](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/24-upgrading-from-0-8#mysql-mariadb-character-set-to-utf8mb4) explains, read the
>     collation and duplicate-value items above first, then run `migrate`.
>   - Your fork's own tables are not converted by `migrate`, and the refusal looks only at the
>     database and the core tables. Its migrations that call `AsString` create utf8mb4 columns from
>     this release on, but the columns that already exist stay as they are. `migrate:check` prints one
>     warning per such column (`FindingKind.NonUtf8Mb4String`; a warning, never an error). Until a
>     column is converted, a supplementary-plane character such as an emoji cannot be stored in it or
>     compared with it. List the columns with `migrate:check`, read the collation item above, then
>     convert each table with the statement in
>     [Chapter 24](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/24-upgrading-from-0-8#mysql-mariadb-character-set-to-utf8mb4).
> - A test host built on `Struo.Tests.Support` does not read the user secrets of the developer's
>   machine. `TestHostEnvironment.Pin` points `APPDATA` of the test process and of the processes it
>   starts at a directory that holds no file, and `StruoApiFactory` removes the user-secrets source
>   from its host's configuration once the host is built.
>   - A fork whose tests relied on a setting stored in user secrets supplies it from the test
>     settings or an environment variable.
>   - A PostgreSQL test connection that relied on `pgpass.conf` or on certificates under
>     `%APPDATA%\postgresql\` on Windows carries its password, or names the files with the connection
>     string keys `Passfile`, `SSL Certificate`, `SSL Key` and `Root Certificate`.
>   - A test host of your own that derives `WebApplicationFactory<Program>` directly calls
>     `HostIsolation.RemoveUserSecrets` from `ConfigureAppConfiguration`.
> - Expanded objects carry `translations`, which changes one public member of
>   `DeepExpansionCoordinator`.
>   - `ExpandPreparedAsync` takes an `attachTranslations` parameter after `locale`, of the same type
>     as `EntityAccessors.AttachTranslations`. A fork that calls it adds the argument: a delegate
>     that adds `translations` to the expanded rows, or `null` to add none.
> - `Struo:Files:MaxUploadBytes` is validated at start: a value outside the accepted range stops the
>   host.
>   - The range is `1` to `9223372036854710271`; the message names the key and the range. Such
>     values used to start: `0` or a negative number refused every upload as too large.
>   - A fork that sets one changes it to a value in range.
> - Each image build copies its notices file, so `docker build` fails in a fork that deleted
>   `THIRD-PARTY-NOTICES.md` (API image) or `frontend/THIRD-PARTY-NOTICES.md` (admin image).
>   - The fork restores the file, or removes the matching `COPY` line from its `Dockerfile`
>     (`frontend/Dockerfile` for the admin image).
> - The admin image forwards `/graphql`, so the GraphQL endpoint is reachable on the admin origin.
>   - A deployment that relied on GraphQL not being reachable through the admin origin removes the
>     `/graphql` `location` block from `frontend/nginx/default.conf.template`.
>   - The access rules are the API's own: the API decides who may read and write, and
>     `GraphQl:ExposeSchema` governs introspection and the schema routes. No setting switches the
>     endpoint off.
> - A successful grants save advances the role's `version` by one, so an API client that echoes
>   `version` on `PUT /api/items/role/{id}` has to take the new value:
>   - After `PUT /api/roles/{id}/permissions`, it reads `meta.version` from the response, or re-reads
>     the role.
>   - An update that carries the version read before the grants save answers `409`
>     `VERSION_CONFLICT`.
> - `IPermissionGrantStore.ReplaceAsync` takes an expected version and returns the role's new one.
>   - It returns `Task<long?>` where it returned `Task`, and takes `long? expectedVersion = null`
>     between `grants` and the `CancellationToken`.
>   - A fork's implementation compares `expectedVersion` with the role's `Version` and advances it by
>     one in a single conditional update, the first statement of the save. It throws
>     `ConcurrencyConflictException` when they differ, returns `null` for a role that does not exist,
>     and otherwise returns the new version.
>   - A caller that passed the token as the third argument passes it by name (`ct:`) or as the
>     fourth argument.
> - The API image is a runtime-specific publish, so a fork that uses the shipped `Dockerfile`
>   unchanged has nothing to do, a fork that changed it checks the three points below, and the build
>   stops with a message when the native files in `/app` do not match the runtime image.
>   - A musl (alpine) runtime stage needs the musl runtime identifiers, `linux-musl-x64` or
>     `linux-musl-arm64`, in the build stage; the shipped mapping produces `linux-x64` and
>     `linux-arm64`.
>   - A build stage pinned to the build platform (`FROM --platform=$BUILDPLATFORM`) must publish for
>     the target platform; the `Dockerfile` reads `TARGETARCH` for that.
>   - Paths under `/app/runtimes/` do not exist; the native files are in `/app`.

### Added

- A provider on a multi-tenant `Authority` that sets `AllowedEmailDomains` but no `AllowedTenantId`
  logs one start-up warning naming the provider id, never the domains; the host still starts.
- `PUT api/roles/{id}/permissions` takes an optional `version` query parameter: a role that has
  moved on answers `409` `VERSION_CONFLICT`, and the response carries the role's new `version` as
  `meta.version` ([Chapter 13](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/13-rest-endpoints)). In the admin UI the role form and the
  permission matrix share one version and do not conflict with each other; when another
  administrator has saved the role in between, the save shows the form's conflict notice.
- New public members:
  - `DeadlockVictim` (`Struo.Infrastructure.Persistence`), `DomainErrorMap.IsDeadlockVictim` and
    `DomainErrorMap.DeadlockMessage`.
  - `SelfReferenceCycleGuard.LockMovedRowAsync` and the type `SelfReferenceMove`. Only
    `LockMovedRowAsync` creates it.
  - `PasswordProof` (`From`, `Matches`), `IAuthService.ConfirmUnchangedAsync`,
    `IUserSessionStore.RemoveByTicketKeysAsync`, `IImageVariantCache.RemoveAllForFileAsync`,
    `FileService.ExistsAsync` and `DiskImageVariantCache.RunMaintenance`; Breaking says how each
    is used.
  - `StruoCmsCommands.TryReportStartupFailure`: reports a `MetadataException` that stopped a
    command's host; Fixed says how it is used.
  - `ForkHost.StartAsync` and `ForkHost.StartupErrorAsync` (`Struo.Tests.Support`) gained the
    optional parameter `environment`, a binary-level change; a test project that references
    `Struo.Tests.Support` must be rebuilt.
  - `HostIsolation.RemoveUserSecrets`, `HostIsolation.IsUserSecretsSource`,
    `HostIsolation.UserSecretsSources` and `TestHostEnvironment.EmptyAppDataRoot`
    (`Struo.Tests.Support`); Breaking says how the first is used.
  - `EntityAccessors.AttachTranslations` (`Struo.Application.Query`, an optional `init` property,
    default `null`): a fork with its own `IRelationExpander` calls it once per target collection for
    each set of rows it expands, so the expanded rows carry `translations`; relations expanded on
    the same parent rows can share one call, and a relation with a nested `deep` expands its own
    set. Construction with three arguments and three-variable deconstruction still compile.
  - `VersionedSuccessEnvelope`, `VersionMeta` and `Envelope.Versioned` (`Struo.Api.Http`): a success
    envelope whose `meta` carries only `version`; an action that returns it as the value of an
    `ObjectResult` has it sent as it is, with no second envelope around it.
  - Four `IItemRepository` members: `GetByIdLockedAsync`, `CountTrashedWhereInAsync`,
    `SetForeignKeyNullForTrashedAsync`, `IsForeignKeyNullable`.

  A class that implements or wraps `IItemRepository` must implement or forward all four; see
  Breaking.
- `CLIENT_MAX_BODY_SIZE`, an environment variable of the admin image, sets nginx's
  `client_max_body_size` for the upload path `POST /api/files` only; every other path keeps the
  fixed `32m` it had. Its default in `frontend/Dockerfile` is `32m`. `docker-compose.yml` passes it
  from the new `STRUO_CLIENT_MAX_BODY_SIZE` (also in `.env.example`, default `32m`). Raise it
  together with `Struo:Files:MaxUploadBytes` (see [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment)).
- Both images carry the licenses of their third-party components whose declared license is not MIT,
  ISC, BSD or 0BSD, with the license terms and no version numbers: the API image at
  `/app/THIRD-PARTY-NOTICES.md` (the repository's `THIRD-PARTY-NOTICES.md`), the admin image at
  `/usr/share/licenses/struo-admin/THIRD-PARTY-NOTICES.md`, outside the web root (new
  `frontend/THIRD-PARTY-NOTICES.md`). A fork that adds or removes a component updates the file. The
  files do not list components under MIT, ISC, BSD or 0BSD terms.

### Changed

- The API image carries only the native files of its own platform (`linux-x64` or `linux-arm64`),
  SQLite and libvips next to the assemblies in `/app`, instead of the files for every platform under
  `/app/runtimes/`. The Windows `Microsoft.Data.SqlClient.SNI` library is not in the image. The
  `/app` directory shrinks from about 279 MB to about 78 MB (amd64).
- The admin image's runtime stage is built on the official `nginx` image, `nginx:1.30.7-alpine`,
  instead of `nginxinc/nginx-unprivileged`. The container runs the same way: as the `nginx` user
  (uid 101), listening on `8080`, with the pid file and temp directories under `/tmp`. The main
  config is now the repository file `frontend/nginx/nginx.conf`. The one difference is in the image
  metadata: it also lists port `80`, inherited from the base image. Nothing listens on it, and a
  proxy or orchestrator that picks the port from the image metadata must be given `8080` explicitly.

### Fixed

- A `Time` field read through GraphQL printed its value with the host's time-zone offset
  (`05:06:07.000+08:00` for a value written as `05:06:07Z`), so on a host that is not in UTC a
  GraphQL client saw a different instant than a REST client; it is the UTC instant ending in `Z`,
  also in a `Repeater` sub-field, in `translations` and in facets.
- In 0.30.1, a `Date` or `DateTime` value in a GraphQL `translations` entry or a facet value, and
  the `min` or `max` of an aggregate over a column that is not `TimestampWithTimeZone`, did not
  print as the field does. Where the field prints `2026-03-04` or `2026-03-04T05:06:07.25Z`, they
  printed `2026-03-04T00:00:00` and `2026-03-04T05:06:07.25`; a facet on a `TimestampWithTimeZone`
  column on PostgreSQL printed the host's local time and offset, ending in `+08:00` on a host at
  UTC+8. They print as the field does, also in a facet on a field of a related collection such as
  `articles.publishedAt` on `categories`.
- When a GraphQL input type would have no field, the host stops at startup with a message that names
  the collection, the fields that do not count and what to change; for a `Repeater` it names the
  collection and the property. These cases count:
  - The collection has no field GraphQL can write and no many-to-one or many-to-many relation: every
    field is an audit field, `Hidden = true`, `ReadOnly = true`, a `Hidden`, `Divider` or `Password`
    interface, or translatable-only. Add a writable field or such a relation.
  - The collection has a translation sidecar and none of its translatable fields can be written.
    Let at least one translatable field avoid `Hidden = true` and `ReadOnly = true`, and use an
    interface other than `Hidden`, `Divider` and `Password`.
  - Every sub-field of a `Repeater` is `Hidden = true` or `ReadOnly = true`, whether or not the
    `Repeater` itself sets `Hidden = true`. Make one sub-field writable, or remove the `Repeater`.

  In 0.30.1 the host stopped in these cases with an unreadable library exception whose message
  contains this line:

  ```
  Type 'System.Collections.Generic.IReadOnlyDictionary`2[System.String,System.Object]' does not have a default constructor
  ```
- A supplementary-plane character, such as an emoji, in a string field answered `500` on MySQL and
  MariaDB: writing it failed with `Incorrect string value`, and a filter or search that compared a
  column with it failed with `Illegal mix of collations`. The columns were utf8mb3. A new database
  and an upgraded core database store and compare it; Breaking says how an existing database and a
  fork's own tables convert.
- `_ends_with` with a value that ends in one backslash answered `500` on PostgreSQL, which refused
  the pattern. It answers `200` and matches the rows whose text ends in a backslash.
- `filter[title][_eq]=null&locale=en` on a translatable field, `_eq: "null"` in a `deep` filter, and
  a `locale` parameter equal to the code of an enabled language that is named `null` answered `500`
  on every backend, because the rendered subquery lacked an `AND`. They compare the text like any
  other value. A `locale` that names no enabled language, `null` included, answers `400`.
- A `POST /query` body answered `500` when `search`, `limit` or `offset` was not of the right JSON
  kind, when `sort` or `fields` held a non-string element (these four also inside `deep`), when it
  was not a JSON object, when an element of `_and` or `_or` was not an object, and when a filter
  field name, an operator name, a `deep` relation name, an aggregate operation name or a string
  value the parser reads held a lone surrogate. Each answers `400` and names the field or the
  operator, or says the text is not valid.
- A request that filtered a text field with `_eq=[null]` counted its rows with one condition and
  returned the page with another, so `meta.total` and the rows disagreed. Both run the same
  condition.
- A `[CmsField]` property on the `Hidden` interface whose type is a structured type, with no
  `IsJson`, is mapped by the framework as a JSON column (`IsJson` plus long text), the same result
  as `[SugarColumn(IsJson = true)]`, and `make:migration` writes `.AsJson(Db)`. The earlier release
  derived a `varchar(1)` column for such a property (`varchar(max)` on SQL Server). On SQLite,
  PostgreSQL, MySQL, MariaDB and SQL Server a `List<string>` property with two elements failed to
  write and one with a single element read back empty (SQLite and SQL Server accepted any element,
  PostgreSQL, MySQL and MariaDB only one of at most one character), and a
  `Dictionary<string, string>` or custom class property failed every write. A table that already has
  such a column needs a migration that changes it to long text: `migrate:check` reports a
  `varchar(1)` column as an error on PostgreSQL, MySQL and MariaDB, SQLite does not compare types,
  and SQL Server's `varchar(max)` is a warning only. The rows the earlier release wrote hold text
  that is not JSON: on SQLite and PostgreSQL they held the element's text, or `-1` for an empty list
  on SQLite, and the current release failed to read them. Rewrite such rows as JSON before the
  current release reads them: a JSON array holding the element keeps it, `[]` discards it. A
  property already marked `IsJson` is unchanged, and `[Navigate]` and `[CmsTranslations]` lists have
  no `[CmsField]` and are not affected.
- When the host cannot be built because of a `MetadataException` and a command was given on the
  command line, one line, `<command> failed: <message>`, is printed and the exit code is 1, with no
  stack trace and no log entry. The command is any of `migrate`, `migrate:status`,
  `migrate:preview`, `migrate:baseline`, `migrate:check`, `make:migration`, `files:sweep` and
  `auth:unlock`; a `MetadataException` includes the column declaration checks added in this release,
  a content assembly that cannot be loaded and a duplicate collection name. Other startup exceptions
  go through the general `catch` as before. A fork's own `Program.cs` needs both changes of the
  template, or the message is only logged with its stack trace:

  ```csharp
  MigrationCliInvocation? cli = null;
  try
  {
      cli = MigrationCli.Parse(args);   // was: var cli = MigrationCli.Parse(args);
      // ... the rest is unchanged
  }
  catch (Exception ex) when (StruoCmsCommands.TryReportStartupFailure(cli, ex, Console.Error))
  {
      Environment.ExitCode = MigrationCli.Failure;
  }
  catch (Exception ex)
  {
      // the existing Log.Fatal and Environment.ExitCode = 1 stay as they are
  }
  ```

  `make:migration --entity` also prints the message and exits 1 for an entity the scanner did not
  check and the column convention refuses. For an entity the scanner never sees, the refusal of
  `[ColumnShape]` on a multi-value interface throws a `MetadataException` instead of an
  `InvalidOperationException`.
- Password login and external login accept a found account only when its stored email and the
  submitted one are character for character the same once trimmed and lowercased. The default
  collations of MySQL, MariaDB and SQL Server treat some spellings as equal (accents, full-width
  forms, invisible characters, a different set per backend), so a variant logged in to the same
  account while the login lock counted it under a key of its own and never stopped it. A variant now
  gets the response, verification cost and throttle count of an account that does not exist; external
  login returns to the login page with `external_login_AccountMismatch` and neither links nor creates
  an account. The duplicate check when a user is created or changed still compares by collation and
  still answers `409`. PostgreSQL and SQLite with their default collations were never affected.
- A translation field name on a write, and a field name in a nested sort (`sort` inside REST `deep`,
  the nested `sort` argument in GraphQL), are validated without regard to case but then reached the
  process-wide, ever-growing property cache in the spelling of the request, one entry per
  capitalization. They now use the metadata spelling, so the cache stops growing with requests;
  responses are the same, except that the translation-field value, format and length errors name
  the field by its metadata spelling, in the message and in `details[].field`.
- A cache failure while a session is renewed made the request that triggered the renewal fail. It is
  now logged as one warning (the ticket key, nothing from the ticket), the request answers as usual,
  and the session keeps its current expiry. A cache failure while logging in, reading or logging
  out still fails the request.
- A `Text`-style `string` field whose column states no length (`[ColumnShape(ColumnShape.LongText)]`,
  `IsJson = true`, an explicit `ColumnDataType` with no `Length`) was limited to 255 characters on
  write although the column holds more. It has no limit now, like any column without a length; set
  `MaxLength` on the field to have one. With a `Length` beside the `ColumnDataType`, the limit is that
  `Length`.
- Purging a media folder with a file in the trash that was in it set no key: restoring the file gave
  it a `folderId` that pointed at nothing, so it showed neither in the library root nor in the
  trash. The purge now clears the key and the restored file appears in the root. The same holds for
  every `Restrict` relation with a nullable key, and for purging a file through
  `DELETE /api/files/{id}?purge=true`.
- Two concurrent moves in a tree collection (media folders, for example) in opposite directions
  could both pass the cycle check and leave two folders as each other's parent. The check now holds
  locks on the whole chain, so at most one of them succeeds and the other answers `400` or `409`.
- Revoking all of a user's sessions (a password change, deleting the user) deleted every index row
  of that user after it had listed the ticket keys, so a session whose row was written after the
  listing lost its row while its ticket stayed in the cache, and a later revocation could not find
  it. The revocation now deletes only the index rows of the keys it listed and revoked. Password
  login covers the other half: once its session is written it reads the stored password hash
  again, and when that differs from the one the password was verified against (or the user is gone
  or inactive) it revokes the session it just created, sends no session cookie and fails with
  `401` `Invalid credentials.`, like a wrong password; the attempt stays counted by the throttle
  as for any failed login, and only a successful login clears the count. The comparison is on the
  password hash, not on `version`, so an edit to any other field does not affect a login. External
  (OIDC) login has no password to compare and gets only the revocation fix.
- A facet, or a `count` aggregate, over an own translatable field answered `500`; the facet and
  every aggregate op now answer `400` with a message naming the field and the collection, see
  [Chapter 11](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/11-query-advanced). A facet over a translatable leaf field reached through a
  relation (`articles.title`) is unaffected.
- On SQL Server, a facet over a `datetime` column followed, in the same process, by a facet over a
  zone-aware `datetimeoffset` column of another collection (or the other way round) answered `500`
  for the second one; both orders now answer with the column's values.
- A permanent delete of a file left its cached image variants on disk until eviction removed them;
  the row's deletion now deletes all of that file's variants (a failure is logged as a warning and
  does not fail the delete). Writing a variant of one `version` also deletes that file's variants of
  other versions. The temp files used for writes were neither counted towards the cap nor ever
  deleted; temp files older than one hour are now deleted at start and on every eviction sweep, and
  they do not count towards the cap. A variant written while its file is being permanently deleted
  is removed too. Only the local disk of the replica that handled the request is cleared; other
  replicas keep their variants until eviction.
- In 0.30.1, a REST write answered `500` `INTERNAL_SERVER_ERROR` when a string field whose column is
  NOT NULL got `null` on create, was left out on create with no initial value, or got `null` on
  update; the database's NOT NULL error appeared only in the server log. It answers `400`
  `BAD_USER_INPUT` with the message `Field '{name}' is required.`; the rule is in
  [Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections).
  GraphQL create and update, revert, structured-type fields, translation fields and many-to-many
  payload fields do the same; the message for a translation field is
  `Required translation field '{name}' is missing for locale '{locale}'.` and for a payload field
  `Relation '{relation}', target '{id}': Field '{name}' is required.`
- An object a `deep` expansion brought in had no `translations`: in 0.30.1 the one-to-many rows
  expanded in a REST single-item read (with or without `?locale=`) and in a list lacked the key, and
  a one-to-many GraphQL `translations` answered an empty array, while the same row queried as a
  root carried both. When the target collection has a translation sidecar, every expanded row in a
  REST single-item read, list or `POST .../query` and in GraphQL (at every level, one-to-many,
  many-to-one and many-to-many) now carries `translations`, with the same shape, the same strict
  `?locale=` filter and the same omission of hidden fields as a root row. The root row's own
  `translations` and its one translation query are unchanged; the root response grows by the
  nested `translations`. Each target collection with a sidecar costs one more translation query
  for each set of expanded rows (relations on the same parent rows that reach the same target share
  it, and a relation with a nested `deep` expands its own set), whatever the number of rows.
- In 0.30.1, the admin UI decoded the item id from the address bar and spliced it into the request
  path as it was: opening a link ending in `<id>%3Fpurge=true` made "Delete" a permanent delete
  instead of a move to the trash, and an id containing `%2F..%2F` sent the request to another
  collection. An id is now one encoded path segment; a `?` or `/` in it is part of the id.
- In 0.30.1, a JSON field, including a JSON payload field on a row of a many-to-many relation, could
  be saved while its text did not parse, and what was sent was the last value that did; a first edit
  that never parsed raised no warning on leaving the page or closing the tab. Save now sends nothing
  and moves focus to the field, the field's error message follows the text in the box and goes away
  once it parses, and leaving asks first; the text and its error stay when the language tab is
  switched. Reload latest, a reload after a revert and loading the item again discard that text, and
  so does removing the relation row.
- In 0.30.1, some operations of the admin UI could be triggered again while the first was running,
  and each sent its request again. A second trigger while one is running is now ignored:
  - Saving an item: on a collection with a single one-line text field, pressing Enter twice on the
    new-item page created two items, and the Save button was enabled again after the request
    succeeded but before the next page opened. The form's inputs are now disabled while a save
    runs; if the list page cannot be opened after an item is created, its edit page opens instead
    and nothing is sent again.
  - Deleting an item: after confirming, the item could be deleted a second time while the request
    ran.
  - Creating a media folder: by opening the dialog again, or by holding Enter. The "New folder"
    button is now disabled while a folder is being created.
  - Signing in: the form could be submitted again after the request succeeded, before the next
    page opened.
  - Saving the permission matrix: the form's Save could be pressed while the matrix save ran, and
    a box ticked then was overwritten by the response. Boxes cannot be ticked while the save runs.
- In 0.30.1, on a role form, after another administrator removed the role's super-admin status,
  "Reload latest" or a reload after a revert showed a permission table with no grants instead of the
  server's grants, and ticking one box and saving replaced every stored grant with just that one.
  The matrix now follows the role and its super-admin state, and shows no table and cannot save
  while the grants load.
- In 0.30.1, the admin image's nginx forwarded only `/api/*` and the OIDC callback paths, so
  `POST /graphql` through the image answered `405` and `GET /graphql` answered the SPA page: the
  API's GraphQL endpoint was out of reach for a deployment that, as [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment)
  advises, does not publish the API port. The image forwards what the API serves under `/graphql`:
  `/graphql` with its query string, and `/graphql/schema` and `/graphql/schema.graphql` when
  `GraphQl:ExposeSchema` is on, in any letter case, exactly as it forwards `/api/*`. Any other path
  that starts with `/graphql` still gets the SPA page.
- In 0.30.1, `Struo:Files:MaxUploadBytes` could not be raised above the server's default request
  body limit of 30,000,000 bytes: an upload whose request body passed it answered `400` `VALIDATION`
  whose message says `Request body too large. The max request body size is 30000000 bytes.`,
  whatever the key said, and the admin image's nginx stopped bodies over a fixed `32m`. The upload
  endpoint's request body limit is now `MaxUploadBytes` plus 64 KiB for the multipart framing (every
  other endpoint keeps its limit), and a body over it answers `413` `PAYLOAD_TOO_LARGE` with
  `error.details[0].maxBytes`, like a file over the key. A caller without the file write grant is
  refused with `403` before the body is read. A request form that cannot be read (no boundary, a
  truncated body, too many form values) answers `400` `BAD_USER_INPUT` with
  `The request form could not be read.`, where it answered `400` `VALIDATION` with the form reader's
  text; the cause is logged once at Warning. nginx's upload limit comes from `CLIENT_MAX_BODY_SIZE`.
- In 0.30.1, `THIRD-PARTY-NOTICES.md` gave libvips's license as LGPL-2.1-or-later, where the
  `NetVips.Native` packages declare LGPL-3.0-or-later, named a pinned version that had moved on,
  left out the CC BY 4.0 attribution of `Isopoh.Cryptography.Argon2` and the licenses of the other
  non-MIT components in the API image, and was not part of the image. It lists those components,
  quotes the bundled-library table of `NetVips.Native` verbatim and the license texts it relies on,
  and states no version numbers.
- In 0.30.1, two administrators saving the permission matrix of the same role at the same time did
  not conflict: the later save replaced the earlier one's grants without a warning. The save is
  checked against the role's `version`: a stale one answers `409` `VERSION_CONFLICT`, writes
  nothing, and the admin UI shows the form's conflict notice with "Reload latest".

### Security

- A GET to `/signout-oidc-{id}` with no parameters cleared the current session cookie and ended the
  server-side session, so any page could sign a logged-in user out with one cross-site request. The
  endpoint is removed; see Breaking.
- nginx 1.30.7, the version the admin image now carries, fixes six CVEs: CVE-2026-113425 (mail
  proxy), CVE-2026-121810 (HTTP/3), CVE-2026-123007 and CVE-2026-123633 (HTTP/2), CVE-2026-118899
  (TLS) and CVE-2026-123634 (resolver). The image's template configures only the `resolver`
  directive among those; it sets up no mail proxy, TLS, HTTP/2 or HTTP/3, so only CVE-2026-123634
  could be reached.

## 0.30.1 — 2026-11-11

### Added

- `Query:MaxInValues` (default `500`, at most `900`) bounds the values of every `_in` and `_nin` in one
  REST request or one GraphQL collection query field: the root `filter`, relation predicates and
  `deep` filters draw from it together, and a query-string list counts once per comma-separated
  element. A request over it is a `400`.
- `Query:MaxRelationLinks` (default `1000`) bounds the ids one many-to-many relation accepts in a
  single write. A longer array is a `400` and nothing is written; reverting a revision is not bound
  by it.

### Changed

- `Struo.Infrastructure` takes `Microsoft.Extensions.Caching.Memory` at the version in
  `Directory.Packages.props`, like every other package.
- A filter value that is not of its field's type is a `400` naming the field, for `_eq`, `_neq`, `_gt`,
  `_gte`, `_lt`, `_lte`, `_in` and `_nin`: `abc` for an integer, a number outside the type's range,
  `NaN` for a float, text that is not a date-time. Most of these were a `500` from the database, and
  text that was not a date-time was compared as text. `_in` and `_nin` on a field of a type outside
  `Guid`, `int`, `long`, `short`, `byte`, `bool`, `decimal`, `double`, `float`, `DateTime`,
  `DateTimeOffset`, enum and `string` are a `400`. Numbers are read with a dot as the decimal
  separator and a boolean is `true`, `false`, `1` or `0`.
- `_in` and `_nin` on a text field bind each value as a parameter. A `""` element matches the empty
  string, an element of a JSON array that holds a comma is one value, `null` and `[null]` are plain
  text (`[null]` was a `500`), and a value with a backslash works on MySQL and MariaDB (it was a
  `500`). A value repeated in the list is bound once.
- An empty `_in` matches no row and an empty `_nin` adds no condition; an empty `_nin` on a text field
  excluded the rows holding an empty string or `NULL`. A `null` element in either list is a `400`.
  An empty query-string value, `filter[code][_in]=`, is an empty list.
- A text `_nin` inside an `_or` group is a `400` that says to move it to the top level or into an
  `_and`. A text `_in` inside `_or` works as before.
- A text `_in` or `_nin` takes text. A number or a boolean element, or a number or a boolean in place
  of the list, is a `400` naming the field. A string in place of a list is one comma-separated list,
  and a JSON object, as an element or in place of a list, is compared as its raw JSON text. An empty
  element of a query-string list on a field of another type (`1,,2`, `,`) is a `400`.
- The ids of a many-to-many write are parsed to the target's key type: a number for a `Guid` key, or
  text that is not a `Guid`, is a `400`; `1` and `"1"`, or one `Guid` in two spellings, name one id.

### Fixed

- A filter that names a column and another column made of it plus trailing digits (`address` and
  `address2`) could bind one value to both: PostgreSQL returned wrong rows without an error and the
  other backends failed with a `500`. It is a `400` that names the two fields, and only when the
  parameter names really repeat: `address` and `address2` in one query that keeps their names apart
  still work.

### Security

- The `_in` and `_nin` filter operators wrote their values into the SQL text, so a crafted value
  changed the statement. It applied to a number field with either operator, to a boolean field with
  `_in`, and to a text field on MySQL and MariaDB. Any caller who can read the collection could send
  it, anonymous callers too where a collection is public, through REST, `POST .../query` and GraphQL,
  and inside `deep`, `_some`/`_none`, facet and aggregate filters. It could return rows that a filter
  or soft deletion hides, read other tables, and run further statements. This was reproduced on
  SQLite, PostgreSQL, MySQL and MariaDB; SQL Server was not tested.
- The ids of a many-to-many write reached the same lookup when an array mixed numbers and text. The
  caller needed write permission on the collection that declares the relation, not on the target.
- Every release from 0.7.0, the oldest tag, is affected; the lookups date from the filter translator
  itself. Upgrading fixes it. No configuration change closes it.
- The `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` packages move from 10.0.14 to 10.0.15.
  `Microsoft.AspNetCore.WebUtilities` 10.0.14 and earlier is affected by GHSA-x33c-w48q-qrgc (High),
  an ASP.NET Core denial-of-service advisory. NuGet audit fails the restore of 0.30.0 and earlier on
  it.

## 0.30.0 — 2026-11-10

> [!CAUTION]
> **Breaking**
>
> - The shipped `Serilog:WriteTo` entries are gone: the host adds the Console and File sinks in code,
>   from the new `Struo:Logging:ConsoleEnabled` (default `true`), `Struo:Logging:ConsoleFormat`
>   (`Text`, the default, or `Json`) and `Struo:Logging:FileEnabled` (default `true`). The default
>   output is unchanged. The keys cover format and on/off only. A fork that changed a Console
>   or File setting these keys don't cover (template, path, rolling) sets the matching `Enabled` key to
>   `false` and adds its own sink under
>   `Serilog:WriteTo`, which loads on top of the built-in ones. Any `Serilog:WriteTo:0` or `:1`
>   override of the old entries, in a settings file or as `Serilog__WriteTo__0__...` in the
>   environment, must be removed: one that sets only `Args` stops startup with
>   `The configuration value in Serilog:WriteTo:<n>:Name has no 'Name' element`, and one that sets a
>   `Name` adds one more sink beside the built-in one.
> - A GraphQL filter on a `long` field takes `LongFilter` instead of `IntFilter`; in core this is the
>   `size` field of `file`. Its operands are `Long`, so a value above 2^31 - 1 filters instead of
>   failing. A client that declared such a filter variable as `IntFilter` must declare `LongFilter`.
>   `LongFilter` is a reserved GraphQL type name, so a collection named `longFilter` is refused at
>   startup.
> - `POST /api/items/{collection}/{id}/revisions/{n}/revert` answers `400` `INVALID_VERSION`, not
>   `400` `VALIDATION`, for a `?version=` that is not an integer. An empty `?version=` and a `version`
>   given twice (`?version=1&version=2`) are refused the same way; an empty one used to read as no
>   version, so a client that sent it to mean "no version" must omit the parameter.
> - `GET /api/users/{id}/effective-permissions?roles=...`, the preview of an unsaved role selection,
>   needs write on `user` instead of read. A read-only caller gets `403` `FORBIDDEN`; the call without
>   `?roles=` still needs only read.

### Changed

- A GraphQL `Int`, `Long` or `Float` input that cannot be coerced is a client error with a stable
  code instead of `INTERNAL_SERVER_ERROR` or a bare type error: a `limit`, `offset` or
  `revisionNumber` out of the 32-bit range, and any value of the wrong kind (`"abc"`, `true`, `1.5`)
  in an argument, a filter operand or an element of a list operand such as `in`, answer
  `BAD_USER_INPUT`, except a `version` literal, which answers `INVALID_VERSION`. None of them is
  logged as an unhandled resolver exception.
- A JSON request body over `Api:MaxJsonBodyBytes` answers `413` `PAYLOAD_TOO_LARGE` with the fixed
  message `Request body is too large.` on every path, REST and `/graphql`, declared length or
  streamed. The message no longer carries the limit; only a file upload over
  `Struo:Files:MaxUploadBytes` reports its limit, as `maxBytes`.
- A `/graphql` request that streams its body without a declared length, and whose body cannot be read
  for a reason other than its size, answers with the status of that failure, `400` or `408`, and one
  `BAD_USER_INPUT` error with the message `The request body could not be read.`, instead of GraphQL's
  own `400` error without a code.
- The password section on a user's page says its sessions and API access token are revoked, matching
  the wording used elsewhere for the token.
- The vendored sidebar `SidebarRail` and `SidebarTrigger` require a `label` prop; the English
  default is gone. A fork that mounts either without a label fails type-checking until it passes
  one.
- The sidebar brand button and the account button have no `aria-label`. Their accessible name is the
  visible text followed by a screen-reader-only purpose (", back to dashboard" and ", account menu"),
  and the account name and role are visually hidden, not removed, on narrow screens. The
  `shell.brandHome` and `user.account` locale keys are replaced by `shell.brandHomeHint` and
  `user.accountMenuHint`. The configured brand logo is decorative (`alt=""`) because the brand
  name always sits next to it as text.
- A live test whose backend has no connection configured, and a Redis or S3 test without its
  environment variables, shows as skipped instead of passing, and the skip reason names the missing
  variable or setting key. `Struo.Tests.Support` adds `LiveBackendFact`, `LiveBackendTheory` and
  `EnvironmentFact` for a fork's own live tests, and `LiveSkip` for the skip reasons they use.

### Fixed

- In the admin form, a non-default language whose only content is blank collection elements (a blank
  repeater row, a key-value pair with a blank key, an empty file id) counts as empty and is sent as
  `null` on update, like any other empty language.
- The collection and media list headings and the pager range stay blank until the first response
  supplies the total, instead of reading 0, and keep the last total while a refresh is in flight.
- In the media detail dialog, "Reload latest version" after a save conflict keeps the draft in the
  form until the fresh copy arrives and then swaps it in at once. If the reload fails, the draft, the
  conflict notice and its reload button stay.

## 0.29.2 — 2026-11-09

### Changed

- The backend and frontend test suites drop tests that could not fail or that repeated another test at
  the same layer, and strengthen the ones whose assertions missed the regression they are named for.
  Every derived test host is disposed, and a test that does not apply to the current platform or
  backend reports as skipped.

## 0.29.1 — 2026-11-09

### Fixed

- On PostgreSQL (`STRUO_TEST_BACKEND=PostgreSQL`), `SqlSugarScopeRetentionTests` passes. It drives
  200 requests, few enough that the unpooled test connections stay clear of connect timeouts.

## 0.29.0 — 2026-11-09

> [!CAUTION]
> **Breaking**
>
> - A write that would leave no active account in a super-admin role (deactivating, deleting or removing
>   the last one from the role) is refused with `409` `LAST_SUPER_ADMIN` instead of `409` `CONFLICT`, on
>   REST and GraphQL. A client that matched `CONFLICT` for this refusal must match `LAST_SUPER_ADMIN`; the
>   message is unchanged. `SuperAdminGuard.EnsureActiveSuperAdminAsync` throws the new
>   `LastSuperAdminException` instead of `ConflictException`.
> - A file upload over `Struo:Files:MaxUploadBytes` is refused with `413` `PAYLOAD_TOO_LARGE` instead of
>   `400` `BAD_USER_INPUT`, when the declared length is over the limit; streamed bytes over the limit were
>   already `413`. The error carries one `details` entry, `{"field":"file","message":"…","maxBytes":n}`;
>   `ValidationDetail` gains the optional `maxBytes`, and `PayloadTooLargeException` an optional field and limit.
>   `FileService.UploadAsync` throws `PayloadTooLargeException` instead of `QueryException` for an
>   over-limit length.

### Changed

- The admin words both refusals from the error code, in the UI language: a refused last-super-admin
  write shows one fixed sentence, and an upload over the limit shows the limit taken from `maxBytes`. A
  `413` from a reverse proxy, which has no error body, shows the same sentence without the size.
- The light theme's brand colour is darker, so white button text reaches the WCAG AA 4.5:1 contrast. Muted text is
  darker too, so it reaches 4.5:1 on the sidebar, its hover surface, cards and muted surfaces. The dark theme is
  unchanged.

### Fixed

- The `version` key of an update body is read ignoring case, like every other key. `{"Version":"abc"}`
  answers `400` `INVALID_VERSION` and `{"Version":<stale>}` answers `409` `VERSION_CONFLICT`; before,
  both were applied without the check. A body that carries the key in two different casings answers `400`
  `INVALID_VERSION`; the exact same name twice stays `400` `BAD_USER_INPUT`, like any repeated key.
- A GraphQL `Long` outside the 64-bit range is a client error, not `INTERNAL_SERVER_ERROR`: a literal in a
  `version` input field or `revert<X>` argument answers `INVALID_VERSION`; a variable, or any other
  `Long`, answers `BAD_USER_INPUT`. It is not logged as an unhandled resolver exception.
- Clearing every translatable field of the default locale on an item now saves: the optional fields are
  cleared instead of silently keeping their old values. Required fields still block the save.
- The media detail dialog's conflict notice says that saving again overwrites the other change, and offers a
  Reload latest button that discards the draft and loads the current file.
- A whitespace-only value, and rich text that holds only empty paragraphs or line breaks, counts as empty for
  a required field in the admin, and an empty rich text value is saved as null.
- Lists show placeholder rows while the first page loads instead of flashing the empty-list message.
- The record list's actions column has a localized header, also shown in the Columns menu, and the sidebar
  toggle's screen-reader label is translated.
- The admin's required and length checks speak the interface language, including the relation row messages.
  A failed save moves focus to the first invalid control, switching to the language tab that holds it, or to
  the error banner when the server reports no field. Every field type's control is marked `aria-invalid`
  and linked to its error text.
- The Chinese login messages say "電子郵件" instead of "Email"; a wrong email and a wrong password still give one
  identical sentence.
- On a user form, a caller without read on `role` no longer sees "No permissions" in the effective-permissions
  panel: it shows the permissions computed from the roles stored on the user. A relation that cannot be read
  says so in the interface language, and the panel says when the caller lacks permission to view the result.
- The disabled Locked button in the user list is described to assistive technology by the reason it cannot be
  cleared, not only by a tooltip.
- Changing a password says in its success message that the API access token is revoked, in a first-person form
  when the user changes their own password. The Chinese notes call it "API 存取權杖".

## 0.28.1 — 2026-11-07

### Fixed

- In the admin key-value field, a value that is not a string, number or boolean shows as an empty
  value, not `[object Object]`.

## 0.28.0 — 2026-11-07

> [!CAUTION]
> **Breaking**
>
> - System capabilities are removed. `ISystemCapabilitySource`, `IRoleCapabilityStore`, `SystemCapabilities`,
>   `SystemCapabilityCatalog`, the `RoleCapability` entity, `EffectivePermissions.HasCapability` and the
>   capability members of `IRolePermissionStore` and `RolePermissionData` are gone, and so are
>   `GET api/capabilities`, `GET`/`PUT api/roles/{id}/capabilities` and the `capabilities` field of
>   `GET api/auth/me`. The core migration `DropRoleCapabilities` (`202611060000`) drops the
>   `role_capabilities` table and every capability row in it; `migrate` or `Database:MigrateOnStartup`
>   applies it. A fork that registered a source or called `HasCapability` must express the permission
>   as a grant on a collection instead.
> - `GET api/login-locks?email=…` is removed. A login lock is read with `POST api/login-locks/query` and
>   needs read on the `user` collection, and `DELETE api/login-locks?email=…` needs write on it. The
>   `login.unlock` capability does not exist any more.
> - `user`, `role`, `permission` and `userRole` are ordinary collections: they no longer declare
>   `AdminOnly`. A role can be given read, write or delete on `user` and `role` in the permission matrix,
>   and the endpoints that were super-admin only now take those grants: `POST api/users`, resetting
>   another user's password, issuing and revoking an access token (write on `user`), reading a token's
>   state and `effective-permissions` (read on `user`), and the role permission endpoints (read and write
>   on `role`). `userRole` follows the grant of `user` and `permission` that of `role`; neither has a
>   matrix row, and a grant stored under either name is ignored. A caller who is not a super-admin gets
>   `403` for a super-admin account or role, and for assigning a super-admin role. See
>   [Chapter 17](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/17-roles-and-permissions) and [Chapter 13](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/13-rest-endpoints).
> - `Role.IsSuperAdmin` is read-only. No request can set or clear it: a body that carries it is accepted
>   and the field ignored. The seeded `admin` role is the super-admin role, and a role created through the
>   API never is one.
> - A super-admin role cannot be deleted (`409` `CONFLICT`), and the last active account in a super-admin
>   role cannot be removed from it, deactivated or deleted (`409` `CONFLICT`); the write is rolled back.
>   The `AdminOnly` attribute stays available to a fork for its own collections.
> - The seeded `public` role cannot be deleted, even by a super-admin (`409` `CONFLICT`). It is protected like
>   a super-admin role: a caller who is not a super-admin gets `403` when updating, restoring or reverting it,
>   changing its permission grants, or naming a role `public`, even with a grant on `role`.
>   A deployment that let a non-super-admin edit the public grants must give that work to a super-admin.
> - A JSON body that names the same top-level property twice is refused with `400` `BAD_USER_INPUT` on the
>   item create and update paths; a client that sent such a body must send each property once.

### Added

- `[CmsRelation(HelpText = "...")]` sets one help line for a relation. `/api/schema` carries it as the relation's
  `helpText` (`null` when unset) and the admin shows it under the relation input, for every interface.
- The user list has a Login lock column: one query per page and one button per account. It reads Not locked
  (disabled), Unlock (m:ss) for a caller who can clear the lock and confirms first, or a disabled Locked
  (m:ss); the time counts down each second, and the page is queried again when a lock runs out.

### Changed

- In the admin UI, the links editor of a `TagSelect` relation whose junction has payload fields or a
  `SortField` is one field: a single bordered box with a header row, one row per link and, as its last
  row, an outline "Add {target}" button; the generic description line above it is gone. Rows stack on a narrow screen, and the first row's up
  and the last row's down are greyed out.
- The admin sidebar footer shows the version and "Struo CMS", which links to the GitHub repository.

### Upgrade notes

A role that held `login.unlock` loses it with the table. To keep the same people able to clear login
locks, give their role read and write on `user` in the permission matrix; that also lets them manage
ordinary accounts, as [Chapter 17](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/17-roles-and-permissions) describes. The lock on a super-admin
account stays a super-admin's to clear.

## 0.27.0 — 2026-11-06

> [!CAUTION]
> **Breaking**
>
> - A JSON request body over `Api:MaxJsonBodyBytes` (default 4 MB) is answered with `413` and the error
>   code `PAYLOAD_TOO_LARGE`. It applies to every REST endpoint that takes JSON and to `POST /graphql`;
>   file uploads keep `Struo:Files:MaxUploadBytes`. A client that sends JSON bodies over 4 MB must raise
>   the key (`Api__MaxJsonBodyBytes`). See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration) and
>   [Chapter 12](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/12-rest-conventions).

### Added

- Every REST error envelope carries `error.traceId`, and every GraphQL error carries
  `extensions.traceId`: the request's trace id, which the request log and the error entries logged for
  that request record too. The console and file log sinks print it before each message. The admin UI
  shows it on a server fault (`5xx`), in the error message and in the detail line of an error toast.
  See [Chapter 12](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/12-rest-conventions) and [Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql).
- `Api:MaxJsonBodyBytes`, the JSON body cap above. It must be greater than 0, or startup fails.

### Fixed

- In the admin item editor, a text-like field that is `null` on the server and left empty stays
  `null` when you save other fields. A field you clear saves as an empty string.
- The API image upgrades its OS packages at build time, so fixes the base image has not picked up
  yet, such as the `apt` one, are in every build.

## 0.26.0 — 2026-11-05

> [!CAUTION]
> **Breaking**
>
> - `IPermissionGrantStore` and `IRoleCapabilityStore` each have a new member,
>   `Task DeleteForRoleAsync(Guid, CancellationToken)`; a fork's own implementation must add it to
>   compile.

### Added

- [Chapter 24](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/24-upgrading-from-0-8) says what to do when a fork has more than one database
  built before migrations: baseline all of them before adding fork migrations beyond the ones step 4
  writes for existing tables, because a migration added afterwards is recorded as applied, without
  running, on any database baselined later.
- [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment) says how to keep trusting a directly exposed admin container: change
  its nginx to forward `$scheme`. Without that change, do not list it as a trusted proxy, because its
  nginx passes on a client's `X-Forwarded-Proto`; the API then sees the nginx address for every
  client, and the per-IP login limit is shared by all of them.

### Changed

- A translatable field over its `MaxLength` answers `400` with `error.details` carrying `field` and
  `locale`, as the other translation errors do; the message text is unchanged. In the admin item
  editor, once a non-default locale tab holds content, its required fields show the asterisk, which the
  server requires of any locale that is sent. See [Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n) and
  [Chapter 12](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/12-rest-conventions).

### Fixed

- Deleting a role removes its permission and system-capability rows in the same transaction. Its
  user-role rows go with it through the `User.Roles` relation.

## 0.25.0 — 2026-11-05

> [!CAUTION]
> **Breaking**
>
> - A write that sends an `Email` or `Url` value failing its rule, or a top-level `Select` or `Radio`
>   value outside its options, answers `400 BAD_USER_INPUT` and writes nothing. This applies to
>   translation values and `Repeater` rows too. Stored values are not checked until a write sends that
>   field. A fork that stores relative paths in a `Url` field changes the field to `Text`.
> - The admin item editor sends every field on save, so an item that holds a value these rules reject
>   cannot be saved until that value is fixed, and reverting to a revision that holds such a value
>   fails too. This includes a user whose email does not meet the rule.
> - `POST /api/users` applies the `Email` rule to the normalized (trimmed, lowercased) email and
>   answers `400 BAD_USER_INPUT` for one that fails. SSO provisioning and login lookup are unchanged.
> - `translations` returns structured JSON for a translatable `Json` field, like a root `Json` field,
>   in REST, GraphQL and revision snapshots; stored text that is not valid JSON still comes back as the
>   raw string. A write stores every non-null value as its raw JSON text, so a string value is stored
>   as a JSON string. Stored values need no migration. Reverting to a revision taken before this
>   version stores such a string value verbatim, as it was stored then.

### Changed

- `Email` and `Url` values, and top-level `Select` and `Radio` values, are format-checked on every
  write, including translation values and `Repeater` child fields. An email needs one `@`, a local
  part, a dotted domain and no whitespace; a URL must be an absolute `http` or `https` address with
  a host and no whitespace; a `Select` or `Radio` value must equal one of its options. `null` and
  the empty string skip the check, and so does whitespace-only text in a `Required` field, which
  `Required` reports. See [Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types) and [Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n).

## 0.24.0 — 2026-11-05

> [!CAUTION]
> **Breaking**
>
> - `ILoginAttemptThrottle` has a new member, `Task<LoginThrottleState> GetStateAsync(string,
>   CancellationToken)`, which reads the lock without counting an attempt; a fork's own implementation
>   must add it to compile.
> - `RolePermissionData` has a third member, `Capabilities`; a fork's own `IRolePermissionStore` must
>   fill it, or no caller other than a super-admin holds a capability. `PermissionResolver` drops the
>   rows of the `public` role whatever the store returns.

### Added

- [Chapter 15](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/15-files-and-media) and [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment) cover the
  `Struo:Files:DefaultStatus` trade-off: with `published`, anyone who holds a file's id can read it;
  a deployment that stores sensitive files should set `draft`. Chapter 15 also says the `nosniff`
  header belongs to the API's own responses, not to the storage service's response behind a
  presigned redirect.
- System capabilities: action permissions a role holds that are not per-collection grants. The core
  defines `login.unlock`; a fork adds its own by registering an `ISystemCapabilitySource`. The core
  migration `CreateRoleCapabilities` (`202611040000`) creates `struo_role_capabilities`, so `migrate` or
  `Database:MigrateOnStartup` must run before the API starts, and `migrate:baseline` leaves it pending
  like `AddLanguageCodeUniqueIndex`. A super-admin sets a role's capabilities with
  `GET`/`PUT api/roles/{id}/capabilities` and lists the available ones with `GET api/capabilities`;
  `GET api/auth/me` carries the caller's `capabilities`. A super-admin holds every capability; the
  `public` role cannot hold any. See
  [Chapter 13](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/13-rest-endpoints) and [Chapter 17](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/17-roles-and-permissions).
- `GET`/`DELETE api/login-locks?email=…` read and clear an account's login lock, for a super-admin
  or a caller whose role holds `login.unlock`; the `email` is at most 255 characters, the length of
  the users table's `email` column. The answer is the same whether or not the email has an account,
  except that only a super-admin can clear the lock on a super-admin account (any other caller gets
  `403`). Each clear writes a log line naming the caller and target by id, never the email. The
  email is part of the URL, so access logs in front of the API record it. See
  [Chapter 13](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/13-rest-endpoints) and [Chapter 16](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/16-authentication).
- The admin UI sets a role's system capabilities in a System capabilities section on the role form
  (a new role asks to be saved first, the `public` role cannot hold any, and a super-admin role has
  no section), and has a Login locks page, in the System group of the sidebar for a super-admin or a
  holder of `login.unlock`, that looks up an email's lock and clears it. A user's edit page has the
  same lock panel for a super-admin. See [Chapter 16](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/16-authentication) and
  [Chapter 17](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/17-roles-and-permissions).
- `auth:unlock --email <email>` clears an account's login lock from the server when no administrator
  can sign in. With `Redis:ConnectionString` set it resets the count and exits `0`; without Redis the
  count lives in the API process, so the command says a restart clears it and exits `1`. A missing or
  over-long (more than 255 characters) `--email` exits `2`. [Chapter 16](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/16-authentication) lists
  the three ways to recover a locked account, and [Chapter 21](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/21-schema-and-upgrades) lists the
  command.
- In Production, startup logs a warning while an active user has the default bootstrap email
  `admin@admin.com`, and the seed logs one when it creates the bootstrap admin with that email. Both
  name the address and never a password. See [Chapter 16](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/16-authentication) and
  [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).
- In Production, startup logs one warning when a PostgreSQL, SQL Server or MySQL/MariaDB connection
  string does not validate the server's certificate (`SSL Mode` below `VerifyCA` on PostgreSQL and
  MySQL/MariaDB; `Encrypt` below `Mandatory`, or `TrustServerCertificate=True` unless `Encrypt=Strict`,
  which ignores it, on SQL Server) and the server is not local. The warning names the setting and never
  prints the connection string or a credential. The root `docker-compose.yml` triggers it. See
  [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).

## 0.23.0 — 2026-11-04

> [!CAUTION]
> **Breaking**
>
> - A REST update whose `version` is present, not `null`, and not an integer or an integer string
>   returns `400` `INVALID_VERSION` and writes nothing; it applies to a collection that carries a `version`. GraphQL
>   rejects such a value at the type layer. A client that sends one drops it or sends the integer it
>   read. An integer string such as `"3"`, `null` and an absent `version` are accepted. See
>   [Chapter 12](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/12-rest-conventions), [Chapter 13](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/13-rest-endpoints) and
>   [Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql).
> - A translation field value of the wrong shape for its sidecar property (a number, object or array
>   sent to a string field, a non-GUID string to a `Guid?` field) returns `400` `BAD_USER_INPUT` naming
>   the field and the locale, by the same rules as a root field. `null` clears the field. See
>   [Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n).
> - A locale named twice in one `translations` payload returns `400` and writes nothing, whether the
>   keys are identical, differ only in case, or one is `null`; GraphQL rejects an identical repeat the
>   same way. A client that repeats a locale sends it once. See
>   [Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n) and [Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql).
> - A list request whose `offset` is above `Query:MaxOffset` (default `100000`) returns `400` naming the
>   cap, in REST, `POST .../query` and GraphQL alike; a nested list's `offset` inside `deep` has the
>   same cap and the `400` names the relation. A client that pages deeper narrows the result set
>   with `filter`, or the operator raises `Query:MaxOffset`. See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration) and
>   [Chapter 10](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/10-query-basics).
> - `migrate:baseline` records the core migrations only up to and including `SeedCoreData`
>   (`202610080001`), the last one that matches the schema v0.8.x built; the sample's and a fork's
>   migrations are all recorded as before. A core migration newer than `SeedCoreData`, such as
>   `AddLanguageCodeUniqueIndex`, stays pending after the baseline and the next `migrate` applies it. A
>   database baselined by an earlier release is unaffected. See [Chapter 24](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/24-upgrading-from-0-8).

### Added

- `Struo:Files:S3:UseChunkEncoding` (default `true`): whether an S3 upload is signed as an `aws-chunked`
  stream. Set `false` for an S3-compatible service that rejects chunked uploads; the upload is then
  signed with the SHA-256 of the whole payload. `ChecksumMode` governs checksums only. See
  [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration) and [Chapter 15](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/15-files-and-media).
- The core migration `AddLanguageCodeUniqueIndex` adds a unique index on `code` in `struo_languages`.
  Whether the database treats codes that differ only in case as equal follows the column's collation:
  PostgreSQL and SQLite compare them as different, while the default collations of SQL Server, MySQL
  and MariaDB compare them as equal. The application rejects a case-insensitive duplicate on every
  backend. `migrate` or `Database:MigrateOnStartup` applies the migration. If the table holds two rows
  whose `code` the database treats as equal, the run stops at `202611030000` and the earlier
  migrations stay applied. Before upgrading, list the `language` collection in the admin UI or the
  REST API and look for such pairs; on SQL Server, MySQL and MariaDB that includes codes that differ
  only in case. Delete the extra row instead of renaming it, because translation rows refer to the
  code and keep pointing at the old one. Keep the row that is enabled or default, then run `migrate`
  again. See [Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n) and [Chapter 21](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/21-schema-and-upgrades).

### Fixed

- `/health/ready` reads one row of the `struo_languages` table, with a command timeout equal to
  `Database:ReadinessTimeoutSeconds`, instead of checking the connection state. A stopped database
  or a missing `struo_languages` table answers 503 on the first call, not after the pooled
  connections are gone. See [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).
- A presigned file URL uses the scheme of the configured `Struo:Files:S3:Endpoint`: an `http://`
  endpoint yields `http://` URLs, any other endpoint `https://`. See [Chapter 15](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/15-files-and-media).

## 0.22.0 — 2026-11-03

> [!CAUTION]
> **Breaking**
>
> - A password change, by the user or by a super-admin, revokes that user's API access token. An
>   integration that authenticates with the token needs a newly issued one. A fork that implements
>   `IUserAccountStore` makes `SetPasswordAsync` clear the token in the same write. See
>   [Chapter 16](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/16-authentication).
> - In Production and every other environment where the cookie is always `Secure`, the default session
>   cookie name is `__Host-struo.session` (it was `struo.session`). Users sign in once more after the
>   upgrade; a deployment that sets `Auth:Cookie:Name` is unaffected. See
>   [Chapter 25](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/25-after-forking).

### Added

- `DataProtection:Certificate:Path` and `Password` encrypt the DataProtection key ring with a PFX
  certificate, in Redis and in the key-ring directory alike. `Certificate:Previous` lists earlier
  certificates that only decrypt, and `DataProtection:RequireKeyProtection` stops startup in every
  environment when no certificate is configured. See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration) and
  [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).
- In Production with `Redis:ConnectionString` set, startup logs one warning when
  `DataProtection:Certificate:Path` is empty and one when the connection string has no password.
  See [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).

### Changed

- `Struo.Api`'s `AssemblyVersion` is fixed at `1.0.0.0` because certificate-encrypted keys record it;
  the product and file versions follow `Version` as before. A fork keeps the assembly name,
  `Struo.Api.Auth.CertificateKeyDecryptor` and that line unchanged. See
  [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).

## 0.21.0 — 2026-11-03

> [!CAUTION]
> **Breaking**
>
> - A revert deletes the enabled non-default locales the item has but the snapshot lacks, so the
>   translations match the snapshot. A client that relied on a revert leaving such a locale in place
>   loses its translation row. See [Chapter 9](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/09-revisions-and-trash).
> - A cleared rich text field is saved as `null`. A fork whose rich text column is `NOT NULL` fails
>   that save. See [Chapter 6](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/06-field-types).
> - `IItemRepository.SyncTranslationsAsync` takes a `TranslationSyncRequest`, which also carries the
>   locales to delete, in place of the separate arguments. A fork that implements `IItemRepository`
>   updates its implementation.

### Added

- CI has a new `e2e` job that starts the Compose stack and runs the Playwright `core` project against
  it; the `sample` project is not run by CI. The specs take `E2E_BASE_URL` to target an already
  deployed stack. See [Chapter 22](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/22-testing).
- An item update deletes a whole locale's translation when the locale's value in `translations` is
  `null`. The default locale cannot be deleted and fails with a `400`; a locale with no stored row
  is skipped. See [Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n).
- In GraphQL, `fields: null` on a translation input entry deletes the locale on update, with the
  same rules; `fields` is nullable on that input. See [Chapter 14](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/14-graphql).

### Fixed

- A locale whose only values are empty lists, empty objects or empty rich text is not counted as
  filled. One content rule decides locale completeness and which locales a save sends. See
  [Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n).
- A cleared rich text field is saved as `null`; see Breaking above.
- Clearing a non-default locale that had content deletes it on save in the admin SPA. The default
  locale is never sent as `null`. See [Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n).
- A revert that fails with a `409` shows a dedicated notice with a reload action only, and leaves the
  form's contents and version untouched. See [Chapter 9](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/09-revisions-and-trash).

## 0.20.1 — 2026-11-02

### Added

- [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment) and [Chapter 15](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/15-files-and-media) cover multi-replica
  deployments: more than one replica must use the `s3` files backend, and the image-transform cache
  is kept once per replica on its local disk, so total disk use is `CacheMaxBytes` times the number
  of replicas.

## 0.20.0 — 2026-11-02

### Added

- Editing a user in the admin UI now has an "Access token" section where a super-admin can issue,
  regenerate or revoke the token and see when it was issued and last used. The raw token is shown
  once after issuing, with a copy button; regenerating and revoking ask for confirmation first.
  `GET /api/users/{id}/access-token` is new, readable by a super-admin only, and its
  response never contains the token or its hash. The last-used time is written at most once a
  minute. See [Chapter 16](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/16-authentication) and [Chapter 13](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/13-rest-endpoints).
- [Chapter 16](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/16-authentication) recommends a dedicated account with a least-permission role for
  an automation's token.

## 0.19.1 — 2026-10-30

### Added

- [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment) explains that `SSL Mode` defaults to `Prefer` when unset: the connection
  is encrypted without certificate validation if the server offers TLS, and falls back to plaintext if not.
- [Chapter 22](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/22-testing) recommends `GSS Encryption Mode=Disable` on the PostgreSQL test connection,
  so tests that wait under a timeout do not time out when many connections are opened.

## 0.19.0 — 2026-10-30

> [!CAUTION]
> **Breaking**
>
> - With `Struo:Cors:AllowedOrigins` set, the session cookie is `SameSite=Lax` (it used to be
>   `SameSite=None`); `Secure` stays forced to `Always`. A deployment where the admin and the API
>   are on the same site, such as sibling subdomains of one registrable domain (`admin.example.com` and
>   `api.example.com`), keeps working.
>   A deployment on different registrable domains, which relied on `SameSite=None`, can no longer
>   sign in; that setup is not supported. See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration) and
>   [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).
> - `Oidc:ReturnUrlDefault` must be a site-relative path starting with `/`, or an absolute URL whose
>   origin is listed in `Struo:Cors:AllowedOrigins`. Any other value stops startup with an error naming
>   the key, whether or not CORS is configured.

### Added

- OIDC `returnUrl` and `Oidc:ReturnUrlDefault` accept an absolute URL when its origin is listed in
  `Struo:Cors:AllowedOrigins`. An entry is matched the way the CORS policy matches it, so write exact
  origins such as `https://admin.example.com`.
- A failed or denied external sign-in returns to `/login?error=<code>` on the admin's origin: the
  approved `returnUrl`'s origin, else an absolute `Oidc:ReturnUrlDefault`'s, else a relative
  `/login`. Without CORS origins the redirect stays relative.
- When the API base URL points at another origin than the page, the SPA sends its own full URL as the
  SSO `returnUrl`.
- [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment) has a section on hosting the admin SPA on a static host, with a
  `_headers` example that mirrors the headers of the nginx image.

## 0.18.0 — 2026-10-30

> [!CAUTION]
> **Breaking**
>
> - The PostgreSQL driver is upgraded: Npgsql is now referenced directly at 10.0.3, where it used to
>   come in as 5.0.18 through SqlSugarCore. `SSL Mode=Require` only encrypts and no longer validates
>   the server certificate. `Trust Server Certificate` has no effect, and `Root Certificate` does not
>   turn validation back on under `Require`. A deployment that relied on `Require` for certificate
>   validation must switch to `SSL Mode=VerifyFull`, plus `Root Certificate=/path/to/ca.crt` when the
>   server's certificate comes from a private CA or the hosting provider's own CA. See
>   [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).

### Changed

- Without Kerberos, `GSS Encryption Mode=Disable` is recommended in the PostgreSQL connection
  string. Otherwise the driver tries GSS encryption first on every new physical connection, which
  adds latency. See [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).

## 0.17.0 — 2026-10-29

> [!CAUTION]
> **Breaking**
>
> - An item update merges `translations` per field instead of replacing each locale's row. A field the
>   request leaves out keeps its stored value, where it used to fall back to the property default. A
>   client that cleared a field by omitting it must send an explicit `null`. This applies to
>   `PUT /api/items/{collection}/{id}` and to the GraphQL `update<X>` mutation. A required
>   translatable field is judged on the stored and sent values together, so an update no longer has to
>   resend it for a locale that already holds it. See [Chapter 7](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/07-i18n).
> - `IItemUseCases.RevertAsync` gains `long? expectedVersion = null` before `CancellationToken ct`, and
>   `IGraphQlDataSource.RevertAsync` gains a required `long? expectedVersion` before `ct`. A fork that
>   implements either interface must add the parameter (a custom `IItemUseCases` can ignore it or pass it
>   on to `ItemService`). A caller that passes `ct` as the fourth positional argument to
>   `IItemUseCases.RevertAsync` must pass `ct: ct` or insert the version (`null` for none) before it. The HTTP
>   and GraphQL wire contract is unchanged for existing clients.
> - The core seed no longer generates a bootstrap admin password, in any environment, and no password
>   is logged any more. Creating the admin now requires `Auth:BootstrapAdmin:Password`
>   (`Auth__BootstrapAdmin__Password`); an empty value makes `migrate`, `migrate:preview` and a
>   `Database:MigrateOnStartup` start fail with an error that names that key, on a database where the
>   seed has yet to run. `docker-compose.yml` now requires `STRUO_ADMIN_PASSWORD` and refuses to start
>   without it. Set the password before the next `migrate` or `docker compose up`. A fork's own test
>   hosts that run the core migrations need to supply one too. The default email `admin@admin.com` is
>   kept; change it. See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration) and [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment).

### Added

- A revert accepts the item version the caller last saw: `POST /api/items/{collection}/{id}/revisions/{n}/revert?version=<n>`
  over REST, and an optional `version: Long` argument on the `revert<X>` GraphQL mutation. A stale version
  returns `409 VERSION_CONFLICT` and writes nothing; without a version the revert behaves as before. See
  [Chapter 9](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/09-revisions-and-trash).
- A missing required translation carries `error.details`, one `{ field, message, locale }` entry per
  missing field per locale (`extensions.details` over GraphQL). The `message` text and the
  `BAD_USER_INPUT` code are unchanged. See [Chapter 12](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/12-rest-conventions).
- `DataProtection:ApplicationName` (default `StruoCMS`, must not be blank). With `Redis:ConnectionString`
  set, the DataProtection key ring (authentication cookie, antiforgery tokens, OpenID Connect
  correlation cookies) is stored in Redis under the key `DataProtection-Keys`, so a request that lands
  on another replica no longer signs the user out. Without Redis the key ring stays in the default file
  location. See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration).
- `Database:ReadinessTimeoutSeconds` (default `3`, range 1-60): `/health/ready` reports the database
  unhealthy (503) when the probe has not answered in that time, instead of waiting for the driver
  connect timeout. See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration).
- `Struo:Files:S3:ChecksumMode` (`WhenRequired` default, or `WhenSupported`): whether the S3 client adds a
  checksum to every request and checks one on every response, or only where the operation demands it.
  Some S3-compatible services reject the checksums the client would otherwise send. Any other value stops
  startup when `Backend=s3`. See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration) and [Chapter 15](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/15-files-and-media).
- `ForwardedHeaders:ForwardLimit` (default `1`, at least 1): the number of proxies between the client and
  the API. Behind a load balancer and nginx set `2`, so the API sees the client instead of the load
  balancer. See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration).

### Changed

- S3 uploads and downloads no longer add or validate checksums unless the operation requires one
  (`Struo:Files:S3:ChecksumMode` now defaults to `WhenRequired`). Before, every S3 deployment sent a
  checksum on each upload and validated it on each download. Set `ChecksumMode` to `WhenSupported` to
  restore that behaviour.
- The DataProtection application name is now set explicitly (`DataProtection:ApplicationName`, default
  `StruoCMS`), which differs from the name ASP.NET Core derived before. The first deploy of this version
  signs every user out once, with or without Redis; nothing needs doing beyond signing in again.

### Fixed

- The admin edit view loaded only the default locale, so every other tab opened empty and saving
  one of them overwrote the stored translation. The view now loads every locale.
- A validation error on a non-default locale was invisible. The form now validates each locale that
  holds content, shows the error on that locale's tab, marks the tab, and jumps to the first tab with
  an error. The default locale is always validated.
- A revision revert from the admin could overwrite a concurrent edit. It now sends the loaded item
  version, and a stale one shows the usual conflict banner.
- The admin app no longer drops the session when `GET /api/auth/me` fails with anything other than a 401
  (a network error, a 5xx, a timeout). At boot such a failure shows a "cannot connect" screen with a Retry
  button instead of the sign-in page; there is no automatic retry.

## 0.16.0 — 2026-10-29

### Changed

- The backend tests are split into separate projects. `tests/Struo.Tests.Support` is a class library with
  the shared helpers (`StruoApiFactory`, `TestBackend`, `TestHostEnvironment`, `StruoTestFramework`) in
  the namespace `Struo.Tests.Support`. `tests/Struo.Tests.Template` holds the template's own
  repository guards, the documentation conventions, the template invariants and the CI, Docker and
  health conventions, and a fork can delete it. `tests/Struo.Tests` keeps the core tests. Each test
  project that hosts the API pins its content assemblies from a `[ModuleInitializer]` that calls
  `TestHostEnvironment.Pin`; see
  [Chapter 22](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/22-testing) and [Chapter 25](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/25-after-forking). A fork that edited files under
  `tests/Struo.Tests/Support`, `Documentation` or `Template` gets a one-time merge conflict on the
  moved files: apply the edit to the file's new location. The Support library's public API is what a
  fork's tests depend on, and later changes to it are listed here.
- The core tests run on test-only fixture collections instead of the sample. `tests/Struo.Tests.Fixtures`
  declares them with an `fx` prefix (`fxArticle`, tables `fx_*`) and its own migration, and no shipped
  host registers it. The sample's own tests moved to `samples/Struo.Sample.Blog.Tests`, next to the
  sample. Removing the sample no longer touches `tests/`: follow
  [Chapter 23](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/23-sample-walkthrough). The Playwright config adds the `sample` project only while
  `frontend/e2e/sample/` exists. A fork that already deleted or edited the sample's tests under
  `tests/Struo.Tests` gets a one-time merge conflict. On a conflict this change causes (a file under
  `tests/Struo.Tests` that your fork deleted or edited because of the sample), take upstream's
  version: those files now run on the fixtures, and the pin in `Support/ContentAssemblyEnvBootstrap.cs`
  and the `Struo.Tests.Fixtures` `ProjectReference` in `Struo.Tests.csproj` must stay, or the suite
  fails and its tests reach your development Redis and OIDC providers. Only the sample's own tests,
  which moved to `samples/Struo.Sample.Blog.Tests`, may stay deleted. See [Chapter 22](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/22-testing) and
  [Chapter 23](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/23-sample-walkthrough).

## 0.15.0 — 2026-10-28

> [!CAUTION]
> **Breaking**
>
> - The `ItemService` constructor changed. The `IUserSessionRevocationService`, `ILanguageCollectionRules`,
>   `IUserCredentialStore` and `IFileLifecycle` parameters are gone, and it takes
>   `IEnumerable<IItemWriteInterceptor>? interceptors = null` and
>   `IEnumerable<ICollectionDeleteHandler>? deleteHandlers = null` at the end. The core's rules for the
>   `file`, `user` and `language` collections moved into registered interceptors and a delete handler.
>   DI builds `ItemService` for you, so a fork only notices if it constructs `ItemService` itself, for
>   example in tests: pass the interceptors and handlers it needs (or none) instead of the removed
>   services. See [Chapter 18](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/18-extension-points).
> - Creating an item in a collection that is not creatable now answers `400` `BAD_USER_INPUT` with
>   `Items cannot be created in collection '<name>' through the generic items API.` The messages that
>   named `POST /api/files` and `POST /api/users` are gone, so a client that matched on them must match
>   the code or the new text. `/api/schema` gains a `creatable` flag on every collection.
> - The admin UI's `NON_CREATABLE_COLLECTIONS` constant is gone, and `createRouteGuard` takes a second
>   `creatable` parameter. A fork that added a collection to the constant must set `Creatable = false` on
>   the collection instead. `ItemDeserializer.Deserialize` is gone too: `DeserializeForCreate` replaces
>   it and no longer checks scalar Required fields, which `ItemService` now checks after
>   `BeforeWriteAsync`. A fork that called `Deserialize` directly must check its scalar Required fields itself, because `EnforceRequiredFields` is internal.
> - `CmsFieldAttribute.Display`, `CmsRelationAttribute.DisplayColumns` and `CmsRelationAttribute.MaxDepth`
>   are removed. They were `[Obsolete]` since 0.14.0 and nothing read them. A collection that still sets
>   one fails to build: delete the argument.

### Added

- `IItemWriteInterceptor` lets a fork add business rules to item writes without editing `ItemService`:
  `BeforeWriteAsync` (outside the transaction, after the body is merged), `InTransactionAsync` (inside
  it, a throw rolls back) and `AfterCommitAsync` (after the commit, before listeners are notified). It
  sees create, update, revert, trash, restore and purge through an `ItemWriteContext`. Interceptors run
  in registration order, core ones first. The dedicated endpoints and the children of a cascaded purge do
  not run them. See [Chapter 18](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/18-extension-points).
- `ICollectionDeleteHandler` replaces the generic trash and purge of a collection, for deletes with side
  effects of their own. The core's `file` collection uses one.
- `[CmsCollection(Creatable = false)]` makes the generic items API refuse to create rows of a collection.
  The core sets it on `file` and `user`. The admin UI reads `creatable` from `/api/schema` to hide the
  New button. See [Chapter 5](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/05-collections).

### Changed

- On create, a body that breaks both a validator or `MaxLength` rule and a scalar Required field now
  reports the validator error first, the same as an update does. The Required check runs after
  `BeforeWriteAsync`, so an interceptor can fill a scalar Required field such as a slug.
- On update and revert of a `user`, the email normalization and uniqueness check runs before the
  Required check, not after it.
- The user session revocation after a `user` delete now runs before the change listeners are notified,
  not after.

## 0.14.0 — 2026-10-27

> [!CAUTION]
> **Breaking**
>
> - `Program.cs` no longer holds the host composition. Service registration, the rate limiters, the
>   request pipeline and the startup checks moved into `Struo.Api` behind two calls,
>   `builder.AddStruoCms()` and `app.UseStruoCmsAsync()`. `Program.cs` is now a short file that your
>   fork owns: upstream does not change the composition inside it, and the file itself is yours to edit.
>
>   If your fork edited the old `Program.cs`, take the new one from this release and move your own
>   registrations after `AddStruoCms()`; a registration made there wins over the core default. Add
>   configuration sources before the call. The core registers `ISearchProvider`, `IItemChangeNotifier`,
>   `IHtmlSanitizer`, `IPasswordHasher`, `IFileAccessPolicy` and `IFileStorage` with `TryAdd`, so a
>   registration made before `AddStruoCms()` is kept for those too.
>   Before:
>
>   ```csharp
>   builder.Services.AddStruoInfrastructure();
>   builder.Services.AddStruoMetadata(builder.Configuration, typeof(Program).Assembly);
>   builder.Services.AddStruoData();
>   // ... the rest of the registrations, the rate limiters, then:
>   builder.Services.AddScoped<ISearchProvider, MySearchProvider>();
>   var app = builder.Build();
>   app.UseStruoForwardedHeaders();
>   // ... the rest of the pipeline, the migration gate, the migration-CLI branch
>   await app.RunAsync();
>   ```
>
>   After:
>
>   ```csharp
>   var cli = MigrationCli.Parse(args);
>   var builder = WebApplication.CreateBuilder(cli.HostArgs);
>
>   builder.AddStruoCms();
>   builder.Services.AddScoped<ISearchProvider, MySearchProvider>();
>
>   var app = builder.Build();
>   if (await app.TryRunStruoCommandAsync(cli)) return;
>   await app.UseStruoCmsAsync();
>   await app.RunAsync();
>   ```
> - `IHtmlSanitizer`, `IPasswordHasher`, `IFileAccessPolicy` and `IFileStorage` are registered with
>   `TryAdd`. A fork that registered its own implementation before `AddStruoCms()` now keeps it; before,
>   the core default won over a registration made that early.
> - The `AuthSchemes.SessionCookieName` constant is gone. A fork that edited it (as Chapter 25 used to
>   say, for `__Host-struo.session`) must set `Auth:Cookie:Name` instead, for example
>   `Auth__Cookie__Name=__Host-struo.session`; if the merge takes the upstream file without that, the
>   cookie silently goes back to `struo.session`. Code that read the constant resolves `SessionCookieName`
>   and reads its `Value`, or uses `SessionCookieName.Default`. A `__Host-` or `__Secure-` name now needs
>   a cookie that is always `Secure`: set `Auth:Cookie:RequireSecure` to `true` wherever it is not already
>   `Always`, Development included, or startup fails.
> - Setting `CmsFieldAttribute.Display`, `CmsRelationAttribute.DisplayColumns` or
>   `CmsRelationAttribute.MaxDepth` fails the build: they are now `[Obsolete]`, and the template's
>   `TreatWarningsAsErrors` turns the warning into an error. Delete the property from your collections; it
>   never had an effect.

### Added

- `GraphQl:MaxExecutionDepth` (12), `GraphQl:MaxFieldCost` (150) and `GraphQl:MaxTypeCost` (150) set
  the GraphQL depth and cost limits. Each must be greater than 0, or startup fails with a message
  naming the key. The defaults are unchanged.
- `ConfigureGraphQl` on the `AddStruoCms()` callback gives a fork HotChocolate's builder to add its
  own types and root fields. A name that clashes with the generated schema fails startup with a
  `GraphQL name collision` message. See [Chapter 18](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/18-extension-points).
- `Struo:Files:Backend=custom` lets a fork supply its own `IFileStorage`, registered after
  `AddStruoCms()`. The core builds no storage in that mode and skips the Local and S3 validation;
  startup fails with a message naming the key when no `IFileStorage` is registered. A fork may also
  replace the `local` or `s3` storage, since the core now registers its default with `TryAdd`.
- `IFileStorage.Describe()` has a default (the type name) and is implemented by the local and S3
  backends. `files:sweep` prints it after `storage:`: the root path for local, the bucket and endpoint
  host for S3, never a credential. See [Chapter 18](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/18-extension-points).
- `StruoDomainException` (in `Struo.Domain`) is a base class for a fork's own client-facing errors: a
  code, a 400 to 499 status and a message. REST and GraphQL return them unchanged. A status outside 400
  to 499 throws when the exception is constructed. See [Chapter
  12](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/12-rest-conventions#your-own-error-codes).
- A pending migration older than the highest applied one (a branch merged late) is flagged: `migrate`
  and a startup that applies migrations log a warning, `migrate:status` marks the row `(out of order)`,
  and a startup with `MigrateOnStartup` off logs the warning before it refuses on the pending migration.
  The migration is still applied; exit codes are unchanged. See [Chapter 21](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/21-schema-and-upgrades).
- `Auth:Cookie:Name` sets the session cookie's name (default `struo.session`); the CSRF guard and
  session rotation follow it. Startup fails, naming the key, for a name that is not a valid cookie name,
  a `__Secure-` or `__Host-` name on a cookie that is not always `Secure`, or a `__Host-` name on a
  cookie with a `Domain` or a `Path` other than `/`. See [Chapter 4](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/04-configuration) and [Chapter
  25](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/25-after-forking).

### Security

- Session rotation hid the session cookie on sign-in by an exact-case match, while the cookie handler
  reads cookies case-insensitively, so a planted `STRUO.SESSION=` cookie was renewed as a session
  instead of being discarded (session fixation). The match is now case-insensitive.

### Deprecated

- `CmsFieldAttribute.Display`, `CmsRelationAttribute.DisplayColumns` and `CmsRelationAttribute.MaxDepth`
  are marked `[Obsolete]`. Nothing reads them; setting one produces a compiler warning, which the
  template's `TreatWarningsAsErrors` makes a build error, and they are removed in the next minor
  version. Delete them from your collections.

## 0.13.1 — 2026-10-27

### Changed

- A SQL Server database needs `READ_COMMITTED_SNAPSHOT` on. Run
  `ALTER DATABASE [your_database] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE` once, with
  no other connection open to the database; Azure SQL Database has it on by default. When it is off,
  startup logs one warning that names the database and the statement to run. Startup still
  succeeds. See [Chapter 20](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment#sql-server-turn-on-read-committed-snapshot).

### Fixed

- Concurrent creates of an item with translations failed with a deadlock on MySQL, MariaDB and SQL
  Server, and the API answered 500. A create no longer deletes translation rows before inserting
  them, which was the cause on MySQL and MariaDB; on SQL Server the cause was the default locking
  isolation, covered by the setting above.
- Concurrent updates of different items of a collection with translations failed with a deadlock on
  SQL Server, and occasionally on MariaDB. An update now replaces each stored translation row in
  place, or inserts a row for a new locale, instead of deleting and re-inserting it, which removes the
  MariaDB case; on SQL Server the updates succeed with `READ_COMMITTED_SNAPSHOT` on.

### Security

- The admin image runs `apk upgrade` in its runtime stage, so each build picks up Alpine package
  fixes published after the `nginx-unprivileged` base image was built (brotli-libs CVE-2026-111497,
  curl/libcurl CVE-2026-92392 at the time of this release). The container still runs as uid 101.

## 0.13.0 — 2026-10-22

> [!CAUTION]
> **Breaking**
>
> - The `Oidc` section of `appsettings.json` has a new shape: shared `Oidc:ReturnUrlDefault`, plus one
>   entry per identity provider under `Oidc:Providers:{id}` (id: lowercase letters, digits, hyphens).
>   The per-provider keys are `Enabled`, `DisplayName`, `Icon`, `Order`, `Authority`, `ClientId`,
>   `ClientSecret`, `CallbackPath`, `Scopes`, `Prompt`, `RequireEmailVerified`, `AllowedTenantId` and
>   `AllowedEmailDomains`. Move your settings under a provider id, and rename the secret's environment
>   variable the same way (`Oidc__ClientSecret` becomes `Oidc__Providers__microsoft__ClientSecret`;
>   the user-secrets or `appsettings.Development.json` key `Oidc:ClientSecret` becomes
>   `Oidc:Providers:microsoft:ClientSecret`).
>   The old flat keys directly under `Oidc` are ignored; a startup warning lists the ones found.
>   Before:
>
>   ```json
>   "Oidc": {
>     "Enabled": true,
>     "Authority": "https://login.microsoftonline.com/<tenant-id>/v2.0",
>     "ClientId": "<client-id>",
>     "AllowedTenantId": "<tenant-id>"
>   }
>   ```
>
>   After:
>
>   ```json
>   "Oidc": {
>     "Providers": {
>       "microsoft": {
>         "Enabled": true,
>         "DisplayName": "Microsoft 365",
>         "Icon": "microsoft",
>         "Authority": "https://login.microsoftonline.com/<tenant-id>/v2.0",
>         "ClientId": "<client-id>",
>         "CallbackPath": "/signin-oidc",
>         "AllowedTenantId": "<tenant-id>"
>       }
>     }
>   }
>   ```
> - Code-level renames for forks that compile against them: `appConfigStore.oidcEnabled` becomes
>   `oidcProviders`; `AuthSchemes.Oidc` becomes `AuthSchemes.OidcFor(id)`, so scheme names are
>   `oidc-{id}`; the flat properties of `OidcOptions` move to `OidcProviderOptions` under
>   `OidcOptions.Providers`; `OidcWiring.ResolveLocalPrincipalAsync` takes a `providerId` argument.
> - `GET /api/auth/login/oidc` is replaced by `GET /api/auth/login/oidc/{provider}`, which returns `404`
>   for an unknown or disabled provider.
> - `GET /api/config` no longer returns `oidcEnabled`; it returns `oidcProviders`, an array of
>   `{ id, displayName, icon }` in button order.
> - The default callback path is per provider: `/signin-oidc-{id}` instead of `/signin-oidc`. The shipped
>   `microsoft` entry sets `CallbackPath` to `/signin-oidc`, so a registered Entra redirect URI keeps
>   working, and the shipped `google` entry uses `/signin-oidc-google`. A provider entry without
>   `CallbackPath` uses `/signin-oidc-{id}`; register that redirect URI at the identity provider, or set
>   `CallbackPath` to the path already registered. Each provider needs its own path. Each provider also
>   gets its own sign-out paths, `/signout-callback-oidc-{id}` and `/signout-oidc-{id}`; register the
>   sign-out callback again if you use it. A reverse proxy in front of the API must forward these paths;
>   the admin image's nginx and the Vite dev server already do.
> - An enabled provider whose `Authority` is Google (`https://accounts.google.com`) must set a non-empty
>   `Oidc:Providers:{id}:AllowedEmailDomains`, or startup fails with an error naming that key. Google has
>   no tenant to pin, and without a domain any Google account could sign in and get a new account.

### Added

- Several sign-in providers at once. The login page shows one button per enabled provider, ordered by
  `Order`, then id, and each button starts that provider's own sign-in.
- A Google preset: a disabled `google` entry ships in `appsettings.json`, with
  `Authority` `https://accounts.google.com` and `RequireEmailVerified` on.
- An SSO icon registry in `frontend/src/lib/ssoIcons.ts`. A provider's `Icon` token selects the mark
  (`microsoft` and `google` are built in, anything else shows a key icon), and a fork adds its own by
  editing that file.
- After signing in, the admin returns to the page that was requested. Opening a deep link while signed
  out, or having the session end mid-work, now lands on that page once you sign in again (password or an
  external provider); only a same-origin path is honoured, anything else falls back to the dashboard.

### Fixed

- Some admin UI text stayed in English when the interface language was Chinese. The Yes/No and
  item-count values in list columns, the related-items messages, the upload-failed message, the
  rich-text colour menu (button, swatches, custom colour and clear), the screen-reader "Close" label
  on dialogs and drawers, the mobile sidebar's screen-reader title and description, and the generic
  "Request failed" message shown when the server returns no readable error now follow the chosen
  language. The browser tab title reads "StruoCMS" before the site name loads.
- A failed logout request left the user stranded in the admin. Logout now always ends on the login
  page, clears the per-user data held in the browser, and the login page says so when the server
  could not confirm the sign-out; a `401` (no session left to end) counts as success.
- An expired session could trap an open edit form behind its unsaved-changes prompt. When the
  server rejects a request because the session ended, the admin now goes straight to the login page
  with a "session expired" notice, dropping unsaved edits instead of asking about them, and returns
  to the same page after sign-in. A wrong password or a signed-out visit behaves as before.
- The media details dialog could save one file's title, alt text and status onto another: switching
  files quickly let a slow earlier load overwrite the form, and Save then targeted the file the
  dialog pointed at. The form now clears while the next file loads, Save stays disabled until that
  file is loaded, and the update always targets the loaded file; a version-conflict refresh that
  finishes after a switch no longer touches the new file.
- The effective-permissions panel, the file picker, the multi-file field and the related-items list
  no longer show an earlier, slower response over a newer one, and a stale failure no longer clears
  the loading state or reports an error.
- The rich-text editor rewrote external images to a local path. Any `<img>` whose address merely
  contained `/files/…/content` was tagged as a managed file and saved as `/api/files/…/content`, which
  broke the image. Only this site's own file URL with a valid file id (optionally with a query string,
  which is kept) is now treated as a managed file; every other image is saved as typed, on load and on
  save.
- The admin image now serves every file outside `/assets/` with `Cache-Control: no-cache`, so
  `theme-init.js`, `favicon.svg` and similar files are revalidated after an upgrade instead of
  staying stale in the browser. The hashed files under `/assets/` stay cached immutably.
- Opening `/collections/user/new` or `/collections/file/new` directly now goes back to that
  collection's list. Users are created with the create-user dialog and files come from upload, so
  the generic new-item form never applied to them.

### Security

- `GET /api/auth/login/oidc/{provider}` no longer accepts a `returnUrl` containing control characters.
  Browsers strip tab, carriage return and line feed from a URL, so `/<tab>/evil.example` passed the
  in-site check and then redirected off-site; such a value now falls back to `Oidc:ReturnUrlDefault`.
  The admin's own `?redirect=` check refuses the same characters.
- The frontend test tooling is on `vitest` 4.1.12, which fixes GHSA-qxg6-89mg-rqv8 and
  GHSA-xp26-3454-mjgp in `@vitest/mocker`. In `docs/`, five more dev-server advisories in the
  `vite` 5 that `vitepress` 1.6.4 pins are accepted and listed in `docs/pnpm-workspace.yaml`: no
  `vite` 5 release fixes them, and the built site is unaffected.

## 0.12.0 — 2026-10-21

> [!CAUTION]
> **Breaking**
>
> - The `AdminUi` section of `appsettings.json` is removed, with `AdminUiOptions` and its startup
>   validation, and `GET /api/config` no longer returns `uiLocales` or `uiDefaultLocale`. The admin UI
>   offers every message catalog registered in `frontend/src/locales` and defaults to `en` instead of
>   `zh-TW`. To keep Chinese as the default, set `VITE_DEFAULT_UI_LOCALE=zh-TW` in `frontend/.env` (dev
>   server) or a committed `frontend/.env.production` (image build) and rebuild the SPA; a language a
>   user picked in the switcher still wins. Remove `AdminUi__*` environment variables and `AdminUi` keys
>   from your configuration; the host ignores them.
> - `uiLocaleStore.configure(enabled, default)` is now `uiLocaleStore.init()`, and `appConfigStore` no
>   longer has `uiLocales` or `uiDefaultLocale`. The i18n fallback locale is the build's default catalog.
> - The admin image is built on `nginxinc/nginx-unprivileged`, runs nginx as a non-root user and listens
>   on container port `8080` instead of `80`. Compose maps `${STRUO_ADMIN_PORT:-8080}:8080`, so the host
>   port is unchanged; a fork's own manifest, `docker run --publish` command or reverse-proxy upstream
>   must point at container port `8080`.
> - `IFileStorage` has a new member, `IAsyncEnumerable<StoredBlob> ListAsync(CancellationToken)`; a
>   fork's own storage implementation must add it to compile. It returns every stored blob as
>   `StoredBlob(Key, LastModifiedUtc)`: the key as passed to `SaveAsync`, and the last-modified time in
>   UTC, or `DateTime.MaxValue` when the backend cannot report one (an age-based sweep then keeps the
>   blob). Stream it page by page instead of materialising it; `files:sweep` reads it once or twice per
>   run.
> - `Struo:Files:ImageTransform:MaxConcurrentTransforms` must be at least `2`; `1` stops startup with an
>   error naming the key. Anonymous requests hold at most `MaxConcurrentTransforms - 1` slots, so an
>   authenticated request (session cookie or bearer token) always has one left; an anonymous request
>   past that cap waits `QueueTimeoutSeconds`, then gets `503` `IMAGE_TRANSFORM_BUSY`. With the default
>   of `2`, anonymous cold transforms run one at a time; a fork that serves public images and wants more
>   of them in parallel raises the setting.
> - `POST /api/items/user` and the GraphQL `createUser` mutation return `400` `BAD_USER_INPUT`: creating
>   a user needs the password hashing and password policy that only `POST /api/users` applies. Create
>   users there, or as a super-admin from the "New" dialog on the admin UI's user list.
> - `ISqlSugarClient` is a singleton, one `SqlSugarScope` for the whole process instead of one per
>   request, so memory no longer grows with every request (about 150 bytes each, and about 2.5 KB per
>   `/health/ready` call). Each async flow still gets its own connection and transaction, but database
>   work must run in async methods (no DB access from a sync lambda in `Task.Run`, a timer callback or a
>   sync job), and `CopyNew()` skips audit stamping and SQL Server cancellation translation. A fork that
>   overrides the registration as scoped, or relies on the client being disposed at the end of a
>   request, behaves differently. A fork's own `ICurrentUserAccessor` must not be scoped (startup fails
>   otherwise) and must read the user on each call.

### Added

- `files:sweep` removes orphaned blobs from the local or S3 store. Without `--apply` it is a dry run
  that lists them; it never touches a blob younger than `--min-age-hours` (default 24) and treats a
  blob referenced by a trashed `files` row as in use. It first prints its storage and database targets
  (never credentials), and `--apply` refuses with exit code `3` when more than 50% of the eligible
  blobs are orphans, unless `--force` is given. See
  [Removing orphaned blobs](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/20-deployment#removing-orphaned-blobs).
- [Chapter 25: After Forking](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/25-after-forking) lists what a fork changes first: the license
  line, `UserSecretsId`, the Sonar variables, the sample, the admin-UI language, the `__Host-` cookie
  prefix, the CSP and forwarded-header settings. A root `SECURITY.md` describes private vulnerability
  reporting for this template; a fork replaces it with its own.
- The `docker` CI job scans the API and admin images with Trivy and fails on any HIGH or CRITICAL
  vulnerability that has an upstream fix. Results appear in Code scanning on the public repository.

### Changed

- When a page expands exactly one parent through a one-to-many relation with a nested `limit`, the
  nested `sort`, `offset` and `limit` run in SQL with the nested `filter`, and `Query:MaxExpandRows`
  does not apply: a parent with more children than the cap returns just the requested window.
  Ordering there follows the database, as in a list query (its null placement and text collation;
  newest child first when there is no nested `sort`). A nested `sort` over several parents, or without
  a `limit`, still sorts in memory with nulls first, so one parent and several can order differently.
  Many-to-many relations are unchanged. The new `IItemRepository.QueryWhereInWindowAsync` returns
  `null` by default, which keeps an implementation without it on the capped in-memory path.
- The API image's `HEALTHCHECK` and the Compose `api` health check read the port from
  `ASPNETCORE_HTTP_PORTS` (8080 when unset; the first entry of a `;`-separated list), so the probe
  keeps working when a fork changes the listening port.

### Fixed

- A collection whose generated GraphQL names collide with another collection's or a built-in name
  (`article` with `articleList`, `category` with `categories`, a collection named `revision`) stops
  startup with a `MetadataException` in the cause chain naming the collection(s) and the clashing
  name(s), instead of a duplicate-type error from the GraphQL schema build.
- A JPEG's stored `width` and `height` follow its Exif orientation: orientations 5 to 8 (a 90 degree
  turn) swap them, so a portrait photo that a phone saved sideways reports the size it is displayed
  at. This applies to JPEG uploads from now on; existing rows keep their stored dimensions, and WebP
  and AVIF files still report their coded size.
- External (OIDC) sign-in works under `pnpm dev`. The Vite dev server forwards `/signin-oidc` and
  `/signout-callback-oidc` to the API and keeps the browser's `Host` on every proxied path, so the
  provider's `redirect_uri` is `http://localhost:5173/signin-oidc` instead of `:5221`. Register that
  URI (and the sign-out callback) with your provider for development.

### Security

- `Directory.Packages.props` no longer suppresses GHSA-2m69-gcr7-jv3q; `SQLitePCLRaw` is 2.1.12 and
  `dotnet list package --vulnerable` reports nothing.

## 0.11.0 — 2026-10-20

> [!CAUTION]
> **Breaking**
>
> - `Errors` and `Warnings` on `SchemaCheckReport` are methods: `GetErrors()` and `GetWarnings()`. Code that
>   reads them as properties must call the methods.
> - `IRelationExpander.ExpandAsync` and `RelationExpander.ExpandAsync` take one `EntityAccessors` in place of
>   the three delegates, right after `deep`. Its members are `ProjectTarget`, `ParentId` and `ReadProp`. A
>   fork that implements `IRelationExpander` must change its `ExpandAsync` signature to accept
>   `EntityAccessors`; a fork that calls `ExpandAsync` directly must pass `new EntityAccessors(...)`.
> - `GraphQlQueryBuilder.BuildQuery` takes a `GraphQlQueryArgs` (filter, sort, paging, search, `deep`,
>   facets, aggregate), followed by `collection` and `relationTarget`. Code that calls it directly must
>   build a `GraphQlQueryArgs` first.
> - The `FileService` constructor takes one `FileServiceCollaborators` (`Repository`, `Languages`,
>   `CurrentUser`) in place of the three parameters after `storage`, followed by the optional `notifier`,
>   `logger` and `references` (an `ItemPurgePipeline`). Dependency injection resolves it; a fork that
>   constructs `FileService` by hand must pass `new FileServiceCollaborators(...)`.
> - `SchemaTypeMapper.TagItemInputName` is a constant, not a method. Change `TagItemInputName()` to
>   `TagItemInputName`.
> - The template no longer ships a bootstrap admin password. `Auth:BootstrapAdmin:Password` is `""` in
>   `appsettings.json` and `STRUO_ADMIN_PASSWORD` defaults to empty in `docker-compose.yml`. When the
>   password is empty, the run that creates the admin generates a random password of at least 24
>   characters and logs it once as a Warning. A configured password that fails `Auth:Password` or equals
>   `admin` in any letter case is refused in
>   every environment: `migrate`, `migrate:preview` and a `Database:MigrateOnStartup` start fail with an
>   error naming `Auth__BootstrapAdmin__Password`, even on a database that is already seeded, until the
>   value is fixed or removed. The Production-only default-password warning is gone. The Playwright suites
>   read the password from `E2E_PASSWORD`, which is required. A fork that relied on
>   `admin@admin.com` / `admin` must set a password or read the generated one from the `migrate` output.
> - An enabled `Oidc` section whose `Authority` has a path segment of `common`, `organizations` or
>   `consumers`, or is the consumers tenant GUID, is refused at startup unless `Oidc:AllowedTenantId` or
>   `Oidc:AllowedEmailDomains` is set. The error names both keys. A fork with a multi-tenant authority and no pin must set one of them or
>   switch to a single-tenant authority.
> - OIDC sign-in now sends `prompt=select_account` by default, so an existing OIDC deployment shows the
>   provider's account picker at every sign-in. Set `Oidc:Prompt` to an empty string to keep the previous
>   behavior (see Added).
> - `GET /api/items/{collection}/{id}/revisions` returns 404 for an unknown item id; it returned an empty
>   array. The revisions of a trashed item (list and single revision, REST and GraphQL) need delete
>   permission on the collection; a caller without it gets 404 on REST and an empty list or `null` on
>   GraphQL. `IItemUseCases.ListRevisionsAsync` and `IGraphQlDataSource.ListRevisionsAsync` return a
>   nullable list, where `null` means the item is unknown or hidden. Code that reads the result must handle
>   `null`, and a fork's own implementation must return `null` for a hidden item, or it will not hide
>   trashed items.
> - `/openapi/v1.json` and `/scalar` are mapped in Development only, and the session cookie is always
>   `Secure` in every environment except Development; both were gated on Production alone, so a
>   Staging-like environment (Staging, UAT, ...) exposed the API spec and sent cookies over plain HTTP.
>   The new `OpenApi:Enabled` and `Auth:Cookie:RequireSecure` keys override each default. A fork that
>   serves OpenAPI outside Development must set `OpenApi__Enabled=true`, and one that runs over HTTP
>   outside Development must set `Auth__Cookie__RequireSecure=false`.
> - Every GraphQL mutation requires a signed-in caller. An anonymous mutation is refused with
>   `UNAUTHORIZED` even when the `public` role holds a write grant on the collection; queries are
>   unchanged. This matches the REST write endpoints, which already require sign-in. A client that wrote
>   through GraphQL without a session cookie or bearer token must sign in first.
> - User emails are stored trimmed and lowercase, on every write path: `POST /api/users`, create and update
>   of the `user` collection through the items API and GraphQL, accounts created by OIDC sign-in, and the
>   bootstrap admin. An email that matches another user's in any letter case is refused with `409`
>   `CONFLICT`. Sign-in still matches in any letter case, so rows stored with mixed case keep working, and
>   no existing row is rewritten. A client that expects the casing it sent to come back now receives
>   lowercase. Before upgrading, an operator can list pre-existing case-duplicates with
>   `SELECT lower(email), count(*) FROM struo_users GROUP BY lower(email) HAVING count(*) > 1;` (adjust the
>   table name to your `Database:TablePrefix`) and merge or delete the extra rows.
> - `ILoginAttemptThrottle` has `TryReserveAsync` in place of `CheckAsync` and `RecordFailureAsync`;
>   `ResetAsync` is unchanged. `TryReserveAsync` counts the attempt and reports whether it may proceed,
>   and the caller invokes it before verifying the password. A fork that implements the interface must
>   provide it, and a fork that calls the old methods must call it instead.
> - Every login attempt counts against `RateLimiting:LoginAccount:PermitLimit`, not only failed ones (a
>   successful sign-in still resets the count), and with `Redis:ConnectionString` set a login fails with a
>   5xx error while Redis is unreachable.
> - `ILanguageProvider` is asynchronous: `Enabled()`, `DefaultCode()` and `IsEnabled(code)` are replaced by
>   `GetEnabledAsync()`, `DefaultCodeAsync()` and `IsEnabledAsync(code)`, and `CanonicalizeAsync(code)`
>   returns the configured spelling of an enabled language, or `null`. A fork that implements the
>   interface must change those signatures and add `CanonicalizeAsync`, and a fork that calls the old
>   methods must call the async ones.
> - A locale key in a translations payload and a `?locale=` value are stored and queried in the language
>   row's configured spelling (`ZH-tw` becomes `zh-TW`). No existing row is rewritten. On PostgreSQL and
>   SQLite, where locale comparison is case-sensitive (and on Oracle, which is case-sensitive by default and
>   is documented as unverified), a database that already holds translation rows for one item under two
>   spellings of the same locale keeps both; an operator can find them with
>   `SELECT <foreign key column>, lower(locale), count(*) FROM <translation table> GROUP BY <foreign key column>, lower(locale) HAVING count(*) > 1;`
>   (substitute the translation table's foreign key column) and delete the extra row. A row with a single
>   spelling that is not exactly a configured language code (`zh-tw` where the language is `zh-TW`) is no
>   longer found on those backends, and the next update of its item inserts a second row beside it. After
>   removing duplicates as above, find such rows with
>   `SELECT DISTINCT locale FROM <translation table> WHERE locale NOT IN (SELECT code FROM <language table>);`
>   and fix each one with
>   `UPDATE <translation table> SET locale = '<configured code>' WHERE locale = '<stored spelling>';`
>   The framework's own tables carry the `Database:TablePrefix` (default `struo_`); a table of your own
>   keeps the name you gave it.
> - Three new `Query` keys bound the cost of one request. `MaxSortFields` (default 5) caps the fields of a
>   top-level sort and of each nested list's `sort`, `MaxDeepRelations` (default 20) caps the relation
>   nodes in a `deep` tree, and `MaxExpandRows` (default 1000) caps the rows one relation fetch may read.
>   There is no cap on `offset`.
>   `MaxFilterConditions` is now one budget shared by the root filter and every nested `deep` filter, where
>   each nested filter used to count on its own. A request over any of these limits is refused with 400;
>   a relation fetch over `MaxExpandRows` is refused, never truncated.
>   `IItemRepository.QueryWhereInFilteredAsync` and `QueryEntityWhereInAsync` take an optional `int? maxRows` before the cancellation token, so a fork
>   that implements the interface must add it, and a call that passed the token positionally must name it
>   (`ct: ct`). `QueryValidator.Validate` takes an optional `FilterBudget`.
>   `DeepExpansionCoordinator.ExpandAsync` is replaced by `Prepare`, which validates the `deep` tree and
>   takes a `FilterBudget?`, and `ExpandPreparedAsync`, which expands the prepared tree; a caller that used
>   `ExpandAsync` calls both. `ItemService` validates the `deep` tree before the search lookup or the root
>   query, so an over-cap `deep` on a `GET` by id returns 400 even when the id does not exist (it returned
>   404 before).
> - The media library's trash and purge of a file (`DELETE /api/files/{id}`, with `?purge=true`) apply the
>   relation rules every other collection's delete applies. A file still referenced through an
>   `OnDelete.Restrict` relation returns `409 CONFLICT` on both, where it was trashed or purged. A purge sets
>   `OnDelete.SetNull` references to null and removes many-to-many junction rows, where it left them
>   pointing at a missing file. The generic items API and GraphQL delete of a file go through the same path
>   (see Fixed).
> - Image transform parameters are normalized, and the transform is bounded. A requested `width` or
>   `height` snaps up to the next value of `Struo:Files:ImageTransform:SizeSteps` (default 64, 128, 256,
>   320, 480, 640, 768, 1024, 1280, 1600, 1920, 2560, 3840, 4096), so `width=100` returns a 128-wide
>   image. With `fit=cover` only the width snaps and the height follows the requested ratio, rounded to a
>   multiple of 8 pixels. `fit` is `inside` or `cover`; any other value is `400`. A client-supplied
>   `quality` rounds to a multiple of 10 within 10 to 100. Only sources in `TransformableContentTypes`
>   (JPEG, PNG, WebP, AVIF, GIF) are transformed. An SVG with `?width=` returns the original bytes, as does
>   a source over `MaxSourcePixels` (50 000 000) or whose header cannot be read. An AVIF grid or overlay
>   image is never transformed. The size libvips reads is checked against the same limit before decoding.
>   At most `MaxConcurrentTransforms` (2) transforms run at once, and a request
>   that waits longer than `QueueTimeoutSeconds` (10) gets `503` `IMAGE_TRANSFORM_BUSY`. The variant cache
>   is capped by `CacheMaxBytes` (2 GB) with least-recently-used eviction. A client that needs an exact
>   pixel size must request a size on the list or configure `SizeSteps`, and one that passed another
>   `fit` value must change it.
> - `IImageTransformer.Transform` takes a `long maxSourcePixels` after the request and returns a nullable
>   `ImageTransformResult?`, where `null` means the image the decoder would produce is over that limit. A
>   fork that implements the interface must add the parameter and honour the limit, and a fork that calls
>   it must pass the limit and handle `null` (serve the original bytes).
> - The API host loads native libvips at startup (`NetVips.BlockUntrusted` is set during service
>   registration), even with image transforms disabled. A host without a usable libvips fails to start.
> - `Query:DefaultLimit` larger than `Query:MaxLimit` fails startup with an error naming both keys; the host
>   used to start and serve default pages larger than `MaxLimit`.
> - The admin image's Content-Security-Policy blocks images and API calls to any origin other than its own
>   until `CSP_IMG_EXTRA` / `CSP_CONNECT_EXTRA` list them. A fork that serves files from a CDN or presigned
>   bucket URLs (`Struo:Files:PresignedRedirect`), sets an absolute external `Branding:LogoUrl`, or points
>   `VITE_API_BASE_URL` at another origin loses those images or requests on upgrade until it sets them.

### Added

- `ForwardedHeaders:Enabled` (default `false`), `ForwardedHeaders:KnownProxies` and
  `ForwardedHeaders:KnownNetworks` make the API honour `X-Forwarded-For`, `X-Forwarded-Proto` and
  `X-Forwarded-Host` from the listed proxies, ahead of authentication, session rotation and rate
  limiting. A malformed address or CIDR range, or an enabled section with both lists empty, fails startup
  naming the key. A deployment behind a reverse proxy that wants the real client address (the per-IP login
  limiter) or an `https` OIDC redirect URI sets it; with it off, nothing changes. Chapters 4 and 20
  describe it.

- `[CmsCollection(Name = "...")]` pins a collection's name. The name is the key stored in permission
  grants, revisions and other rows, so a fork that sets it before it holds data can rename the C# class
  without orphaning them (a translation class's foreign key property must still be `{ClassName}Id`). It
  must match `^[a-z][A-Za-z0-9]*$` and be unique; a clash fails startup with a `MetadataException` naming
  both types. Without `Name` the collection keeps the camel-cased class name.

- Editors can switch a file between `published` and `draft` in the media library's file dialog, and the
  items API refuses a file `status` other than those two with `400`. `Struo:Files:DefaultStatus`
  (`published` or `draft`, default `published`) sets the status of a new upload; any other value fails
  startup. A published file stays readable by anyone who has its id. Chapter 15 describes the model.
  A file row whose stored `status` is neither value is refused with `400` on any update that sends
  `status`, which includes saving its title or alt text in the admin UI; send a valid `status`
  through `PUT /api/items/file/{id}` or correct the column directly to repair such a row.

- `Oidc:Prompt` (default `select_account`) sets the `prompt` parameter of the OIDC authorize request, so
  the provider always shows its account picker. The value is one or more of `select_account`, `login`,
  `consent` and `none`, separated by spaces, and an empty value sends no prompt (the previous silent
  sign-in). An invalid value fails startup naming `Oidc:Prompt`. Chapters 4 and 16 describe it.

### Security

- On MySQL and MariaDB, a language code could inject SQL through a sort on a translatable field. A
  language written with a `"Code"` JSON key instead of `code` skipped the code-format check, and the
  sort embedded the locale in the ORDER BY text as a quote-doubled string literal, which those
  backends do not treat as safe. Sorting is now built from typed SqlSugar expressions and binds the
  locale as a SQL parameter, so no SQL text is assembled for any sort. The code-format rule
  (`[A-Za-z0-9_-]`, 1 to 35 characters) now runs on the stored language row inside the write
  transaction, whatever the JSON key casing.

- A password or OIDC login that arrived with a valid session cookie signed the new user into that
  cookie's existing session, so a cookie planted in a victim's browser became the victim's session. A
  sign-in now always issues a fresh session, and the session the request presented is revoked once the
  sign-in succeeds. A failed login leaves it untouched.

- A login attempt is now counted against the account before its password is verified, so parallel
  guesses can no longer all read the same count and slip past `RateLimiting:LoginAccount:PermitLimit`.
  With `Redis:ConnectionString` set the count is a Redis atomic counter shared by every instance. A new
  `RateLimiting:LoginConcurrency` section (`Enabled` true, `PermitLimit` 4, `QueueLimit` 32) caps how
  many logins verify a password at once in a process; the rest get 429 with `Retry-After`. Anyone who knows an account's email can keep it
  locked out of password sign-in until the window ends; SSO sign-in is unaffected.

- The admin image sends a `Content-Security-Policy` (scripts from the image only, no framing, no plugins) and a
  `Permissions-Policy` that turns off camera, microphone, geolocation, payment and USB. Proxied `/api/*`
  responses, and the two OIDC callback paths, get `default-src 'none'; frame-ancestors 'none'; sandbox`.
  The `CSP_IMG_EXTRA` and `CSP_CONNECT_EXTRA` container variables (empty by default) add origins to
  `img-src` and `connect-src`; a fork whose images or API calls go to another origin must set them (see
  Breaking). The theme bootstrap is the file `theme-init.js`, not an inline script in `index.html`.

### Fixed

- OIDC sign-in works behind the shipped admin nginx. The image proxies `/signin-oidc` and
  `/signout-callback-oidc` to the API like `/api/`, and forwards the client's `Host` header with its port
  as `Host` and `X-Forwarded-Host` (it sent the host name without the port), so the redirect URI the API
  builds matches the one registered with the provider. A custom `Oidc:CallbackPath` outside `/api/` needs
  its own `location` block in `frontend/nginx/default.conf.template`.

- A failed or refused external sign-in (a provider error, a declined consent, a tenant, domain, email or
  inactive-account refusal) redirects the browser to `/login?error=<code>`, where the login page shows a
  localized message and then removes the parameter. The browser used to be left on a raw `401` JSON
  response. The codes are `external_login_failed`, `external_login_denied` and
  `external_login_<NoEmail|EmailNotVerified|DomainNotAllowed|TenantNotAllowed|Inactive>`; exception text
  never reaches the URL. Chapter 16 lists them.

- A `Struo:ContentAssemblies` entry that cannot be loaded still fails startup with a `MetadataException`,
  which now carries the original load failure as its `InnerException`.

- The enabled-language list loads with an asynchronous query, and a failed load is not kept for the rest
  of the request: the next access queries again.

- `/health/live` and `/health/ready` no longer resolve the caller's permissions, so a database failure in
  the role store cannot make the liveness probe return 500 and restart healthy instances.

- A Production start with an empty `Redis:ConnectionString` logs one warning: sessions and login
  throttling are then kept in process memory, so only a single replica works and a restart signs every
  user out. Replacing a role's permission grants joins a transaction the caller already opened instead of
  committing its own. Chapter 16 states that an API access token survives a password change.

- A write that hits a database unique key (a duplicate role name, for example) returns `409 CONFLICT` with the
  message `A record with the same unique value already exists.` on REST and GraphQL, on every supported
  backend; it returned a 500. The message never names the index or column.

- Purging an item sets the foreign key to null on every row that references it, and that statement now quotes
  the column name. A relation field whose column name is a reserved word (`order`, `user`, `group`) made the
  purge fail with a SQL syntax error, and a mixed-case custom column name did not match on PostgreSQL.

- Deleting a file through the generic items API (`DELETE /api/items/file/{id}`) or the GraphQL `deleteFile`
  mutation does what the media library does. Trashing clears the brand logo when it was that file; purging
  also deletes the translations, the logo reference and the stored blob. A purge no longer leaves the blob
  behind, and a storage failure while deleting the blob is logged as a warning with the storage key instead
  of being ignored.

- A JPEG that carries more than 64 KB of EXIF or ICC metadata ahead of its frame header (typical for phone
  photos) gets its width and height on upload, and the image-transform endpoint resizes it instead of serving
  the original. The reader follows the JPEG segment lengths up to the frame header; a truncated file, or one
  whose segment length runs past the end, still reports no dimensions.

- An upload whose database write fails (an outage, a cancelled request) removes the file content it had
  already stored and returns the original error. A failure while removing that content is logged as a
  warning with the storage key; it never replaces the upload's error.

### Upgrade notes

The Redis login throttle counts under the new `login-attempts:` key prefix, so each account's
login-attempt count starts from zero at upgrade; the old `login-throttle:` entries expire on their own.
During a rolling deploy, instances still on 0.10 and instances on 0.11 count under
different keys, so an account can receive up to twice its limit in attempts until every instance runs
0.11.

The language-code format rule checks every row of the language collection on each write to it,
including a delete. A malformed code that is already stored blocks every write to the collection
until it is corrected, and with two or more malformed rows the API can neither fix nor delete them.
Check the stored language rows for codes outside `[A-Za-z0-9_-]{1,35}` and correct or delete the
malformed rows directly in the database before upgrading.

Image variants already in the cache were keyed on parameters that were not normalized, and requests now
produce different keys, so those variants are never read again. They still count toward `CacheMaxBytes`,
and the first capped write may sweep them. Deleting the `CachePath` directory reclaims the space at once;
with `CacheMaxBytes` set to `0` (no cap) they stay until you delete them.

Install libvips on every host before upgrading, because the host now needs it to start (see Breaking).

If OIDC is enabled and `Oidc:Authority` has a path segment `common`, `organizations` or `consumers`
(or the consumers tenant GUID), set `Oidc:AllowedTenantId` or `Oidc:AllowedEmailDomains` before
upgrading, or the host refuses to start.

If your `.env` was copied from an earlier `.env.example`, it sets `STRUO_ADMIN_PASSWORD=admin`. Clear
it, or set a value that meets `Auth:Password`, before upgrading: the compose `api` service runs
`Database:MigrateOnStartup` and refuses to start with that value, even on a database that is already
seeded.

A fork that replaced `frontend/nginx/default.conf.template` must carry over the CSP and
`Permissions-Policy` headers, the `/signin-oidc` and `/signout-callback-oidc` locations, and `$http_host`
for `Host` and `X-Forwarded-Host`.

## 0.10.0 — 2026-10-14

> [!CAUTION]
> **Breaking**
>
> - REST responses carry every `DateTime` as a UTC instant ending in `Z`, such as
>   `2026-10-14T02:00:00Z`. They used to be zone-less for most columns. A client that read those
>   zone-less strings as local time now reads a different time, so check any code that parses these
>   values. Revision snapshots taken in 0.10.0 and later carry `Z` too, over REST and GraphQL.
> - A date-only value written through the API, such as `2026-10-14`, is UTC midnight and comes back as
>   `2026-10-14T00:00:00Z`, so a browser west of UTC shows the previous day.

### Fixed

- Date-time fields in the admin show the browser-local time. A value entered as 10:00 in UTC+8 used
  to show 02:00 after a reload.
- A date-time written through REST or GraphQL with an offset, such as `2026-10-14T10:00:00+08:00`,
  is stored as that instant in a plain `DateTime` column, and in a zone-aware column on MySQL,
  MariaDB and SQLite. It was stored as the API host's local time.

### Upgrade notes

Values written through the API with a non-`Z` offset by 0.9.4 and earlier, on a host outside UTC,
were stored as the host's local time in a plain `DateTime` column, and in a zone-aware column on
MySQL, MariaDB and SQLite. Those rows cannot be told apart from correct ones, so they need a manual
correction if they matter. Zone-aware columns on PostgreSQL and SQL Server have been stored
correctly since 0.9.2.

Values written by the admin were always stored correctly. Revision snapshots taken by 0.9.4 and
earlier keep their zone-less strings.

## 0.9.4 — 2026-10-14

### Security

- `System.Security.Cryptography.Pkcs` moves to 10.0.13. `Microsoft.Data.SqlClient` (through
  `SqlSugarCore` and `FluentMigrator.Runner.SqlServer`) and `Oracle.ManagedDataAccess.Core` pulled in
  9.0.0, affected by GHSA-846f-f764-76mx (High) and GHSA-2fmv-rv2c-59x7 (Moderate), both .NET
  denial-of-service advisories. NuGet audit fails the restore of 0.9.3 and earlier on them.

## 0.9.3 — 2026-10-13

### Fixed

- A plain `DateTime` column (one without `TimestampWithTimeZone`, such as `CreatedAt`, `UpdatedAt`,
  `DeletedAt` and a fork's own date fields) filtered with `_eq`, `_neq`, `_gt`, `_gte`, `_lt`, `_lte`,
  `_in` or `_nin` compares a value with `Z` or an offset at the instant it names, and a value without a
  zone as UTC. Before 0.9.3 such a value was read as the API host's local time, so on a host outside
  UTC the result was off by the host's offset; queries like this now return different rows there,
  which is the fix.
- On SQL Server, `min` and `max` over a `TimestampWithTimeZone` column no longer throw
  `InvalidCastException`.
- On PostgreSQL, `min` and `max` over these columns return a UTC instant (JSON ending in `Z`)
  instead of one carrying the API host's offset.

### Security

All of these are transitive dependencies of build tooling and do not reach the built application:

- `source-map-js` in the frontend and the docs site moves to 1.2.2 (GHSA-68fv-2mgg-jv7q).
- `vue` in the docs site moves to 3.5.43, which brings a fixed `@vue/server-renderer`
  (GHSA-g2v6-rqmx-r4w6).
- `postcss-selector-parser` in the frontend moves to 7.1.6 (GHSA-rj75-hqrm-r3gf).
  `@tailwindcss/typography` pins it to 6.0.10 and 6.x has no fix, so an override in
  `frontend/pnpm-workspace.yaml` takes it across the major.

### Upgrade notes

No data correction is needed: the timestamps the CMS writes itself (audit fields, revisions,
sessions and the like) were always right, and only how filters and aggregates read them changed.

## 0.9.2 — 2026-10-13

### Fixed

- A `DateTime` column declared `[ColumnShape(ColumnShape.TimestampWithTimeZone)]` stores a UTC
  instant on PostgreSQL and SQL Server and reads back as `DateTimeKind.Utc`, whatever the PostgreSQL
  server's `TimeZone` and the API host's zone. In core these are `UserSession.CreatedAt`/`ExpiresAt`,
  `SiteSettings.UpdatedAt` and `MediaFolder.CreatedAt`/`UpdatedAt`.
- Updating a media folder leaves `MediaFolder.CreatedAt` unchanged, whether or not the API host and
  PostgreSQL share a time zone.
- On SQL Server these columns keep 100 ns precision instead of rounding to 1/300 s.
- REST and GraphQL filters on these columns with `_eq`, `_neq`, `_gt`, `_gte`, `_lt`, `_lte`, `_in` or
  `_nin` compare the value as an instant: one with `Z` or an offset at the instant it names, one
  without a zone as UTC. The result depends on neither the database server's zone nor the API host's,
  on every backend. In 0.9.1, MySQL, MariaDB and SQLite read a `Z` or offset value as the API host's
  local time, and PostgreSQL read a zone-less value in the session zone. `_contains`, `_starts_with`
  and `_ends_with` are unchanged.
- On PostgreSQL and SQL Server these columns reach API JSON as UTC strings ending in `Z`, for
  example `MediaFolder`'s `createdAt` and `updatedAt` and a fork's own `TimestampWithTimeZone`
  fields. PostgreSQL emitted the API host's offset (such as `+08:00`) and SQL Server no zone suffix;
  check clients that parse these strings.

### Upgrade notes

Only PostgreSQL needs action, and only if the session time zone (the server's `TimeZone`, or the
connection string's `Timezone` when set) was not UTC while 0.9.1 or earlier wrote the data. Every
value written then is early by that zone's offset, and 0.9.2 reads it at its true instant, so it
shows up shifted by that offset.

To find the old zone, run `SHOW timezone;` in psql connected as the API's database user to the API's
database, with `PGTZ` unset: a `timezone` set by `ALTER DATABASE` or `ALTER ROLE` makes it differ from
the server default. If the API's connection string sets `Timezone`, or the API host sets the `PGTZ`
environment variable, that value is the old zone.

Back up the database first. Then stop the old API and, before starting 0.9.2, run the correction
below once, with `'Asia/Taipei'` replaced by the old zone and the `struo_` prefix replaced by your
`Database:TablePrefix`. Data written by 0.9.2 is already correct, so run it exactly once:
running it again, or after 0.9.2 has written rows, shifts them a second time. Correct a fork's own
`TimestampWithTimeZone` columns the same way.

```sql
BEGIN;
UPDATE struo_user_sessions
   SET createdat = (createdat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC',
       expiresat = (expiresat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC';
UPDATE struo_site_settings
   SET updatedat = (updatedat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC';
UPDATE struo_media_folders
   SET createdat = (createdat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC',
       updatedat = (updatedat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC';
COMMIT;
```

psql prints `BEGIN`, three `UPDATE <row count>` lines and `COMMIT`.

Where the API host's zone differed from PostgreSQL's, the drift `MediaFolder.CreatedAt` has already
accumulated is not recoverable by this correction: the database does not keep the original value.
SQL Server, MySQL, MariaDB and SQLite need no action.

## 0.9.1 — 2026-10-13

> [!CAUTION]
> **Breaking**
>
> - Compose publishes every port on `127.0.0.1` by default, so only the machine running the stack
>   reaches PostgreSQL, Redis, the API, the admin and MinIO. Anyone who reached the stack from another
>   machine must set `STRUO_BIND_ADDRESS=0.0.0.0` (in `.env` or the shell), which publishes the ports
>   on all network interfaces. That exposes the fixed dev passwords and the password-less Redis to the
>   network.

### Fixed

- `migrate:preview` prints the core seed's `INSERT` with the bootstrap admin's password hash
  replaced by `<redacted>`; the admin's email stays visible. `migrate` and `MigrateOnStartup` still
  write the real hash.

## 0.9.0 — 2026-10-12

> [!CAUTION]
> **Breaking**
>
> - Tables come only from FluentMigrator migrations; CodeFirst no longer creates tables at startup. The API
>   refuses to start while migrations are pending. Run `migrate` (`dotnet run --project src/Struo.Api -- migrate`,
>   or `dotnet Struo.Api.dll migrate` in the image) as a deployment step, or set `Database:MigrateOnStartup=true`.
> - Every collection, translation sidecar and junction table needs a migration: generate one with
>   `make:migration <Name> --entity <Type> --output <dir>` and apply it with `migrate`.
> - A database built by v0.8.x makes startup, `migrate` and `MigrateOnStartup` refuse and ask for
>   `migrate:baseline`. Generate migrations for the fork's own existing tables first, run
>   `migrate:baseline` once, then use `migrate`. The full procedure is in
>   [chapter 24](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/24-upgrading-from-0-8).
> - `Database:MigrationsPath`, `Database:AutoSyncSchema` and `db/migrations/` are removed, and `.sql`
>   scripts are not run; startup logs a warning while either key is still set. Express future schema
>   changes as FluentMigrator migrations deriving `StruoMigration`. The `{prefix}schema_migrations` table
>   is unused; versions are recorded in `{prefix}schema_versions`.
> - Seeding runs in the core seed migration, during `migrate` or `MigrateOnStartup`. It reads
>   `Auth:BootstrapAdmin:*`, `Localization` and `Rbac:PublicReadCollections`; the environment that runs
>   `migrate` must have them.
> - Removed public types: `DatabaseInitializer`, `MigrationRunner`, `SchemaMigration`, `SchemaGuard`
>   (with its `TranslationSidecarDescriptor`), `DataSeeder`, `LanguageSeeder`, `AdminUserSeeder`,
>   `RbacSeeder` (the last three survive only as helpers in the test project). Remove fork code that calls them.
> - In Development, startup runs `SchemaChecker` against the entity model and aborts on any error
>   (it replaces `SchemaGuard`, with broader checks). Use `migrate:check` for the findings.
> - Compose services have no fixed `container_name` any more (`struo-postgres` becomes
>   `<project>-postgres-1`); change scripts that use `docker exec struo-postgres`. Named volumes keep
>   their names, so data carries over.
> - Databases upgraded from v0.8.x need per-backend follow-ups (SQL Server: the access-token index and
>   `varchar` → `nvarchar`; MySQL/MariaDB: `datetime(6)` and utf8mb4); see chapter 24.

### Added

- Migration commands, each the first argument to `Struo.Api`: `migrate`, `migrate:status`,
  `migrate:preview`, `migrate:baseline`, `migrate:check`, `make:migration`. Exit codes: 0 success,
  1 failure, 2 usage error.
- Configuration keys `Database:MigrateOnStartup` (default `false`) and
  `Database:MigrationLockTimeoutSeconds` (default 60, range 1–3600).
- `migrate` takes an advisory lock so concurrent runs apply each migration once: PostgreSQL,
  MySQL/MariaDB and SQL Server. SQLite and Oracle take none; Oracle logs a warning.
- `StruoMigration` base class with `Db`, `FrameworkTable(...)`, `CreateTranslationUniqueIndex(...)` and
  the column helpers `AsJson(Db)`, `AsLongText(Db)`, `AsTimestamp(Db)` and `AsShape(shape, Db)`.
- `SchemaChecker.Check(db, dbType, entityTypes)`: fork tests can assert `HasErrors` is false.
- `ColumnShape.Timestamp`.
- Core migrations `202610080000_CreateCoreSchema` and `202610080001_SeedCoreData`; the sample Blog ships
  `202610080100_CreateBlogSchema`.
- `docker compose up -d --build` starts the whole stack: postgres, redis, `api` (port 8081) and `admin`
  (port 8080); variables `STRUO_ADMIN_PORT`, `STRUO_API_PORT`, `STRUO_ADMIN_EMAIL`,
  `STRUO_ADMIN_PASSWORD`.
- New dependency `FluentMigrator.Runner.*` 8.0.1 (Core, Postgres, SqlServer, MySql, SQLite, Oracle).
- Test connection keys `Testing:SqlServerConnection`, `Testing:MySqlConnection` and
  `Testing:MariaDbConnection`, overridden only by `STRUO_TEST_SQLSERVER_CONNECTION`,
  `STRUO_TEST_MYSQL_CONNECTION` and `STRUO_TEST_MARIADB_CONNECTION`; `STRUO_TEST_BACKEND` moves the
  whole test suite to a live backend. See chapter 22.
- `migrate` and `MigrateOnStartup` do not write the SQL they execute to the log, because the seed's
  `INSERT` carries the bootstrap admin's password hash. `migrate:preview` prints that SQL, so treat
  its output as a secret.

### Changed

- SQL Server 2025, MySQL 8.4 and MariaDB 11.8 are verified backends, alongside PostgreSQL; Oracle stays
  unverified. The versions table is in `AGENTS.md`, "Verification".
- SQL Server string columns are `nvarchar`; `migrate:check` warns (`NonUnicodeString`) about
  `varchar`/`char`/`text` columns.
- On MySQL/MariaDB a `DateTime` without a shape is `datetime(6)` (microseconds); other backends are
  unchanged.
- The API image no longer contains `db/migrations`. CI's docker job runs `migrate` before the smoke
  test and also smoke-tests the Compose stack.
- `docker compose up -d` also builds and starts the API and the admin SPA. To start only the
  dependencies for development, run `docker compose up -d postgres redis`; with MinIO,
  `docker compose --profile s3 up -d postgres redis minio createbuckets`.
- Backend packages: `AWSSDK.S3` 4.0.104.1, `NetVips.Native` 8.18.7, `Scalar.AspNetCore` 2.17.13,
  `coverlet.collector` 10.1.0.
- Frontend packages: the 11 `@tiptap/*` packages 3.31.4, `@lucide/vue` 1.49.0, `@tanstack/vue-table`
  9.2.6, `vue-i18n` 11.4.13, `vite` 8.3.2, `@types/node` 26.6.4, `jsdom` 30.1.2, `vue-tsc` 3.3.12.

### Fixed

- SQL Server: users without an access token can coexist; the `accesstoken` index is non-unique (the
  unique index allowed a single NULL). Fresh databases only; for upgraded ones see chapter 24.
- SQL Server: `aggregate[avg]` over integer fields no longer divides as integers.
- SQL Server: `aggregate[sum]` over `int` fields no longer overflows past 2^31.
- SQL Server: a cancelled request surfaces as a cancellation, not as a `SqlSugarException`.
- MySQL/MariaDB: two writes within one second stay ordered (microsecond timestamps). Fresh databases
  only.
- Uploads with a file name over 255 UTF-16 units no longer fail: the name is shortened to the column width,
  keeping the extension; neither the name cut nor the title cut splits a surrogate pair.
- A process that uses more than one database backend no longer mixes column types or row binders between
  them (`ProviderScopedReflectionCache`).

## 0.8.2 — 2026-10-01

### Changed

- Backend packages: `AWSSDK.S3` 4.0.103.4, `HotChocolate.AspNetCore` 16.6.7, `Scalar.AspNetCore`
  2.17.10.
- Frontend packages: `@lucide/vue` 1.48.0, `vite` 8.3.1, `@types/node` 26.6.3.

## 0.8.1 — 2026-10-01

### Fixed

- The admin sidebar's version label reads `version` from `frontend/package.json` (inlined by Vite at
  build time) instead of a literal.

## 0.8.0 — 2026-10-01

> [!CAUTION]
> **Breaking**
>
> - The framework's 12 tables carry a prefix set by `Database:TablePrefix`, default `struo_` (`users` →
>   `struo_users`, `schema_migrations` → `struo_schema_migrations`). Sample and fork collections are not
>   prefixed. On an existing database, startup creates a fresh, empty set of framework tables under the
>   new names and seeds them (bootstrap admin included); the existing tables are not read. Pick one: set
>   `Database:TablePrefix` to the empty string to keep the existing tables, or rename them to the
>   prefixed names before starting.
> - Core index and unique-constraint names follow the table name: `ix_<table>_<column>`,
>   `ux_<table>_<meaning>`, for example `ux_struo_revisions_item_no`. Update any migration of yours that
>   refers to a core index by name.
> - Forks with `Database:MigrationsPath` set: the tracking table is prefixed too (`struo_schema_migrations`)
>   and the new one is empty, so starting without acting re-runs every script in the directory, and the
>   first `ALTER` against an existing table fails and aborts startup. Same remedy as above: set the prefix
>   to the empty string, or rename `schema_migrations` along with the other tables.
> - A migration of yours that names a core table (for example `ALTER TABLE users`) must use the prefixed
>   name (`struo_users`). Renaming tables instead of recreating them keeps the existing index names; they
>   do not become `ux_struo_…` on their own.
> - `LanguageSeeder.SeedAsync` and `DataSeeder.SeedAsync` take a `LocalizationOptions` argument; affects only fork code that calls them directly.
> - With no enabled language, `ILanguageProvider.DefaultCode()` throws instead of returning `"en"`. Unreachable in normal operation (see the `language` collection rules below).
> - The admin SPA's UI-locale API changed: the `UiLocale` type moved to `@/locales`; `DEFAULT_UI_LOCALE`
>   is removed; `resolveInitialUiLocale(saved, enabled, fallback)` is pure; `uiLocaleStore.set()` returns
>   a boolean and refuses locales outside the enabled set; `uiLocaleStore.configure()` must run before
>   mount. Forks that edited these files adjust accordingly.
> - The i18n fallback locale is `AdminUi:DefaultLocale` (`zh-TW` as shipped) instead of a fixed `en`.
> - An existing `struo_languages` table that already breaks a rule (zero or two defaults, `en` next to
>   `EN`) refuses any write that leaves it broken; one corrective write fixes it.

### Added

- `Database:TablePrefix` configuration key (env `Database__TablePrefix`), validated at startup.
- `Localization` section: seed source for the `struo_languages` table when it is first created (`Languages`, `DefaultLanguage`), validated at startup.
- `AdminUi` section: admin-UI locales offered and the default (`Locales`, `DefaultLocale`), published by `GET /api/config` as `uiLocales` / `uiDefaultLocale`; the switcher is hidden with a single locale.
- Write rules on the `language` collection: `code` unique case-insensitively, at least one enabled row, exactly one enabled default; violations answer 400.

## 0.7.0 — 2026-09-23

The template as it stood when the project went open source. Entries start with this version.
