# Coding Conventions (for AI agents)

Conventions that apply across the backend and frontend. Where a convention is enforced by a test or by
the compiler, this document says so and names the mechanism; where it is a convention only, it says
that plainly instead of implying enforcement that does not exist.

## How documentation is written

This repository has two documentation audiences with different needs; the user manual is a third
surface, written in its own repository. Writing for the wrong audience is the most common
documentation defect here. Decide which you are writing for before you write, and apply that
audience's rules only.

| Surface | Audience | Rules |
|---|---|---|
| `CHANGELOG.md`, `CHANGELOG.zh-TW.md` | A developer merging a newer core into a fork | "The changelog" below |
| `AGENTS.md`, `CLAUDE.md`, `docs/ai/`, code and test comments | An AI agent or maintainer working on this codebase | "For the agent reference set" below |
| Every `README.md` | A developer meeting StruoCMS for the first time | Plain language, short paragraphs, current state only |

Every surface shares three rules. First, **write only what the reader needs in order to act.** A fact
earns a paragraph if acting without it would go wrong, and earns zero lines if it only records how the
repository got here.

Second, **load-bearing caveats stay, in every document.** A backend divergence, a security consequence,
an honest "unverified", the reason for a non-obvious decision a future reader would otherwise "fix",
and any limit that would make the reader do the wrong thing are not noise. The test is "would the
reader act differently without this?", never "is this long?". Before deleting a fact that lives only in
the text you are cutting, move it somewhere durable first.

Third, **cite constructs, not lines** — a class, method, branch or distinguishing property, never a
line range; the rule and its one exception are in "Citing code from docs and comments" below, and
`CodeCitationConventionTests` enforces it on the reference set and the code's own
comments (`src/**/*.cs`, `tests/**/*.cs`, `frontend/src/**`). With `STRUO_MANUAL_ROOT` set, it also
scans the `.md` files of the manual that variable names.

### The manual

The user manual is written in its own repository, `jimmy-yu-UU/struo-cms-official-site`; the rules
for writing it — voice, layout, tables, transcripts, locales, the template syntax, links — are in
`AGENTS.md` there. This repository holds none of its text. A change here that alters behaviour the
manual documents is handed over as a manual fix list: `AGENTS.md`, "Where to read more".

### For the agent reference set

- **Precision over voice.** Density is fine; ambiguity is not. Every rule is stated once, in one
  home, and linked from anywhere else it is relevant. Restating a rule elsewhere is allowed only when
  a reader of *that* document would otherwise act wrongly — and then restate the rule, not its
  rationale.
- **Consequences, not preferences.** Every constraint says what breaks when it is violated, and a
  rationale that names what breaks stays. A note that only records that someone once decided against
  something protects no code; cut it.
- **Evidence goes to `docs/ai/decisions/`.** Measurement runs, ruled-out hypotheses and residual
  unknowns go in a decision file there, not in the class doc comment; the class doc comment keeps only
  the conclusions and the path to that file. Full rule: "Only the current state" below.
- **Structure of `AGENTS.md`** stays: repo map, hard constraints, invariants, task playbooks,
  verification, prohibitions.

### Only the current state

This rule is shared by both audiences and by code comments: every sentence describes HEAD's behavior,
never a before/after, a change date, or an issue reference. History lives in `git log`, not in prose.

**Banned wording.** English: `` `used to` `` (except the passive `` `be used to` ``, the form that
follows `` is/are/be/been/being/was/were/get/gets/got ``), `` `previously` ``, `` `formerly` ``,
`` `historically` ``, `` `anymore` ``, `` `no longer` ``, `` `now that` ``,
`` `previous implementation` ``, `` `previous version` ``, `` `previous mapping` ``,
`` `before this fix` ``, `` `before this change` ``, `` `before this feature` ``,
`` `before this task` ``, `` `the old code` ``, `` `the old rule` ``, `` `the old cap` ``,
`` `the old guard` ``, `` `the old assertion` ``, `` `the old implementation` ``, `` `the old stub` ``,
`` `the old condition` ``, `` `the old regex` ``, `` `the old logic` ``, `` `the old check` ``,
`` `the old behaviour` `` (also matched as `` `the old behavior` ``), `` `the old mapping` ``,
`` `the old binding` ``, `` `the old match` `` (one modifier may sit between `` `the old` `` and the
noun, e.g. `` `the old raw-transaction code` ``) — matched case-insensitively, word-bounded. Bare
dates shaped `` `20xx-xx-xx` ``. A PR or issue reference shaped `` `PR #n` ``, `` `pull/n` ``, or
`` `#nn` `` (a `` `#` `` that follows a non-word character, and not `` `&` ``, and sits directly
before two or more digits) — reword these three, they can never carry an allow marker. Chinese,
matched as a substring: `` `以前` ``, `` `曾經` ``, `` `過去是` ``, `` `過去曾` ``, `` `原本是` ``,
`` `原本會` ``, `` `原本叫` ``, `` `已修` ``, `` `現在不再` ``, `` `不再需要` ``.

**The allow marker.** A banned word or bare date that names a legitimate current-state fact — the
mechanics of a diff algorithm, an anti-pattern table quoting the phrase it bans, a decision file's
dated evidence — takes an allow marker on the same line, with a reason that says why the line is not
history. In a code comment, append ` narrative-guard:allow: <reason>` to the comment. In markdown,
append `<!-- narrative-guard:allow: <reason> -->`. An empty reason is itself a violation.

**Evidence lives with the decision, not the class.** A measurement, a ruled-out hypothesis, or a
residual unknown behind a current decision goes in `docs/ai/decisions/<kebab-slug>.md`, one decision
per file, with six headings in this order: `# <title>`, `## Decision`, `## Why`, `## Evidence`,
`## Unknowns`, `## Referenced from`. `## Evidence` is the only place a bare date needs no marker;
every other date, in that file or any other, needs one. Every decision file must be pointed to by
path from a class doc comment, `AGENTS.md`, or a `docs/ai/*.md` file — an orphan decision file is a
guard failure on its own. A class doc comment that leans on a decision file keeps to four things,
eight lines total: what was measured, what was ruled out, what is still unknown, and what breaks if
the decision is reversed, closing with the path to the decision file. `PgTestConnectionString`'s
class doc, pointing at `docs/ai/decisions/pg-test-connection-pooling.md`, is the worked example.

**A comment says what the code cannot.** It answers one of: why this approach, what constrains it,
what breaks if the constraint is violated, or what is unverified. A comment that only restates what
the code already says gets deleted, not kept. A comment longer than eight lines that is not the four
evidence items above is a review defect, not a guard failure — review catches it.

**Write from the construct, not from memory.** Before writing a factual sentence about a piece of
code, open the construct it describes; after writing it, `grep` the sentence back against that
construct. A reviewer's suggested replacement wording is unverified text until it has gone through the
same check. A sentence that describes a different file names a construct in that file — a class, a
method, a test name, or a configuration key — so the next person to change that file can find the
sentence that describes it.

**What breaks.** `StaleNarrativeConventionTests` fails `dotnet test` on any banned word or bare date
without a marker, and on any PR/issue reference, in a comment or in prose across `AGENTS.md`,
`CLAUDE.md`, `docs/ai/**`, `src/**`, `tests/**`, the `.cs.template` files under `templates/`,
`frontend/src/**`, and `frontend/e2e/**`. The two root changelogs, `CHANGELOG.md` and `CHANGELOG.zh-TW.md`, are outside the
scan (`NarrativeScanScope` decides). This repository holds no manual. When `STRUO_MANUAL_ROOT` is
set, the guards also read the `.md` files under the directory it names (the extension matches in any
case), so the manual's repository runs them over its own text; a set variable naming a missing path
or a file fails the guards. The guard reads comment
bodies and markdown prose only. A quote-parity heuristic locates each comment start (`//`, `/*`,
`<!--`), and code outside comments — including string literals — is skipped by that heuristic; a
date in test data normally needs no marker. In markdown, fenced code blocks and inline code spans
are skipped, so a date inside one of those needs no marker either; a date inside comment or prose
text does. It also fails on a decision file missing one of its six headings or on an orphan decision
file nothing references by path.

**The guard is not exhaustive.** It checks the banned words and bare dates listed above, PR
and issue references, and a decision file's structure and references; anything else phrased
as history — `once X replaced Y`, `without the fix`, `must now …` — passes
the guard and is the reviewer's to catch.

### Anti-patterns this repository has actually had (both audiences)

| Anti-pattern | Instead |
|---|---|
| Change narrative: "this used to be X, now Y" | State the current behavior; see "Only the current state" above <!-- narrative-guard:allow: the rule quotes the phrase it bans --> |
| Investigation journal in prose | Doc comment of the class, plus a pointer |
| Same rule in N places | One home, links elsewhere |
| A summary that re-explains its own section | A checklist of steps |
| A note justifying a feature *not* built | Cut it |

The same applies to tests: a test asserting the **absence** of unimplemented behavior protects
nothing and constrains whoever later implements the feature. A test asserting a *negative* behavior
of code that exists ("never reorders rows client-side") guards a real path and stays.

### The changelog

`CHANGELOG.zh-TW.md` and `CHANGELOG.md` at the repository root are the one place in this
repository whose subject is the difference between versions, so the guard above does not scan them.
Their own rule: an entry tells the reader what this version changed relative to the one before it,
not what the earlier version was like in detail. Describe the earlier situation in one clause only
when the reader cannot act without it; otherwise state only what it is now. A `Breaking` entry names
the action — the configuration key to set, the step to run. Point at constructs (a class, a
configuration key, a chapter), never at line numbers.

Layout: an H1 and nothing else before the first version heading; newest version first; a version
heading carries the version and the date (`## 0.7.0 — 2026-09-23`; the example's date is in inline
code only because this file is scanned — the changelog itself is exempt and writes the heading bare).
Inside a version, breaking changes come first, as a GitHub alert: a `> [!CAUTION]` line, a bold `**Breaking**` line
(Chinese: `**破壞性變更**`), and the list quoted under it, so they cannot be missed;
then `### Added`, `### Changed`, `### Fixed` (Chinese: `### 新增`, `### 變更`, `### 修正`), only those
with content. There is no "unreleased" section: a change that alters behaviour a fork can observe — a
configuration key, a table or index name, an endpoint's shape, a public method's signature — adds
its entry, in the same pull request, under the heading of the version it will ship in; that heading's
date is written when the version is tagged. The Chinese file is the master text and the English file
follows its structure.

## Citing code from docs and comments

When documentation or a comment points **into this repository's own code**, cite the construct — a
class, method, branch, or a distinguishing property — rather than a line range, because line ranges
rot silently the first time someone inserts above them and nothing in CI catches it.
The deliberate exception is a citation into **pinned upstream SqlSugar source**, as in
`docs/ai/decisions/column-type-map-per-backend-literals.md`: that source is version-pinned and cannot
shift underneath us, so a line range there stays valid.

Enforced by `CodeCitationConventionTests`
(`tests/Struo.Tests.Template/Documentation/CodeCitationConventionTests.cs`), mechanically, for two of the
four shapes citations take. A citation that names a file extension (e.g. `SomeFile.cs:123`,
citation-guard:allow) is a violation only if the cited file resolves to a real path under `src/`,
`tests/`, `frontend/src/`, `schema/`, `docs/` or `templates/` (or is `AGENTS.md`/`CLAUDE.md`
itself) — a bare filename matches by basename anywhere under those roots, a directory-prefixed one
(as most upstream citations here are written) must match a real path suffix, and there is
deliberately no upstream-filename allowlist, which would go stale. A citation with no file extension
at all — a dotted `Construct.Member` name immediately followed by a hyphenated range — names no file
to check, so it is **always** a violation: there is no existence check for it to pass, and therefore
no per-citation upstream exception. Write upstream citations in the extension-anchored form, never
this one. A genuine false positive on ordinary prose (the test's own example is a version range like
"Supported Node.js: 20-22", `citation-guard:allow`) can only be cleared by putting the marker on
that same physical line — the guard checks line by line, so a marker on an adjacent line does not
help — and it is not a general-purpose suppression. The other legitimate use is a path a walkthrough
tells the reader to create, which cannot exist yet. Markdown fenced code blocks get no exemption
from this scan either — a citation written inside a fence is a real citation and stays caught. A
bare trailing number with no filename (`` `:145` ``) or a prose reference ("line 74") is not reliably
distinguishable from a port or a time and is not covered; a reviewer still has to catch those by hand.

A repo-relative path cited **without** a line number is checked for existence by the same test
(`BarePathCitations`). A candidate is a token that starts at one of the resolution roots above, with
or without a file extension, and it must resolve to a real file or directory. The check asks the
operating system, so a case error passes on Windows and fails on the Linux CI run. A path also
counts as existing when `<path>.example` does: a gitignored local file such as
`src/Struo.Api/appsettings.Development.json` is tracked as its `.example`, and is absent on a clean
checkout. A path in the frontend's own shorthand, which drops the leading `frontend/`, starts at the
wrong root and fails; write the full path. A token that starts anywhere else, such as an upstream
URL or `../src/x`, is not a candidate.

Not checked: globs; `<placeholder>` and `{placeholder}` segments; paths with a path segment equal to
`MyFork`, `MyApp`, `MyProject` or `Acme`, or starting with that name and a dot (the fork example
names); anything under `docs/_archive-local/`; and a path with a `:line` suffix (owned by the check
above). The two root changelogs, `CHANGELOG.md` and `CHANGELOG.zh-TW.md`, are outside the scan, since
they name paths that do not exist in the current tree. This repository holds no manual; when
`STRUO_MANUAL_ROOT` is set, the `.md` files under the directory it names are scanned too, labelled
`manual:<path under the root>`, and a chapter's citation of a sibling chapter's file name resolves
against those files. A cited path that does not exist is reported wherever it sits.

Every file under `docs/_archive-local/` — including this repository's own specs and audit
records — is excluded from the walk entirely (`CodeCitationConventionTests`'s
`ExcludedRelativePrefix`), which cuts two ways: a line citation written in a spec is never scanned, and
a citation elsewhere that points at a file under that directory never resolves, so it is never reported
either. A green run says nothing about that directory's own citations.

## Naming

- **C# types and members**: PascalCase, standard .NET convention throughout `src/` and `tests/`.
  Interfaces are prefixed `I` (`IItemRepository`, `IMetadataProvider`, ...).
- **Database tables and columns**: base names are lower-case, plural, snake_case (`languages`,
  `file_translations`, `media_folders`, `user_roles`) — every framework and sample entity declares one
  via `[SugarTable]`. The 12 framework tables are created under
  `Database:TablePrefix` + base name, default `struo_` (`struo_users`). Two mechanisms apply the prefix:
  `TableNaming` covers the 11 `FrameworkEntityTypes.All` entities, through `SqlSugarClientFactory`'s
  `EntityNameService` hook, and `StruoVersionTableMetaData.TableNameFor` covers `schema_versions`. Any
  code that needs a physical name resolves it through `EntityMaintenance.GetTableName` — never a
  literal; a migration is the exception and uses `StruoMigration.FrameworkTable("<logical>")`, since it
  never references entity classes. Sample and fork tables carry no prefix. Columns
  follow SqlSugar's default lower-casing of the CLR property name.
- **Collection/field JSON names**: camelCase on the wire (`fileName`, `createdAt`) — the outbound
  `JsonSerializerOptions` are `JsonSerializerDefaults.Web` throughout (see `EnvelopeJsonOptionsHolder`,
  `src/Struo.Api/Http/EnvelopeJsonOptionsHolder.cs`, and the MVC `JsonOptions` configured in
  `StruoCmsServiceRegistration.AddStruoMvc`), and `MetadataScanner` derives each field's camelCase name from the CLR property name.
  Every REST `JsonSerializerOptions` that carries a `DateTime` includes `UtcDateTimeJsonConverter`.
- **Migration files**: one FluentMigrator class per file, versioned `yyyyMMddHHmm`
  (`[Migration(202610080000, "Description")]`) and named `<version>_<Name>.cs`; the version is the apply
  order, and a migration that may already be applied anywhere is never edited. `make:migration` writes
  the skeleton and picks a version that does not collide.
- **Frontend field interfaces**: camelCase string literals (`richText`, `multiSelect`, `checkboxGroup`)
  mirroring the backend `FieldInterface` enum member names. Nothing generates one from the other — a new
  backend member must be added to `frontend/src/lib/fieldTypes/types.ts` **and** given a component in
  `registry.ts` by hand — but the sync is enforced, not honour-system: the schema contract
  ("Tests per layer" below) fails on a member the frontend has no mirror for.
- **Test class/file names**: one test class per source concept, named `<Subject>Tests.cs`
  (`ItemsEndpointTests.cs`, `MetadataScannerTests.cs`, `TemplateInvariantsTests.cs`) or
  `<subject>.test.ts` for frontend unit tests, co-located next to the source file it covers
  (`frontend/src/lib/buildItemPayload.ts` / `buildItemPayload.test.ts`).
- **M2M junction payload on read**: a fixed, reserved key, `_junction`, attached by `RelationExpander`
  to each `deep`-expanded target row of a many-to-many relation whose junction carries payload (below)
  — not derived from the junction collection's own name, and not present at all on a payload-free
  relation. GraphQL's generated type/field names around the same feature (`<Parent><Rel>Link`,
  `<Parent><Rel>Junction`, `<Parent><Rel>LinkInput`, `<rel>Links`) are the ordinary
  `Pascal`/`Camel` mechanical naming above, applied to the relation's owning collection and relation
  name (`SchemaTypeMapper.LinkTypeName`/`JunctionTypeName`/`LinkInputName`/`LinksFieldName`).
- **`FormModel.relations` value shapes**: three possible shapes per relation name — a bare `string` (or
  `null`, `frontend/src/lib/parseItemToForm.ts`'s `nested?.id ?? null`) for a many-to-one, a `string[]`
  for a `tagSelect` relation whose junction carries no *visible* payload and no `SortField`, or a
  `RelationLink[]` (`{ id, junction }`, `frontend/src/types/itemForm.ts`) for a `tagSelect` relation
  with either. `usesLinksEditor` (`frontend/src/lib/junctionLinks.ts`) is the single point that decides
  which shape a given relation uses, so `RelationInput`, `buildItemPayload`, and `JunctionLinksEditor`
  never diverge on the question. `buildItemPayload` sends `{id, ...payload}` object elements — rather
  than bare ids — only when three things all hold: the caller passed a `resolveCollection`, the
  relation has at least one visible payload field, and `canWriteJunction` (also `junctionLinks.ts`)
  returns true for it.

## Database access and the shared client

`ISqlSugarClient` is a singleton `SqlSugarScope`; each logical async flow gets its own inner client,
connection and transaction. Two rules keep that true:

- Run database work in async methods. SqlSugar picks the inner client from the call stack, and a
  member access with no async frame (a sync lambda in `Task.Run`, a sync timer callback, a sync job)
  gets a thread-local client that unrelated work on the same pool thread reuses.
- Use `CopyNew()` only for work that relies on nothing the configure action sets up. The copy takes
  the hooks of the inner client it is copied from, still bound to that client's cancellation token
  and connection tracking, has SqlSugar's own command timeout instead of
  `Database:CommandTimeoutSeconds`, and shares the parent's soft-delete filter provider.
  `DbReadinessCheck` is the in-repo example.

A fork's `ICurrentUserAccessor` must not be scoped and must read the user on each call: `AuditAop`
captures the accessor when the client is built, and registering it as scoped stops startup.

A flow that touches the scope before it forks children (`Task.WhenAll`, parallel resolvers) hands them
that one client, so touch it inside the async callee that does the work. The decision and measurements
are in `docs/ai/decisions/sqlsugarscope-per-request-cost.md`.

## Column type mapping

When a property needs a DDL column type other than SqlSugar's default C#-type mapping, prefer
`[ColumnShape]` (`src/Struo.Infrastructure/Persistence/ColumnShape.cs`) over a literal
`[SugarColumn(ColumnDataType = "...")]`: the shape is a dialect-neutral enum member (`LongText`,
`TimestampWithTimeZone`, `Timestamp`) that `ColumnTypeMap.For`
(`src/Struo.Infrastructure/Persistence/ColumnTypeMap.cs`) resolves to the correct per-backend
literal inside `SqlSugarClientFactory`'s `EntityService` hook (`Timestamp` sets a literal on
MySQL/MariaDB only and keeps SqlSugar's default `DateTime` type elsewhere), so the same property is
*designed* to work unchanged on PostgreSQL, MySQL, SQL Server, Oracle, and SQLite. The literals
are read back from a live instance whenever the suite runs on PostgreSQL, SQL Server, MySQL or
MariaDB; the Oracle literals are chosen to be syntactically valid and are not verified against a
live instance (`docs/ai/decisions/column-type-map-per-backend-literals.md` has the full evidence
trail, including the parenthesised-literal edge case on SQL Server/MySQL). A fork
that only ever runs one backend is free to write `[SugarColumn(ColumnDataType = "...")]` directly
instead — that convention is respected too, just at lower precedence.

**Contradicting declarations are rejected at startup.** `ColumnDeclarationCheck`
(`src/Struo.Infrastructure/Metadata/ColumnDeclarationCheck.cs`) runs from `MetadataScanner` for
every `[CmsField]` property that has a column, in collections, translation entities and junction
collections. It throws a `MetadataException` naming `Class.Property` and both declarations for:

- `[ColumnShape]` or `ColumnDataType` on a `JsonColumnInterfaces` member;
- `[ColumnShape]` or `ColumnDataType` beside `IsJson`, or on a property of a structured type;
- a structured-type property (`StructuredType.Is`: not a primitive, enum, `string`, `decimal`, `Guid`,
  date or time type, or `byte[]`) on any interface except `JsonColumnInterfaces` and `Hidden`, with or
  without `IsJson`;
- a property of the `Json` interface that is not a `string`;
- a property whose type is `object`, or contains one (`ObjectInType.Find`: a type argument, an
  array element type, or a public property of a type outside the `System` and `Microsoft`
  namespaces and their sub-namespaces, to any depth, each type visited once; a type with no
  namespace is walked) or holds untyped elements (a non-generic `IEnumerable`), on any interface
  except `Json`, which gets the `string` rule; the walk covers the child type of a `Repeater`, and a
  structured type on a single-value interface is reported for the interface before the `object`;
- a property whose type its interface does not accept (`InterfacePropertyTypes`,
  `src/Struo.Infrastructure/Metadata/InterfacePropertyTypes.cs`: one table, matched on the exact
  type, so `List<string>` is not `string[]` or `IList<string>`), including a type no interface
  accepts (`DateOnly`, `TimeOnly`, `TimeSpan`, `char`, `DateTimeOffset`, enums, `short`, `byte` and
  the unsigned integers, with their `Nullable<T>`); the message names the types the interface holds
  and the interfaces that hold the property's type;
- `[SugarColumn(IsJson = true)]` on a property that is not of a structured type;
- `[ColumnShape(LongText)]` on a property that is not `string`, `[ColumnShape(Timestamp)]` or
  `[ColumnShape(TimestampWithTimeZone)]` on one that is not `DateTime` or `DateTime?`;
- `[ColumnShape]` beside `ColumnDataType`;
- a `ColumnDataType` that `ColumnTypeFit` (`src/Struo.Infrastructure/Metadata/ColumnTypeFit.cs`: a
  closed table of property type and column type name) lists as contradicting the property type,
  each with its `Nullable<T>`: `DateTime` with `timestamptz`, `timestamp with time zone` or
  `datetimeoffset` (only `[ColumnShape(TimestampWithTimeZone)]` makes the framework read and write
  the column as a UTC instant, on PostgreSQL and SQL Server; without it the database takes the
  clock digits, in the PostgreSQL server's time zone and as UTC on SQL Server, PostgreSQL returns
  `Kind = Local` on every read, and the unshaped SQL Server column breaks the facet of a zone-less
  `DateTime` column); `int` with `bigint` or `smallint`; `long` with `int`, `integer` or
  `smallint` (the integer names SQL Server has whose reader types share one entry of the ORM's
  row-binder cache; only SQL Server fails, in one facet order, but the rule is the same on every
  backend); `int` or `long` with `tinyint(1)` (the MySQL driver reads it as a boolean); `decimal`
  with `real`, `float`, `float4`, `float8`, `double` or `double precision` (a binary
  floating-point column rounds the value: a single-precision type returns 12345.6789 as 12345.68
  or 12345.7, a double-precision type returns 12345678901234.5678 as 12345678901234.6, and
  filters, facets and sums on it are wrong); `decimal` with `decimal`, `numeric`, `dec` or `fixed`
  and no precision (the column has scale 0 on MySQL and MariaDB, and on SQL Server for `numeric`
  and `dec`, so 12345.6789 reads back as 12346); `bool` with `varchar`, `nvarchar`, `char`,
  `nchar`, `character`, `character varying`, `bpchar`, `text`, `ntext`, `tinytext`, `mediumtext`
  or `longtext` (a string column is not read back as a bool: where the write succeeds, the read of
  the row and the facet fail). The name is matched by its words: case and a parenthesised length
  are ignored (the length matters only for `tinyint(1)`, and for `decimal`, `numeric`, `dec` and
  `fixed`, which are listed only when written without one), a word wrapped whole in brackets,
  double quotes or backticks is one word, brackets inside a word make another type (`int[]`),
  trailing column modifiers such as `not null` are skipped, `double precision` counts as `double`
  and `character varying` as `character`, and `array` after any name makes another type;
  `unsigned` and `zerofill` are column modifiers after `real`, `float`, `double`, `decimal`,
  `numeric`, `dec` and `fixed` (`float unsigned` is `float`, measured on MySQL and MariaDB) and
  make another type after any other name. Any other name passes,
  `timestamp with local time zone`, `decimal(18,4)`, `bit`, `boolean` and `string` included.
  `ColumnDataTypeFitTests` pins the table;
- `[SugarColumn(IsNullable = false)]` on a property that `ClrNullability.GivesNullableColumn`
  makes nullable (`Nullable<T>` or `string?`).

A `Repeater` sub-field has no column, so only the type checks run on it
(`ColumnDeclarationCheck.RequireSubFieldType`: the interface table and the `object` walk above), and
none of them runs when the `Repeater` property carries `[SugarColumn(IsIgnore = true)]`.
`RepeaterSubFieldNullabilityCheck` refuses a sub-field of a value type that is not `Nullable<T>`: a key
left out of a row binds to the type's default, so `Required` can never fail and a blank row is never
dropped by `RepeaterFieldValidator`. A sub-field no request body can set (`FieldSetterCheck.CanBeSetByRequest`,
the rule `RequireReadOnlyRowFieldsUnbound` uses) is exempt; the first offender is reported.
`RepeaterFieldValidator` drops a row in which every sub-field that is not `ReadOnly` is missing: a
`ReadOnly` sub-field takes no part in that test, so a computed value never keeps a blank row. A
`MultiSelect` or `CheckboxGroup` property with no `[CmsOptions]`, or one that lists no value, is
rejected by `MetadataScanner.RequireOptionsForChoice`. A `[CmsField]` on a static or non-public
property of a collection class, a translation class, a `Repeater` child type or a base class of
one is refused by `FieldDeclarationCheck.RequirePublicInstanceFields`: the scan reads public
instance properties only. `FieldInheritanceCheck` refuses a `[CmsField]` declaration lost through
an override or a `new` member that carries none, and `FieldSetterCheck` a writable field no write
can bind (`docs/ai/decisions/cmsfield-is-a-public-instance-property.md` has the accepted shapes).
`TranslationReadOnlyCheck` refuses `ReadOnly = true` on a translation class field, which a
translations payload writes all the same.
`ColumnOverrideCheck` refuses an override that does not repeat a base declaration's
`[SugarColumn]`, on collection, translation and junction types
(`docs/ai/decisions/an-override-repeats-sugarcolumn.md`). A
`[CmsRelation]` property is checked at
scan, and each refusal is a `MetadataException` that names the relation by the class declaring it
and says what to declare. `MetadataScanner.ScanRelations` refuses one that is static or not public
(`RelationDeclarationCheck.RequirePublicInstanceRelations`) and one with no `[Navigate]`;
`RelationInheritanceCheck` refuses one lost through an override or a `new` member that does not
repeat it; `NavigateShape` refuses an unsupported `[Navigate]` form and a many-to-one or one-to-one
foreign-key name that is no property of the declaring entity.
`MetadataScanner.ValidateJunctionKeyProperties` requires both key names of a many-to-many to be
properties of the junction type and runs before the other junction checks.
`MetadataScanner.ValidateCollectionPrimaryKeys` requires every collection to have exactly one
property that carries `[SugarColumn(IsPrimaryKey = true)]` on its own declaration.
`RelationDeclarationCheck.Require` then refuses a key that names a property without a column, a
one-to-many child key the target collection's class does not declare, a many-to-many whose two
keys are one property, an `OnDelete` other than the default on a to-many relation, and, through
`SortFieldCheck`, a `SortField` that is not on a many-to-many, names no junction property, names a
key or the primary key, has no column or no setter, or has a type the link writer cannot order by.
`MetadataScanner.ValidateRelationKeyTypes` last compares the type of each key with the type of the
primary key it points at, each without `Nullable<T>` and with no integer widening. Every name is
matched exactly; `[SugarColumn]` is read off the property's own declaration, as SqlSugar reads it
(`KeyLookup`); and a target or element type is resolved by collection name to the scanned
collection class, which is how `RelationshipGraph` resolves a relation. A target whose name is no
scanned collection is not compared, and `RelationshipGraph` refuses it when the host starts.
`InterfacePropertyTypeMatrixTests`, `InterfacePropertyTypeMessageTests`, `NavigateForeignKeyTests`,
`KeyDeclarationCheckTests`, `RelationKeyTypeCheckTests`, `RelationDeclarationCheckTests` and
`SortFieldCheckTests` pin these; `docs/ai/decisions/relation-key-and-primary-key-declarations.md`
holds the measurements.

`WritableInput.RequireAny` (`src/Struo.Api/GraphQl/WritableInput.cs`) stops the host at startup,
with a message that names the collection, when its GraphQL create input type would have no field,
when a collection with a translation sidecar has no writable translatable field, and when a
`Repeater` has no sub-field that is neither `Hidden = true` nor `ReadOnly = true`;
`WritableFieldsStartupTests` pins it.

`ColumnDeclarationGuardTests` and `NullableNotNullGuardTests` pin each rule and the allowed
neighbours. A `[CmsField]` property of a structured type is mapped as a JSON column without `IsJson`
(`ApplyStructuredAsJson`); `[Navigate]` and `[CmsTranslations]` lists carry no `[CmsField]` and are
ignored columns.

An entity the scanner never sees, such as a fork's non-collection entity used straight through
`ISqlSugarClient`, gets only the column convention. `ApplyColumnShape` refuses `[ColumnShape]` on a
JSON-column interface there with a `MetadataException` on first use. `[ColumnShape]` wins over an
explicit `ColumnDataType`, and `ColumnDataType` beside `IsJson` is honoured.
`ColumnTypeMapTests` pins all three. The same hook maps a structured `[CmsField]` property to a JSON
column there whatever its interface; only the scanner checks the interface.

Core itself must never assign a vendor type literal to an entity column outside two places —
`ColumnTypeMap.cs`, and `SqlSugarClientFactory`'s SQLite identity-column rewrite (which sets
`DataType = "INTEGER"` on a SQLite identity primary key); they are the only spots in `src/` that do.
The migration runner's MySQL type map (`Utf8Mb4MySqlTypeMap`) also holds type literals, for the two
text types only, but it renders migration DDL and assigns nothing to an entity column. An empty
MySQL/SQL Server/Oracle database fails `InitTables` outright on a type name that only exists on
PostgreSQL, so any `[SugarColumn(ColumnDataType = ...)]` added to a framework entity must go through
`[ColumnShape]` instead.

## Translation sidecar unique index

A translation sidecar's `(fk, locale)` UNIQUE index — the constraint that keeps at most one translation
row per parent per locale — is **derived, not declared**: nothing on `FileTranslation` or
the blog sample's `ArticleTranslation` names the pair. `TranslationSidecarIndexPolicy`
(`src/Struo.Infrastructure/Persistence/TranslationSidecarIndexPolicy.cs`) resolves the group name from
each collection's already-scanned `Translation` metadata, and `SqlSugarClientFactory`'s
`ApplySidecarUniqueGroup` comment has the stamping mechanism. The stamped group shapes the
composite `UNIQUE` that `make:migration --entity` generates for the sidecar, that unit-harness CodeFirst
creates, and that `SchemaChecker` expects, with no attribute on the entity at all.

`SqlSugarClientFactory.Create` takes the policy as an optional third parameter defaulting to
`TranslationSidecarIndexPolicy.None` (no sidecars, no uniques). `AddStruoInfrastructure`
(`src/Struo.Infrastructure/DependencyInjection/ServiceCollectionExtensions.cs`) registers the real policy
as a singleton built from `IMetadataProvider.GetCollections()` and resolves it into the `ISqlSugarClient`
factory registration, so any host going through DI gets the derivation for free. A fork that constructs
`SqlSugarClientFactory.Create` itself — bypassing `AddStruoInfrastructure`'s registration, or calling it
outside DI entirely — must pass `TranslationSidecarIndexPolicy.FromMetadata(metadata.GetCollections())`
explicitly; omitting it silently falls back to `None`, so a generated sidecar migration, a CodeFirst
table and the checker's expectations all carry no unique index, and nothing reports the gap. With the
DI-built client, `SchemaChecker.Check`
(`src/Struo.Infrastructure/Migrations/Schema/SchemaChecker.cs`), run at Development startup, catches a
migration that left the `(fk, locale)` index out: it fails startup with the findings. A hand-built
client without the policy expects no such index, so it hides the gap.

`TranslationStore.SyncTranslationsAsync` updates an existing locale's row in place, inserts a
missing locale's row, and deletes by primary key only the stored rows of the locales it is asked to
delete. A translatable parent therefore relies on its own version check (the `AuditableEntity`
optimistic lock in the repository's update, which runs first in the same transaction) to keep two
concurrent updates of the same item apart: without it, both could read the locale as missing and
both insert, and the `(fk, locale)` unique index would reject one.

## Many-to-many junction payload

A relation's payload field list — which of a junction collection's `[CmsField]`s (beyond its two
foreign keys and the relation's `SortField`) are exposed as the link's own data — is computed in
exactly one place: `MetadataScanner.ResolveJunctionPayloadFields`
(`src/Struo.Infrastructure/Metadata/MetadataScanner.cs`), which excludes the two FKs and the sort
column and keeps only the fields that survive the `!IsSystem && !ReadOnly` filter, writing the
surviving names into `RelationMetadata.JunctionPayloadFields`. `RelationshipGraph.JunctionPayloadOf`
(`src/Struo.Infrastructure/Metadata/RelationshipGraph.cs`) never re-derives that list; it only
resolves those already-chosen names into CLR properties (plus each field's `Hidden` flag) as
`M2MDescriptor.JunctionPayload`. Every downstream consumer — the REST mixed-array write binder
(`ItemWriteSideSync.SyncM2MAsync`), the diff-and-patch sync (`ManyToManySync`), the `_junction` read
projection (`RelationExpander`), revision snapshots
(`RevisionSnapshotBuilder`/`RevisionSnapshotRedactor`), and the GraphQL `<rel>Links` surface
(`CollectionSchemaBuilder`) — reads `M2MDescriptor.JunctionPayload` through `JunctionPayloadOf`
rather than re-deriving which fields count as payload; a field only reaches any of those surfaces if
`MetadataScanner.ResolveJunctionPayloadFields` already excluded it from "structural" (the two FKs,
and the sort column when the relation declares one) and it survived the `!IsSystem && !ReadOnly`
filter applied there.

A many-to-one foreign key that is not a declared field is filterable, sortable and aggregatable, so
`QueryValidator` requires `CanRead` on the relation's target for it, as the facet path does
(`DenyUnreadableFacetTarget`): a 403 `Read not permitted on '<target>'.`. A foreign key that is a declared,
visible field needs no such grant because an item read returns it, and a relation to the collection itself
needs none beyond the grant the request holds. Nested `deep` filters and sorts go through the same check.

A many-to-many relation's write-side array element (REST body key, or GraphQL `<rel>Links` entry
after `MutationResolvers.FoldLinks` folds it into the REST shape) is one of two forms: a **bare id**
(link this target, leave its junction row's payload untouched) or an **object** `{ id, ...payload }`
(link this target and merge the named payload fields into its junction row).
When the same id appears more than once in one array, an object always outranks a bare id, between
two objects the later one wins, and the order of first appearance is the sort order
(`ItemWriteSideSync.SyncM2MAsync` enforces it).

## File organization

Both `Struo.Application` and `Struo.Infrastructure` are organized **by feature area**, not by technical
role, though the two projects don't carry identical folder sets — each only has the folders its own
concerns need. `Struo.Application`: `Abstractions/`, `Changes/`, `Configuration/`, `Files/`,
`Localization/`, `Metadata/`, `Query/` (with `Query/Read/`, `Query/Write/` and `Query/Projection/`
sub-folders, plus `Query/Write/Validators/`), `Revisions/`, `Search/`, `Security/`, `Settings/`.
`Struo.Infrastructure`: `Changes/`, `DependencyInjection/`, `Files/`, `Health/`, `Identity/`,
`Localization/`, `Metadata/`, `Persistence/`, `Query/`, `Revisions/`, `Security/`, `Settings/` — it
additionally owns `Identity/` (the concrete user/role/permission entities and SqlSugar wiring),
`DependencyInjection/` (the general-purpose `AddStruoXxx` extension methods — `AddStruoData`,
`AddStruoFiles`, `AddStruoMetadata` (two overloads), `AddStruoInfrastructure`; the four host-specific
ones — `AddStruoAuth`, `AddStruoCors`, `AddStruoOidc`, `AddStruoGraphQl` — live in `src/Struo.Api`
instead), `Health/`, and `Persistence/` (SqlSugar client/migration plumbing), none of which
`Struo.Application` has any need for. `Struo.Api` mirrors this: `Controllers/`, `GraphQl/`,
`Http/`, `Auth/`. `tests/Struo.Tests` mirrors the same feature folders (`Metadata/`, `Query/`, `Api/`,
`Files/`, `Identity/`, ...) so a change to one feature's production code has an obvious, adjacent home
for its test. New code should follow the same pattern: add to (or create) a feature-named folder rather
than a generic `Services/`/`Helpers/`/`Utils/` bucket, and keep files small and single-purpose — a
generic bucket has no matching folder in `tests/Struo.Tests`, so its tests end up scattered and a later
reader cannot tell from the tree which feature a change touches (the codebase's existing files split by
responsibility rather than by layer role — e.g. `ItemDeserializer`, `ItemProjector`, `QueryValidator`,
`FieldValidatorRegistry` are separate files even though they all serve `ItemService`).

## Error handling and the response envelope

Every REST response — success or error — is wrapped in one of two shapes by `EnvelopeResultFilter`
(`src/Struo.Api/Http/EnvelopeResultFilter.cs`), an `IAlwaysRunResultFilter`:
- Success: `{ "success": true, "data": ..., "meta"?: { "total", "limit", "offset" } }` — `meta` is
  omitted entirely (never emitted as `null`) unless the action returned a paginated `PagedResult`.
- Error: `{ "success": false, "error": { "code", "message", "details"?: [{ "field", "message", "locale"?, "kind"? }], "traceId"? } }` —
  `details` is present only for the `VALIDATION` code and for the `BAD_USER_INPUT` that a missing
  required translation, an invalid translation value, a duplicate translation locale, a required field
  with no value, a value of the wrong shape or a string that holds U+0000 raises; `field` names the
  body property (the repeater field for a problem inside one of its rows) and `locale` appears only on
  the entries for a translation field. `kind` is `"required"` only on an entry whose `field` is the field
  whose value is missing (`QueryErrorKinds.Required`); every other entry omits it. The GraphQL `details`
  error extension carries the same entries. `traceId` is the request trace id the request
  log records; `RequestTraceId.For` supplies it.

`Envelope.Success`/`Envelope.Error` (`src/Struo.Api/Http/Envelope.cs`) are the only helpers that
should construct these shapes; a controller action that needs a bare error response uses
`ApiResults.Fail(status, code, message)` (`src/Struo.Api/Http/ApiResults.cs`) rather than
hand-building an `ObjectResult`, so `EnvelopeResultFilter`'s idempotency check (already-an-envelope
→ left untouched) keeps working. Domain exceptions are mapped to the stable `ErrorCodes` set
(`src/Struo.Api/Http/ErrorCodes.cs`) by `DomainErrorMap` (`src/Struo.Api/Http/DomainErrorMap.cs`) —
the single source of the exception→code mapping, shared verbatim by REST's `StruoExceptionHandler`
and GraphQL's `StruoErrorFilter` so the two protocols cannot drift apart. A new domain exception
type that should surface a client-safe message needs a new arm in `DomainErrorMap.Map` (and, if it
needs a REST status other than the fallback 500, in `DomainErrorMap.StatusFor`); a fork's own error derives
from `StruoDomainException` (`src/Struo.Domain/StruoDomainException.cs`, status 400 to 499 enforced in the
constructor), which `DomainErrorMap.Map` matches first and `DomainErrorMap.StatusFor(exception, code)` reads
the status from, so it needs no arm; anything left
unmapped collapses to `INTERNAL_SERVER_ERROR` with a masked generic message — the real exception is
logged server-side, never leaked to the response. See the manual's chapter "REST API Conventions".

Two request-body failures are answered as client errors without an arm in `DomainErrorMap`. A malformed GraphQL
request (HotChocolate's `InvalidGraphQLRequestException`, an error with no path) is stamped `BAD_USER_INPUT`
in `StruoErrorFilter` with the parser's message and is not logged; the same exception raised by a resolver has
a path and stays masked. An upload whose form read times out (Kestrel's 408) becomes
`RequestBodyTimeoutException`, a `StruoDomainException` with status 408 and `BAD_USER_INPUT`.

Kestrel's `BadHttpRequestException` has two arms in `DomainErrorMap`: its 413 maps to
`PAYLOAD_TOO_LARGE`, and any other 4xx (a body read that timed out or that the server rejected) maps
to `BAD_USER_INPUT` with `JsonBodyLimitMiddleware.UnreadableBodyMessage` and keeps the status of the
exception; one whose status is not 4xx stays masked. On `/graphql` the same failures are answered
before the GraphQL server runs: `JsonBodyLimitMiddleware` reads the body of a request that has one,
up to the cap, and answers a 4xx read failure in the `errors` shape, and `GraphQlQueryStringCheck`
(`src/Struo.Api/Http/GraphQlQueryStringCheck.cs`) refuses a `GET` whose `variables` or `extensions`
value is not JSON of a kind the GraphQL server takes. `GraphQlRequestShapeTests` holds the
measurements those two checks rest on. The same middleware refuses a `multipart/form-data` request
to `/graphql` with 415 and `BAD_USER_INPUT` before reading it: the GraphQL schema has no upload
type. `RequestBodyReadLog` (`src/Struo.Api/Http/RequestBodyReadLog.cs`) writes the one Warning of a
body read the server failed with a 4xx other than 413, from the middleware on `/graphql` and from
`StruoExceptionHandler` elsewhere; the upload reader writes its own Warning for a form read that
timed out. A refused request shape writes none, and neither does a read that fails after the client
has left: the middleware lets that one end as a cancellation. A `/graphql` body read that fails
in any other way, a cancellation aside, is answered by the middleware as 500 in the `errors` shape
with `INTERNAL_SERVER_ERROR` and `DomainErrorMap.InternalErrorMessage`, and the middleware logs it
once at Error with the exception (`RequestBodyReadLog.GraphQlFailed`), so a failed `/graphql` body
read is not answered in the REST envelope.

`SearchUnavailableException` (`src/Struo.Domain/Query/SearchUnavailableException.cs`) is the one
exception `DomainErrorMap.Map` does **not** surface verbatim: it maps to `ErrorCodes.SearchUnavailable`
(`SEARCH_UNAVAILABLE`/503) with the fixed client-facing message
`DomainErrorMap.SearchUnavailableMessage` ("Search is temporarily unavailable.") rather than the
exception's own `Message`, since a fork's `ISearchProvider` may put an internal host or endpoint into
that message — it is logged server-side at `Warning` (both `StruoExceptionHandler` and GraphQL's
`StruoErrorFilter`) and never reaches the response.

A database that cannot serve the request maps to `ErrorCodes.DatabaseUnavailable`
(`DATABASE_UNAVAILABLE`/503) with the fixed message `DomainErrorMap.DatabaseUnavailableMessage` and
a `Retry-After` header of `Database:UnavailableRetryAfterSeconds`. REST and `/graphql` both answer
503, and the provider's own error is logged at `Warning` only. `DomainErrorMap.Map` asks
`IsDatabaseUnavailable` after the unique-key and deadlock checks. Code that opens a transaction goes
through `TransactionRunner` or `DatabaseTransaction`
(`src/Struo.Infrastructure/Persistence/DatabaseTransaction.cs`), so a begin or a commit that finds
the connection gone is reported the same way and a rollback leaves no transaction on the client. The
rules and the per-backend measurements are in
`docs/ai/decisions/a-database-that-cannot-serve-answers-503.md`.

A registered `IItemChangeListener` (`src/Struo.Application/Changes/IItemChangeListener.cs`) that throws
follows a different rule from every exception above: it never reaches `DomainErrorMap` or the envelope
at all. `ItemChangeNotifier` (`src/Struo.Infrastructure/Changes/ItemChangeNotifier.cs`) catches it
directly, logs it at `Error`, and moves on to the next listener — the write already committed before
notification ran, so the response the caller receives is exactly what it would have been with no
listener registered (or a listener that succeeded). There is no error code for a listener failure and
none is ever surfaced client-side.

## Input validation at boundaries

- **Query DSL** (filter/sort/search/fields/deep/facets/aggregate paths): validated and whitelisted
  by `QueryValidator` (`src/Struo.Application/Query/QueryValidator.cs`) against the scanned
  `CollectionMetadata` before any SQL is built — an unknown field or relation path is rejected
  with `QueryException` / `BAD_USER_INPUT`, never passed through to the ORM. `QueryValidator` also
  enforces RBAC, not just metadata shape: `DenyUnreadableHops` walks a dotted filter/sort path hop
  by hop and throws `PermissionDeniedException` on the first collection the caller cannot read (a
  `_junction` segment's read grant is checked against the junction collection at the same point).
  The relation-quantifier tokens `_some`/`_none`/`_junction` (`some`/`none`/`junction` in GraphQL)
  are reserved exactly like `_and`/`_or` — `FilterReservedTokens.All`
  (`src/Struo.Application/Query/FilterReservedTokens.cs`) is the single source of that set, and a
  field or relation named one of them fails fast at startup. Every relation filter — a dotted
  path, a `_some`/`_none` quantifier, or a translatable-field condition reached at any hop — is
  pushed down into a nested SQL subquery by `FilterTranslator`
  (`src/Struo.Infrastructure/Query/FilterTranslator.cs`, `FilterTranslator.Subquery.cs`) rather
  than resolved to an in-memory id set first; that subquery never clears the target collection's
  soft-delete filter, regardless of the outer request's own `?deleted=`. This translator
  hand-assembles exactly four SQL string forms and nothing else, every other fragment of SQL text
  coming from SqlSugar's own `ToSql()`, never a hand-built dialect-specific string — see
  `AGENTS.md`, "Invariants", for the full enumeration (its first raw-SQL exception). Sort assembles no SQL text: `OrderByExpressionBuilder`
  (`src/Struo.Infrastructure/Query/OrderByExpressionBuilder.cs`) returns typed sort-key lambdas and
  `SqlSugarItemRepository.RunQueryAsync` chains them as typed `OrderBy` calls, binding a translatable
  sort's locale as a SQL parameter. Every filter value `ValueConditions` renders
  into a `ConditionalModel` is read and formatted with `CultureInfo.InvariantCulture`, and
  `AddStruoCms` sets the host process's own default culture to invariant at startup — needed
  because SqlSugar re-parses that same rendered value back with `CultureInfo.CurrentCulture`
  (keyed off `CSharpTypeName`), so the two sides must agree or a decimal/DateTime literal silently
  comes out wrong under a non-invariant culture; a headless JSON API has no culture-formatted
  output of its own to lose by running invariant — see the manual's chapter
  "Querying: Filters, Sorting and Pagination", section "Field allowlist and path validation", for
  whitelisting and unknown paths, and its chapter "Querying: Projection, Deep Expansion, Facets and
  Aggregates", section "Deep expansion (`deep=`)", for the depth cap. `facets=`/`aggregate[<op>]=`
  (the sections "Facet counting (`facets=`)" and "Aggregates (`aggregate[<op>]`)" of that chapter)
  are validated the same way, by the same `QueryValidator`, with their own whitelist: a facet path is
  at most one relation hop, never a quantifier or `_junction` segment, its own/leaf field's interface
  must be in `FacetPathResolver.Facetable` (excludes long-form text, every multi-value interface,
  structured payloads, `Hidden`, and the Password interface), and a relation hop's target collection needs its own read grant,
  checked before the path's shape is resolved — same permission-first ordering `DenyUnreadableHops`
  uses for a dotted filter path.
  `FacetFilterPruner.Prune` (`src/Struo.Application/Query/FacetFilterPruner.cs`) then removes
  every filter condition on a facet's own field/relation family (the FK column, any
  `<relation>.`-dotted path, and a `_some`/`_none` predicate against that relation all count as
  one family) before that facet is counted — a pure function over the already-validated
  `FilterNode` tree, never touching `search` or the separately-validated `aggregate` spec.
  `ValidateAggregate` checks an op against a fixed interface-compatibility table (`count` on any
  own field; `sum`/`avg` only `Number`/`Slider`/`Rating`; `min`/`max` those plus
  `Date`/`DateTime`) before any aggregate SQL runs. `FacetQueries`
  (`src/Struo.Infrastructure/Query/FacetQueries.cs`, `FacetQueries.Leaf.cs`) and
  `AggregateQueries` (`src/Struo.Infrastructure/Query/AggregateQueries.cs`) hold to the same
  typed-API-only rule as `FilterTranslator` above — `GroupBy`/`OrderBy`/`Select` are always given
  a runtime-built `Expression<Func<T, …>>` lambda, never a string, and the one subquery each needs
  (a to-many facet's filtered-root-ids side query) goes through the same
  `SubQueryConditional.Wrap` this section's raw-SQL exception already covers, not a new one. A
  registered `ISearchProvider`'s returned candidate ids are a **trust boundary distinct from user
  input**: `SearchCandidateResolver` (`src/Struo.Application/Search/SearchCandidateResolver.cs`)
  parses each one to the collection's primary-key CLR type (only `Guid` or an integer type is
  accepted — anything else is refused) and caps the count at `Query:MaxSearchCandidates`. Both a
  rejected PK type/unparsable id and an over-cap count throw `InvalidOperationException` (→
  `INTERNAL_SERVER_ERROR`/500) rather than `QueryException` (→ `BAD_USER_INPUT`/400) — the
  violation is the fork's provider misbehaving, not something the caller sent, so it must not be
  reported as a client mistake. See the manual's chapter "Extension Points",
  section "Search provider: `ISearchProvider`".
- **Write bodies**: `ItemDeserializer` (`src/Struo.Application/Query/Write/ItemDeserializer.cs`)
  parses the request JSON against the collection's metadata (unknown/`ReadOnly`/system fields are
  stripped, not silently trusted, so a `ReadOnly` field keeps its class initial value on create)
  and sanitizes non-translatable `RichText` values via
  `RichTextCleaner` (a wrapper around `IHtmlSanitizer`,
  `src/Struo.Application/Query/Write/RichTextCleaner.cs`) before required-field checks run;
  translatable `RichText` values go through the same `RichTextCleaner` separately, per locale, in
  `ItemWriteSideSync.SyncTranslationsAsync`
  (`src/Struo.Application/Query/Write/ItemWriteSideSync.cs`). `FieldValidatorRegistry`'s
  per-`FieldInterface` validators (`src/Struo.Application/Query/Write/Validators/`) enforce
  structural constraints for `MultiSelect`/`CheckboxGroup`/`Tags`/`KeyValue`/`Files`/`Repeater`
  fields, in that fixed phase order, then the `Email`/`Url`/`Select`/`Radio` format rules
  (`FieldFormatRules`, shared with translation values and `Repeater` sub-fields). `Required` is
  enforced for non-translatable fields at this layer: a null, blank or empty-`Guid` value is missing,
  and on a create a field of a non-nullable value type (`int`, `bool`, `DateTime`, ...) is also
  missing when the body did not send its key and the value is still the type's default after the
  write interceptors ran. A `ReadOnly` or system field is exempt from that check, so one at its default is
  stored as it is. An update keeps the stored value of an omitted key. A string that holds U+0000 is
  refused wherever a client string is bound for storage: 400 `BAD_USER_INPUT`, naming the field and never
  the value, on every backend. `NulCharacterBodyCheck` scans an item body for it (every string and property
  name below a field, a `Json` field's raw text excepted), and `NulCharacter.RequireNone` guards the other
  boundaries: a file upload's or replace's `fileName`, `brandName` of `PUT /api/settings/branding`, and
  `email` and `name` of `POST /api/users`. The read side refuses it the same way before any query runs, because
  PostgreSQL answers SQLSTATE 22021 for it: `QueryValidator.Validate` (through `NulCharacterQueryCheck`)
  covers every string of a list or query request (filter paths and values, `search`, sort, fields, facets,
  aggregate and the deep tree) on REST and GraphQL, `IdParsing.ParseTo` and the revert guard cover item
  ids, and the login-lock `email`/`emails` inputs are refused. A password login with U+0000 in the email
  never reaches the store and fails as an unknown email does (same 401, same lock counting); an external
  login whose email or name holds it is refused as `ExternalLoginFailure.NoEmail` before any lookup. A
  bearer token is hashed before it is looked up, and a password is only compared in memory.
- **Configuration**: bound with the `IOptions` pattern and validated with `ValidateOnStart` —
  `Database`, `Struo:Files`, `Oidc`, `Query` and the `RateLimiting:*` options all fail fast at
  startup (before the app accepts a single request) rather than surfacing as a confusing
  first-request failure
  (`tests/Struo.Tests/DependencyInjection/OptionsValidationTests.cs` exercises this against a real
  generic host). An enabled OIDC provider's `Authority` must be an absolute `https` URL; `http` is
  accepted only in the Development environment for a loopback host (`LocalHost.IsLocal`), and then
  only that provider's handler drops `RequireHttpsMetadata` (`OidcAuthorityTransport`). `FileStorageOptionsValidator`
  (`src/Struo.Infrastructure/DependencyInjection/FileStorageServiceCollectionExtensions.cs`) is an
  example of wrapping a plain `Validate()` method into that pipeline.
- **RBAC**: enforced inside `ItemService` (`src/Struo.Application/Query/ItemService.cs`), which calls
  `CanRead`/`CanWrite`/`CanDelete` on the injected `IPermissionService` (`RbacPermissionService`, which
  reads `ICurrentPermissions.Current`), throwing `PermissionDeniedException` on denial — not by a
  per-controller-action attribute for generic collection CRUD. `[CmsCollection(AdminOnly =
  true)]` collections additionally require a super-admin for any write, checked the same way. A caller
  who is not a super-admin grants a role only flags it holds itself (`GrantCeiling`) and assigns a user only roles whose
  grants it holds (`RoleAssignmentCeiling`). Reads
  that traverse into a related collection are checked there too, not only on the root: besides
  `QueryValidator.DenyUnreadableHops` above, `DeepExpansionCoordinator.PruneUnreadable`
  (`src/Struo.Application/Query/Read/DeepExpansionCoordinator.cs`) silently omits an unreadable `deep=`
  relation instead of failing the read, and `TranslationOverlay`
  (`src/Struo.Application/Query/Read/TranslationOverlay.cs`) gates translatable Image/File resolution
  on `CanRead` for the file collection. An anonymous-read deployment needs a
  `Rbac:PublicReadCollections` entry for every collection a public filter or `deep=` traverses, not
  just the root — that key is read only by the `SeedCoreData` migration
  (`src/Struo.Infrastructure/Migrations/Core/202610080001_SeedCoreData.cs`; `CoreSeedData` is the
  config record it reads). It applies when that migration first runs, via `migrate` or
  `MigrateOnStartup`; later edits to the key grant nothing — use the admin UI or a fork migration. See
  the manual's chapter "Roles and Permissions", section "Public read".

## Configuration over hardcoding

Every deployment-tunable value is bound through the `IOptions<T>` pattern from `appsettings.json` /
environment-variable overrides (`Section__Key`), never hardcoded in source — `DatabaseOptions`,
`FileStorageOptions`, `OidcOptions`, `StruoQueryOptions`, `RateLimiting:Login`, `Serilog:*`, and so on
(the options classes, such as those in `src/Struo.Application/Configuration/`, define each key and its
validation, and `src/Struo.Api/appsettings.json` ships the defaults with a `// Key` comment beside each
section). A relative filesystem path in
configuration must be resolved against the correct root explicitly —
`Struo:Files:ImageTransform:CachePath` is resolved against `IHostEnvironment.ContentRootPath`
(`FileStorageServiceCollectionExtensions.cs`), which is the pattern to copy. New tunables that name a
path follow that pattern (explicit content-root resolution) rather than handing the raw string to the
filesystem.

## Immutability

Domain and query model types are C# `record`s with `init`-only properties
(`src/Struo.Domain/Metadata/Models/CollectionMetadata.cs` and siblings; `QueryModel`,
`src/Struo.Domain/Query/`). Updating a value produces a new instance via `with` rather than mutating in
place — for example `QueryValidator.cs`'s `return q with { Limit = limit, Offset = offset, Facets =
facets, SearchCandidates = null };`. New code in `Struo.Domain`/`Struo.Application` should follow the
same pattern: prefer `record`/`sealed record` with `init` properties and non-destructive `with` updates
over mutable classes with setters, especially for anything that flows through the metadata cache or the
query pipeline (both are shared, longer-lived state where an accidental in-place mutation would be
visible to every subsequent caller).

## Overlay stacking (frontend)

Every component under `frontend/src/components/ui/` shares one `z-50` for its floating layer (Popover,
Select, Dialog, Sheet, dropdown, tooltip, combobox, alert-dialog, ...), and nothing in `ui/` goes higher.
`ConfirmHost` (`frontend/src/components/shell/ConfirmHost.vue`) is the one exception: it is a
Pinia-backed singleton that can open while another vendored overlay is already on screen, and at equal
`z-50` a fixed-position element's stacking falls to DOM order rather than intent, so its
`AlertDialogContent` is raised to `z-[60]`. A new floating layer must stay under that ceiling: anything
at `z-[60]` or above can cover the confirm dialog, and since `ConfirmHost` is the singleton that gates
destructive actions, the user is left with a blocked action and no working way to confirm or cancel it.
`z-[60]` is reserved for this one singleton, not a scale to build on.

## Disabled controls (frontend)

A disabled control is greyed out, cannot be interacted with, and shows the default cursor. This
applies to every control: buttons, inputs, selects, checkboxes, switches, number fields and the
boxes that stand in for them. The admin has no `not-allowed` cursor, and first-party code does not
use the `cursor-not-allowed` class. A disabled element that is not a native control, such as a box
built from a `div`, takes `cursor-default` explicitly.

The files under `frontend/src/components/ui/` are read-only and use `disabled:cursor-not-allowed`
(the label uses `peer-disabled:cursor-not-allowed`). `frontend/src/assets/tokens.css` tells Tailwind
not to generate those classes with `@source not inline(...)` and gives every `:disabled`,
`aria-disabled="true"` and `data-disabled` element `cursor: default` in the base layer. A vendored
component that adds another variant of the class needs that variant in the `@source not inline(...)`
list. `frontend/tests/disabledCursor.test.ts` checks the source and `tokens.css`, and
`frontend/scripts/checkBuiltCss.ts`, the last step of the `build` script, fails when a built
stylesheet sets the cursor. The one exception is the rule in the stylesheet of the toast library:
`tokens.css` overrides it with a more specific selector, and the script lists that selector.

The base-layer rule loses to any cursor utility and to scoped component CSS. A first-party element
that carries `cursor-pointer` and can be disabled supplies its own disabled cursor: the vendored
`Button` does it with `disabled:pointer-events-none`, and a plain element takes
`disabled:cursor-default`.

## Layout on every screen (frontend)

The admin works from 320px wide, by touch, mouse and keyboard.

- Wide content scrolls in its own box; the page never scrolls sideways. A grid that can hold long
  content has a `minmax(0, 1fr)` track, and a flex child that may shrink has `min-w-0`.
- No action depends only on hover, a right click or a modifier key. Give it a visible control as well.
- A dialog that can be taller than the window uses `DialogScrollContent`. A popover takes
  `max-h-(--reka-popover-content-available-height)` and `overflow-y-auto`.
- A page or dialog you add to the template gets a scenario in `frontend/e2e/layout/scenarios.ts`. In a fork
  that has its own pages, put them in a spec file of their own beside the core ones and leave `scenarios.ts`
  alone. `frontend/e2e/README.md` says how to run the suite, what to adapt in a fork and how to remove it.

## Touch targets (frontend)

A control a finger taps must answer to an area of at least 24 by 24 px on a touch screen, and a
dialog's close button to 40 by 40. `frontend/src/assets/tokens.css` ("Touch screens") gives that area
to checkboxes, radios, switches and the close buttons of dialogs and sheets on any screen that has a
coarse pointer (`any-pointer: coarse`), and to the image resize handles when the primary pointer is
coarse. A control you add that is smaller than 24 px, a first-party icon button for example, gets the
attribute `data-touch-target` on the element. Its box must not clip overflow, and it needs a few
pixels to its neighbours.

The area comes from `--touch-target`. `frontend/scripts/checkBuiltCss.ts` fails the build when a rule
that uses that property sits outside a coarse-pointer media query, or when the `::after` rules that
size the area lose one of the controls above. The layout suite (`e2e/layout/touch.spec.ts`) lists the
controls below the limit in the pages and dialogs its scenarios open; a control in a menu or dialog
that no scenario opens needs a scenario.

## Tests per layer

- **Backend** (`tests/Struo.Tests`, xUnit, run with `dotnet test`): most tests take a fresh database
  per test from `TestBackend.CreateUnitDatabase()` (`tests/Struo.Tests.Support/TestBackend.cs`): a
  SQLite temp file deleted on dispose by default, or a pooled empty database on the backend
  `STRUO_TEST_BACKEND` selects. An opt-in
  live repository suite (`LiveRepositoryTests`) exists specifically to catch "SQLite-green ≠
  backend-correct" bugs; it runs on each backend whose test connection is configured; an
  unconfigured backend's rows are reported as skipped, naming the missing variable. It refuses to run
  against any database whose name doesn't contain `test` — see `AGENTS.md`, "Verification", for the
  connection-resolution order and the `STRUO_TEST_BACKEND` switch that moves the API test hosts and
  the unit harnesses to a live backend. Integration-style tests for the HTTP surface live under `tests/Struo.Tests/Api/`
  using a `WebApplicationFactory`-based fixture (`Support/ApiFactory.cs`, a `StruoApiFactory`).
  The shared helpers (`StruoApiFactory`, `TestBackend`, `TestHostEnvironment`, `StruoTestFramework`)
  live in `tests/Struo.Tests.Support`, a class library that is not a test project; each test project
  that hosts the API pins its own content assemblies from a `[ModuleInitializer]` that calls
  `TestHostEnvironment.Pin` (`tests/Struo.Tests/Support/ContentAssemblyEnvBootstrap.cs`).
  `TestHostEnvironment.Pin` points `APPDATA` at a directory that does not exist, so the framework's
  user-secrets path holds no file; a test host that derives `WebApplicationFactory<Program>` also
  removes the source with `HostIsolation.RemoveUserSecrets` (`StruoApiFactory` does it), and
  `TestHostUserSecretsTests` fails for a test file that derives or creates the factory without a
  call.
  `tests/Struo.Tests.Template` holds the template's own repository guards (`Documentation/`,
  `TemplateInvariantsTests`, `CiWorkflowConventionTests`, `DockerIgnoreConventionTests`,
  `HealthcheckConventionTests`); `tests/Struo.Tests.Template/TemplateInvariantsTests.cs` guards
  template-shape invariants (no `templates/*` reference from `Struo.Api`, empty shipped
  `ContentAssemblies`, nothing tracked in the host's `Content/` and `Migrations/`) rather than exercising
  `AddStruoMetadata` at runtime. A fork may delete that project.
  `tests/Struo.Tests.SampleTemplate` compiles generated copies of the blog sample's templates and runs the
  sample's migration and schema check on the selected backend; a fork may delete it too.
- **Frontend unit** (`pnpm test`, Vitest, `jsdom` environment): `*.test.ts` files sit next to the
  source file they cover (e.g. `frontend/src/lib/buildItemPayload.ts` /
  `frontend/src/lib/buildItemPayload.test.ts`).
- **Contract** (`schema/core-collections.json` and `schema/interfaces.json` plus
  `tests/Struo.Tests/Api/CoreSchemaSnapshotTests.cs` and `frontend/tests/schemaContract.test.ts`):
  committed snapshots of the core collections' `GET /api/schema` wire shape and of every declared
  `FieldInterface`/`RelationInterface` member, checked from both ends. A third snapshot,
  `schema/core-graphql.graphql`, pins the SDL of the core-only GraphQL schema, built through the host's
  own `AddStruoSchemaTypes` registration; only the backend test reads it. It exists because the admin SPA
  mirrors the backend DTOs and enums by hand, and drift between them is silent to every other gate — an
  unknown `FieldInterface` falls back to a read-only renderer instead of erroring, a field whose
  interface has no list-column formatter just disappears from the list view, and an unmapped
  `RelationInterface` falls back to `'readonly'`. See `AGENTS.md`, "Verification", for why the enum half
  is checked unconditionally and for the regeneration command. This layer **is** run by CI:
  nothing about it is live or external — the backend half exercises `GET /api/schema` through the same
  in-process `WebApplicationFactory`/SQLite fixture other API tests use, not a running server or a real
  database — so both halves ride inside the existing `dotnet test`/`pnpm test` commands.
  `schemaContract.test.ts` deliberately departs from the co-location convention the Frontend unit bullet
  above states: it lives in `frontend/tests/`, not next to a source file, and runs under Vitest's
  `node` environment rather than `jsdom` (a `// @vitest-environment node` pragma, needed to read the
  snapshot file from disk without Vite's dev-server URL rewriting getting in the way).
- **E2E** (Playwright, `frontend/playwright.config.ts`): `core` (`pnpm e2e`) runs
  framework-only specs under `frontend/e2e/` (excluding `e2e/sample/**` and `e2e/layout/**`) against the shipped
  template with zero content collections; `sample` (`pnpm e2e:sample`) runs `e2e/sample/**` and
  needs the Blog sample installed (`./struo sample:install`) and migrated first and is added to the config only while `e2e/sample/` exists.
  Both need a live API and database, not just a build. The `layout-chromium`, `layout-firefox` and `layout-webkit`
  projects (`pnpm e2e:layout`; the last two only with `E2E_ALL_BROWSERS=1`) run `e2e/layout/**` with every `/api`
  request answered by a mock, so they need only a served build; they exist while `e2e/layout/` does.
  `pnpm e2e:typecheck` type-checks the `core` and `layout` specs; `e2e/sample` is not included. CI's `e2e` job runs `core` in Chromium against the
  Compose stack (`E2E_BASE_URL` and `E2E_API` both `http://localhost:8080`); its `layout` job runs the layout
  suite, one job per engine, against the admin image alone; `sample` is not run by CI. See `AGENTS.md`, "Verification", for the four standing gates CI also runs. `ci.yml` also runs
  a `docker` job (builds and smoke-tests the two container images and the Compose stack —
  the manual's chapter "Deployment", sections "The two container images" and "The local Compose
  stack") and two `sonar-*` jobs; none of these is a standing gate. The root `Dockerfile`'s floating
  base tags, its curl install and its `VOLUME` are explained in
  `docs/ai/decisions/dockerfile-base-image-choices.md`.

See the manual's chapter "Testing and CI" for all four layers in more depth — it covers the Contract
layer both in its own "The schema contract" section and in its "What CI deliberately does not run"
section. `schema/README.md` remains the authoritative reference for the contract itself and its
regeneration command.

## Commit message format

Conventional commits, observed consistently in this repository's own history: `<type>(<scope>):
<description>`, scope optional. Types actually used: `feat`, `fix`, `docs`, `chore`, `test`, `refactor`,
`ci`, `style`, `perf`, `build`, `revert`. No commit message or pull-request body carries an attribution
trailer or a session link: the maintainer has asked for both without one, and a commit or PR that
carries one is sent back for amendment.

## Next steps

- `docs/ai/architecture.md` for the layer map and extension points these conventions apply to.
- `docs/ai/task-playbooks.md` for these conventions applied end-to-end in five concrete recipes.
