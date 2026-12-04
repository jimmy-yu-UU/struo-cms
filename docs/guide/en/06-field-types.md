# 6. Field Types and Editors

When adding a field to a collection, the `Interface` value on `[CmsField]` controls three things at once: the database column type, the metadata exposed over REST and GraphQL, and which editor component renders in the admin SPA. This chapter documents every built-in interface, column mapping rule, validation behavior, and how to customize field editors.

## Interface overview

Built-in interfaces fall into seven functional groups. Relations are not field interfaces — they are declared with `[CmsRelation]` (see [Chapter 8: Relations](08-relations.md)). Always specify `Interface` explicitly; omitting it defaults to `Text` (see [Chapter 5: Defining Collections](05-collections.md)). For interfaces that cannot be translatable, see [Chapter 7: Multilingual Content](07-i18n.md).

::: info Info: Column shorthand in tables
The tables in this chapter use the following column shorthands:

- **`varchar(255)`**: A `string` without an explicit length, emitted by `make:migration` as `AsString(255)` (`nvarchar(255)` on SQL Server).
- **Long text**: The column produced by `ColumnShape.LongText`, mapped to each backend's native long-text type.
- **JSON**: A long-text column holding JSON, where SqlSugar serializes and deserializes the entire CLR value directly.
- **CLR default**: Numeric types, `bool`, and `Guid` use the standard FluentMigrator and SqlSugar mappings without width adjustments. For `DateTime` per backend, see "Date and time".
:::

A property's CLR type must match its interface **exactly** — for example, `MultiSelect` requires `List<string>`, not `string[]` or `IList<string>`. Mismatched declarations stop startup with a `MetadataException` (see [Declarations rejected at startup](#declarations-rejected-at-startup)).

::: tip Tip
On MySQL/MariaDB, text columns inherit the database's default character set. Always create your database with `utf8mb4` (see [Chapter 21, "Backend differences"](21-schema-and-upgrades.md#backend-differences)).
:::

### Text

| Interface | CLR type | Database column | Admin editor |
|---|---|---|---|
| `Text` | `string`/`Guid`/`Guid?` | `varchar(255)`; `Guid`: CLR default | `TextField` |
| `Textarea` | `string` | Long text | `TextareaField` |
| `RichText` | `string` | Long text | `RichTextField` |
| `Markdown` | `string` | Long text | `TextareaField` |
| `Code` | `string` | Long text | `TextareaField` |
| `Slug` | `string` | `varchar(255)` | `TextField` |
| `Email` | `string` | `varchar(255)` | `TextField` |
| `Url` | `string` | `varchar(255)` | `TextField` |
| `Password` | `string` | `varchar(255)` | `PasswordField` |
| `Color` | `string` | `varchar(255)` | `TextField` |
| `Phone` | `string` | `varchar(255)` | `TextField` |

- **Column widths**: The long-text interfaces are `Textarea`, `RichText`, `Markdown`, `Code`, and `Json`; every other `string` interface defaults to `varchar(255)` (see "How a property decides its column").
- **Admin editor notes**: `Markdown` and `Code` render as plain textareas (no preview or syntax highlighting); `Color` renders as a plain text input (no swatch picker); `Password` renders as a masked input with a show/hide toggle and `autocomplete="new-password"` (and is excluded entirely from the GraphQL schema).

::: warning Caution: `Password` only changes the admin input box
The server neither hashes nor hides `Password` fields. Without `Hidden = true`, REST read endpoints return the stored value in plaintext to everyone with read permission on that collection (GraphQL never exposes `Password` fields). At startup, the host logs a warning for every `Password` field that does not set `Hidden = true`. Keep real credentials on dedicated write endpoints rather than ordinary content fields.
:::

Beyond `Required` and `MaxLength`, only `Email` and `Url` perform format validation; all other `string` interfaces (including `Phone`) accept any text:

- **`Email`**: Must contain exactly one `@`, text before `@`, a `.` in the domain that is neither first nor last, and no whitespace anywhere. Failure returns `400 BAD_USER_INPUT`: `Field '{name}' must be a valid email address.`
- **`Url`**: Must be an absolute `http` or `https` URL with a host and no whitespace. Failure returns `400 BAD_USER_INPUT`: `Field '{name}' must be a valid http or https URL.` Use `Text` instead if a field must accept relative paths.
- **Blank handling and scope**:
  - **Null and whitespace**: `null` and `""` skip format checks. Whitespace-only text on a `Required` field also skips format validation so `Required` reports it as missing; on non-required fields, whitespace-only text fails format validation.
  - **When and where it runs**: Stored values are never re-validated on read—only when sent on write. The same rules apply to translation values and `Repeater` sub-fields.
  - **Junction payload exception**: Junction payload rows do not run `Required` checks, so empty or whitespace-only strings on a `Required` junction field are not rejected there, whereas sending `null` to a `NOT NULL` column is rejected (see [Chapter 8](08-relations.md)).

::: details Advanced details: Validation error precedence
When a single value violates multiple rules, which error surfaces first depends on the write path:

- **Root fields**: `MaxLength` -> format -> `Required`.
- **Translation values**: `Required` across all locales -> format -> `MaxLength`.
- **`Repeater` sub-fields**: `Required` -> `MaxLength` -> format.
:::

### Numbers and booleans

| Interface | CLR type | Database column | Admin editor |
|---|---|---|---|
| `Number` | `int`/`long`/`decimal`/`double`/`float` | CLR default | `NumberField` |
| `Slider` | Same as `Number` | CLR default | `NumberField` |
| `Rating` | Same as `Number` | CLR default | `NumberField` |
| `Boolean` | `bool`/`bool?` | CLR default | `BooleanField` |
| `Checkbox` | `bool`/`bool?` | CLR default | `BooleanField` |

Nullable numeric types (`int?`, `decimal?`, etc.) are supported. `short`, `byte`, and unsigned integers are not accepted — use `int` or `long`. In the admin SPA, `Slider` and `Rating` reuse `NumberField` (there is no slider or star-rating widget), and `Checkbox` reuses `BooleanField`.

### Date and time

| Interface | CLR type | Database column | Admin editor |
|---|---|---|---|
| `Date` | `DateTime`/`DateTime?` | CLR default | `DateField` |
| `Time` | `DateTime`/`DateTime?` | CLR default | `DateField` |
| `DateTime` | `DateTime`/`DateTime?` | CLR default | `DateField` |

All three share `DateField`, with different storage and timezone handling:

- **`Date`**: The admin SPA saves the chosen calendar day as UTC midnight (for example, `2026-05-10T00:00:00Z`) and reads the UTC year, month, and day when displaying it, so editors in every time zone see the same date.
- **`Time`**: Saved as `1970-01-01THH:mm:00Z` and displayed using the UTC hour and minute.
- **`DateTime`**: Represents an exact instant and displays in the editor's local time zone.

Stored values are never rewritten. Any `Date` value stored at a timestamp other than UTC midnight (for example, May 10 stored at local midnight in UTC+8) displays according to its UTC calendar date (May 9); values at UTC midnight display the same calendar date in every time zone. For timezone-aware timestamps, also decorate the property with `[ColumnShape(ColumnShape.TimestampWithTimeZone)]`.

Column types generated for `DateTime` across backends:

| Backend | Plain `DateTime` | With `TimestampWithTimeZone` |
|---|---|---|
| PostgreSQL | `timestamp` | `timestamptz` |
| SQL Server | `datetime` | `datetimeoffset` |
| MySQL/MariaDB | `datetime(6)` | `datetime(6)` |
| SQLite | `datetime` | `timestamptz` |
| Oracle | FluentMigrator default (unverified) | `timestamp with time zone` |

- **Microsecond precision**: On MySQL/MariaDB, a `DateTime` without a shape uses `ColumnShape.Timestamp` (`datetime(6)`) to preserve microseconds so writes within the same second remain ordered (plain `datetime` keeps whole seconds only). On other backends, explicitly setting `Timestamp` does not change the type. SQLite ignores type enforcement and accepts `timestamptz` literally.
- **UTC instant semantics**: A `TimestampWithTimeZone` column stores UTC instants regardless of the PostgreSQL server's `TimeZone` or the API host's time zone. On PostgreSQL and SQL Server, values read back as `DateTimeKind.Utc`; on write, `Local` converts to UTC and `Unspecified` is treated as UTC. MySQL, MariaDB, and SQLite store clock digits verbatim, so convert values to UTC before writing.
- **Filtering**: Comparison operators and `_in`/`_nin` compare instants on these columns (`Z` and explicit offsets match their exact instant; zone-less values are treated as UTC). `_contains`, `_starts_with`, and `_ends_with` return `400` — use a `_gte` + `_lt` range to match a calendar date. Oracle lacks this handling and is unverified.

### Choice

| Interface | CLR type | Database column | Admin editor |
|---|---|---|---|
| `Select` | `string` | `varchar(255)` | `SelectField` |
| `MultiSelect` | `List<string>` | JSON | `MultiSelectField` |
| `Radio` | `string` | `varchar(255)` | `RadioField` |
| `CheckboxGroup` | `List<string>` | JSON | `CheckboxGroupField` |
| `Tags` | `List<TagItem>` | JSON | `TagsField` |

- **`[CmsOptions]` requirements**: `MultiSelect` and `CheckboxGroup` must carry a non-empty `[CmsOptions]` attribute or startup fails (an empty option list would reject every write). `Select` and `Radio` need `[CmsOptions]` to offer choices; `Tags` supports optional `[CmsOptions]` but is usually free-form. See [Chapter 5: Defining Collections](05-collections.md) for attribute syntax.
- **Write validation**: `MultiSelect`, `CheckboxGroup`, `Select`, and `Radio` validate every submitted value against the option list. `Select` and `Radio` require an exact case-sensitive match (failing with `400`: `Field '{name}' value '{value}' is not in its options.`) across top-level fields, translations, and `Repeater` sub-fields. A `Select` or `Radio` without `[CmsOptions]` accepts any string; `null` and `""` skip validation.
- **Fixed value sets**: Declare a `string` with `[CmsOptions]` rather than a CLR `enum` (enum properties are rejected at startup).

### `Json`, `KeyValue`, and `Repeater`

| Interface | CLR type | Database column | Admin editor |
|---|---|---|---|
| `Json` | `string` (raw JSON text) | Long text | `JsonField` |
| `KeyValue` | `Dictionary<string,string>` | JSON | `KeyValueField` |
| `Repeater` | `List<TChild>` | JSON | `RepeaterField` |

- **`Json` vs. native JSON columns**: `Json` stores raw JSON text in a `string` property that the API re-parses on read and re-serializes on write. True JSON columns — where SqlSugar serializes and deserializes the CLR object directly — come from the multi-value interfaces and structured-type properties on `Hidden` (no `[SugarColumn(IsJson = true)]` needed).
- **`KeyValue` keys**: Blank keys are rejected.
- **Type boundaries**: Structured-type properties are allowed only on multi-value interfaces or `Hidden`; `Json` properties must be `string`; no interface accepts `object` or untyped collections (see [Declarations rejected at startup](#declarations-rejected-at-startup)).

#### `Repeater` child type rules

The element type `TChild` of a `Repeater` must satisfy all of the following rules, or startup fails with a `MetadataException` naming the field:

- `TChild` must be a class (not `string`) and declare at least one `[CmsField]`.
- **Writable sub-fields**: Must have a `public` setter (`set` or `init`), or match a parameter (same name and type) on `TChild`'s single public constructor.
- **Read-only sub-fields**: A sub-field marked `ReadOnly = true` must not be writable from a request body — no public setter, no matching constructor parameter, and no `[JsonInclude]`. Any read-only sub-field that a body could still populate is rejected at startup.
- **Value-type sub-fields must be nullable**: Any value-type sub-field that a request can set (`int`, `long`, `decimal`, `double`, `float`, `bool`, `DateTime`, `Guid`) must be declared nullable (`int?`, `Guid?`, etc.), or startup fails with a `MetadataException` naming the repeater, sub-field, and type; `string` and getter-only computed properties are exempt. Otherwise, omitted values would deserialize to their type default, making `Required` impossible to trigger and preventing blank rows from being dropped.
- **`Guid.Empty` on `Guid?` sub-fields**: A required `Guid?` sub-field holding `Guid.Empty` counts as missing and fails with `Repeater field '{field}' row {N}: '{sub}' is required.` A row whose only non-null value is `Guid.Empty` is dropped as blank.
- **Non-translatable**: Sub-fields cannot be translatable, and their property types are validated against the interface tables.
- **Allowed sub-field interfaces** (narrower than single-value interfaces): `Text`, `Textarea`, `Markdown`, `Code`, `Slug`, `Email`, `Url`, `Color`, `Phone`, `Number`, `Slider`, `Rating`, `Boolean`, `Checkbox`, `Date`, `Time`, `DateTime`, `Select`, `Radio`.
- **Disallowed sub-field interfaces**: Nested `Repeater`, `RichText`, `Json`, `KeyValue`, `File`, `Image`, `Files`, `Password`, `Hidden`, `Uuid`, `Divider`.

### Media and files

| Interface | CLR type | Database column | Admin editor |
|---|---|---|---|
| `File` | `Guid`/`Guid?` | CLR default | `FileField` |
| `Image` | `Guid`/`Guid?` | CLR default | `FileField` |
| `Files` | `List<Guid>` | JSON | `FilesField` |

`File` and `Image` share `FileField`, with `Image` adding an image preview. File IDs are checked on write: the caller needs a read grant on `file`, and the file must exist (see [Chapter 8, "What a link write requires"](08-relations.md#what-a-link-write-requires)). If a referenced file is later purged, the admin picker falls back to displaying the raw ID.

### Display-only and identifiers

| Interface | CLR type | Database column | Admin editor |
|---|---|---|---|
| `Hidden` | Single-value or structured (no `object`) | Follows type; structured -> JSON | `ReadonlyField` |
| `Divider` | Single-value, or any type with `IsIgnore` | Follows type; none if `IsIgnore` | `DividerField` |
| `Uuid` | `Guid`/`Guid?` | CLR default | `ReadonlyField` |

- `Hidden` accepts the single-value types `string`, numeric types, `bool`, `DateTime`, `Guid`, their nullable forms, and `byte[]`. `Divider` accepts the same set excluding `byte[]`.
- Do not confuse `FieldInterface.Hidden` (a display interface rendering `ReadonlyField`) with `[CmsField(Hidden = true)]` (a flag applicable to any interface; see "Required, read-only, hidden, and system fields").
- `Divider` ignores its property value and is typically paired with `[SugarColumn(IsIgnore = true)]` so no database column is created. `Uuid` displays a GUID read-only.

### List columns and GraphQL exclusions

A collection's admin list view displays at most six columns, selected from non-system, non-hidden fields whose interface has a list-column formatter. If `DefaultDisplayField` qualifies, it appears first; the remaining columns follow API field order.

- **Interfaces never shown in list columns** (no formatter): `Password`, `Markdown`, `Code`, `RichText`, `Divider`, `File`, `Image`, `Files`, `Hidden`, `Uuid`. A collection using only these interfaces renders an empty list view.
- **Interfaces excluded entirely from the GraphQL schema**: `Hidden`, `Divider`, `Password`.

## How a property decides its column

The column and validation rules below use five classification terms:

- **`ColumnShape`**: Has exactly three members—`LongText`, `TimestampWithTimeZone`, and `Timestamp` (there is no numeric shape).
- **Multi-value interfaces**: The six interfaces `MultiSelect`, `CheckboxGroup`, `Tags`, `KeyValue`, `Files`, and `Repeater`, each stored as a single JSON column.
- **Single-value interfaces**: Every interface except the multi-value interfaces, `Hidden`, and `Json`.
- **Single-value types**: `string`, `bool`, `int`, `long`, `decimal`, `double`, `float`, `Guid`, `DateTime`, `byte[]`, and `Nullable<T>` of the value types among them.
- **Structured types**: Any type other than primitives, enums, `string`, `decimal`, `Guid`, date/time types, or `byte[]`—such as `List<>`, `HashSet<>`, `Dictionary<,>`, arrays, custom classes, and structs.

The attributes on a property determine both its database column and its default `MaxLength` when unset:

| Declaration | Column built | Default `MaxLength` |
|---|---|---|
| Plain `string` | `varchar(255)` | 255 |
| `string` on a long-text interface | Long text | None |
| Multi-value interface | Long text holding JSON | Not applicable |
| Structured-type property on `Hidden` | Long text holding JSON | Not applicable |
| `[ColumnShape(ColumnShape.LongText)]` | Long text | None |
| `[SugarColumn(Length = n)]` | `varchar(n)` | `n` |
| `[SugarColumn(ColumnDataType = "t", Length = n)]` | Type `t`, length `n` | `n` |
| `[SugarColumn(ColumnDataType = "t")]` | Type `t`, verbatim | None |
| Structured type with `[SugarColumn(IsJson = true)]` | Long text holding JSON | Not applicable |

Notes on the table:

- **Long-text interfaces**: `Textarea`, `RichText`, `Markdown`, `Code`, `Json`.
- **`varchar` on SQL Server**: Both `varchar(255)` and `varchar(n)` map to `nvarchar` on SQL Server.
- **None vs. Not applicable**: "None" means no default cap; "Not applicable" means the property is not a `string` and cannot take `MaxLength` (the same declaration on a `string` means "None").
- **`Length` on long-text interfaces**: Setting `Length` alone on a long-text interface has no effect; pair it with `ColumnDataType` (the `[SugarColumn(ColumnDataType = "t", Length = n)]` row).
- **Explicit `ColumnDataType`**: You own the entire column definition. A length embedded inside the type string (such as `varchar(500)`) is not parsed as column width — set `Length` explicitly when you need width tracking.

### Declarations rejected at startup

When property declarations conflict or mismatch their interface or column shape, the host fails at startup in every environment with a `MetadataException` naming the class, property, and offending declaration:

| Conflicting declaration | How to fix |
|---|---|
| Multi-value, `IsJson = true`, or structured with shape/type | Remove `[ColumnShape]` or `ColumnDataType` |
| Structured type on a single-value interface | Use a multi-value interface or `Hidden` |
| Non-`string` property on `Json` interface | Declare the property as `string` |
| `object`, or types containing `object` or untyped collections | Declare a concrete type |
| `[ColumnShape]` combined with `ColumnDataType` | Keep only one |
| `Nullable<T>` or `string?` with `IsNullable = false` | Make non-nullable, or remove `IsNullable = false` |
| Property type not accepted by its interface | Declare an accepted type or change interface |
| Property type no interface accepts | See "Unsupported property types" |
| `ColumnDataType` contradicting the property type | See "Column types that contradict the property" |
| `IsJson = true` on a single-value property | Remove `IsJson` |
| `[ColumnShape(LongText)]` on a non-`string` property | Remove it, or declare `string` |
| `Timestamp` / `TimestampWithTimeZone` on non-`DateTime` | Remove it, or declare `DateTime` |
| `MultiSelect` / `CheckboxGroup` without `[CmsOptions]` | Add `[CmsOptions]` with allowed values |

Additional notes:

- **Exact CLR type match**: `Tags` requires `List<TagItem>` (not `List<string>`), and `string[]` or `IList<string>` cannot replace `List<string>`. Error messages report the property type, what the interface accepts, and which interfaces accept that type.
- **`IsJson` and structured types**: Structured-type properties on single-value interfaces are rejected whether or not `IsJson` is set; structured types on multi-value interfaces or `Hidden` are stored as JSON automatically with no `IsJson` needed.

::: info Info: Scope of startup declaration checks
- These checks (including the two sections below) run on `[CmsField]` properties across collections, translation entities, and junction payloads. `[ColumnShape]` on a long-text interface works as normal.
- Nullability inference for `Nullable<T>` and `string?` is covered in [Chapter 5](05-collections.md); other nullable reference types such as `List<string>?` and `byte[]?` are outside this check.
- `Repeater` sub-fields live inside the parent's JSON column and have no column of their own, so column-level checks (`[ColumnShape]`, `ColumnDataType`) skip them, while interface-type and `object`/untyped-collection checks still run.
- Properties marked `[SugarColumn(IsIgnore = true)]` are exempt from these declaration checks (including sub-field types of an ignored `Repeater`), though GraphQL's rule requiring a writable sub-field on a `Repeater` still applies (see [Chapter 5](05-collections.md)).
:::

### Column types that contradict the property

The `ColumnDataType` combinations below also abort startup (`Nullable<T>` counts as `T`). Custom type names outside this table — including `timestamp with local time zone` — pass through unchanged:

| Property type | Rejected `ColumnDataType` | Declare instead |
|---|---|---|
| `DateTime` | `timestamptz`, `timestamp with time zone`, `datetimeoffset` | Use `ColumnShape`; remove `ColumnDataType` |
| `int` | `bigint` | `long`, or remove `ColumnDataType` |
| `int` | `smallint` | Remove `ColumnDataType`, or use `int` |
| `long` | `int`, `integer` | `int`, or remove `ColumnDataType` |
| `long` | `smallint` | Remove `ColumnDataType`, or use `bigint` |
| `int`, `long` | `tinyint(1)` | `tinyint` without length, or remove |
| `decimal` | `real`, `float`, `float4`, `float8` | `decimal(18,4)`, or remove |
| `decimal` | `double`, `double precision` | `decimal(18,4)`, or remove |
| `decimal` | `decimal`, `numeric`, `dec`, `fixed` (no parens) | Specify precision/scale, or remove |
| `bool` | `varchar`, `nvarchar`, `char`, `nchar` | Remove, or use `boolean` / `bit` |
| `bool` | `character`, `character varying`, `bpchar` | Remove, or use `boolean` / `bit` |
| `bool` | `text`, `ntext`, `tinytext`, `mediumtext`, `longtext` | Remove, or use `boolean` / `bit` |

::: details Advanced details: Type-name matching rules and per-backend rationale
#### Word-based type matching
`ColumnDataType` is tokenized by word, case-insensitively:

- Parenthesized lengths or precisions are ignored with two exceptions: `tinyint` matches only with `(1)`, and `decimal`/`numeric`/`dec`/`fixed` match only **without** parentheses.
- A token wrapped in brackets, double quotes, or backticks counts as a single word (`[bigint]` matches `bigint`; `"int custom"` does not match `int`).
- `double precision` normalizes to `double`; `character varying` normalizes to `character`.
- Trailing tokens are classified as follows:

| Trailing token | After which names | Classification |
|---|---|---|
| `unsigned`, `zerofill` | `real`, `float`, `double` | Column modifier (`float unsigned` -> `float`) |
| `unsigned`, `zerofill` | `decimal`, `numeric`, `dec`, `fixed` | Column modifier |
| `unsigned`, `zerofill` | Any other name | Distinct type (`int unsigned` != `int`) |
| `array`, or brackets (`int[]`) | Any name | Distinct type |
| Any other word (e.g. `not null`) | Any name | Column modifier (`bigint not null` -> `bigint`) |

#### Per-backend findings behind these rejections

1. **`DateTime` on timezone columns (measured on PostgreSQL 17 & SQL Server 2022, hosts at UTC+8 and UTC)**:
   Using `[ColumnShape(ColumnShape.TimestampWithTimeZone)]` (see [Date and time](#date-and-time)) configures UTC instant read/write handling on PostgreSQL and SQL Server. Without the shape, the database interprets raw clock digits (in the PostgreSQL server's `TimeZone`, or as UTC on SQL Server):
   - On PostgreSQL with a non-UTC server time zone (measured with `Asia/Taipei`), `Kind = Utc` values (including date-times parsed from API JSON bodies) and `Kind = Unspecified` values are stored at the wrong instant (05:06 UTC stored as 21:06 UTC the previous day). Both store correctly when PostgreSQL uses UTC or on SQL Server.
   - `Kind = Local` values written by server-side code (hooks, interceptors, seeds) are shifted by the host's UTC offset on SQL Server and on UTC-configured PostgreSQL (13:06 local / 05:06 UTC on a UTC+8 host is stored as 13:06 UTC).
   - PostgreSQL returns every read as `Kind = Local` instead of `Kind = Utc`, breaking comparisons with `DateTime.UtcNow`.
   - On SQL Server, running a facet on this column and a facet on a zone-less `DateTime` column in the same process causes bind errors in either order.
   (Only the second issue requires server-side code; the other three occur on standard API writes.)

2. **Integer width mismatches**:
   `bigint`, `int` (`integer`), and `smallint` share one entry in the ORM's reader cache on SQL Server. If an integer property uses a column of a different width among these three, running a facet on a matching-width column first in the same process causes the mismatched column's facet to fail on SQL Server (reads and filters still succeed). Although only SQL Server fails, the startup check applies uniformly across backends. `tinyint` maps to another type, and `mediumint`, `int2`, `int4`, `int8` do not exist on SQL Server, so they pass.

3. **MySQL/MariaDB `tinyint(1)`**:
   The MySQL driver reads `tinyint(1)` as a boolean on both MySQL and MariaDB: an `int` or `long` stored as `7` reads back as `1` in reads and facets (though filtering for `7` still matches). Declare `tinyint` without a length instead.

4. **`decimal` on binary floating-point columns**:
   Measured on PostgreSQL 17, SQL Server 2022, MySQL 8.4, and MariaDB 11.8: single-precision types (`real` on PostgreSQL/SQL Server, `float` on MySQL/MariaDB) round `12345.6789` to `12345.68` or `12345.7`, and double-precision types round `12345678901234.5678` to `12345678901234.6`, corrupting filter counts, facet buckets, and sums. Without `ColumnDataType`, `decimal` maps to `decimal(18,4)` on SQL Server, MySQL, and MariaDB, and unconstrained `numeric` on PostgreSQL. Note that on SQLite, any `decimal` column (including the default and `decimal(18,4)`) rounds values with more than 15 significant digits to 15 (`12345678901234.5678` -> `12345678901234.6`), affecting filters and sums alike.

5. **`decimal`/`numeric`/`dec`/`fixed` without precision and scale**:
   On MySQL and MariaDB these create `decimal(10,0)`, and on SQL Server `numeric` and `dec` default to scale 0, dropping fractional digits (`12345.6789` -> `12346`). Although PostgreSQL and SQL Server `decimal` preserve fractions, the check is uniform across all backends. Specifying explicit parentheses (e.g. `decimal(18,4)`, optionally followed by `unsigned` or `zerofill`) passes and builds as written.

6. **`bool` on string columns**:
   Values store as `0`/`1` (`false`/`true` on PostgreSQL). Even where writes succeed, row reads and facets fail across SQLite, PostgreSQL, SQL Server, MySQL, and MariaDB, and filters also fail on PostgreSQL. Specify `boolean` (PostgreSQL/MySQL/MariaDB), `bit` (SQL Server), or omit `ColumnDataType` to let the framework choose.
:::

### Unsupported property types

No interface accepts the following CLR types (or their `Nullable<T>` counterparts); declaring a `[CmsField]` of any of these aborts startup:

| Unsupported type | Use instead |
|---|---|
| `DateOnly`, `DateTimeOffset` | `DateTime` with `Date`, `Time`, or `DateTime` |
| `TimeOnly`, `TimeSpan` | `DateTime` (`Time`), or `string` (`Text`) |
| `char` | `string` |
| Enum | `string` with `Select`/`Radio` and `[CmsOptions]` |
| `short`, `byte`, unsigned integers | `int` or `long` (`Number`) |

In addition, `object` and untyped collections are rejected on **every** interface (including multi-value interfaces and `Hidden`), because `object` deserializes back as a raw JSON node rather than the original value:

- Rejects `object` directly, inside generic type arguments (`Dictionary<string, object>`, `List<object>`), as array element types, or on any public property of custom classes/structs (with or without `[CmsField]`, including `Repeater` child types, at any nesting depth).
- Rejects non-generic collections (`ArrayList`, `Hashtable`, `IList`, and any type implementing `IEnumerable` without `IEnumerable<T>`); `string` and `byte[]` are exempt. The error identifies the exact location of the `object` or untyped collection.

### Storing long text and widening existing columns

- **Long text**: Always use a long-text interface or `[ColumnShape(ColumnShape.LongText)]`. Never write `[SugarColumn(ColumnDataType = "text")]`, as `ColumnShape` handles every backend portably.
- **Widening an existing column**: When a declaration widens a column that already exists with a narrower width, add an `Alter.Column` migration; `migrate:check` flags width mismatches as errors. Lowering `MaxLength`, or adding `[SugarColumn(Length = n)]` to a column that is already wide enough, requires no migration.

## `MaxLength` behavior

`MaxLength` counts UTF-16 code units. Both write validation (returning `400` when exceeded) and the admin SPA (binding the effective value to the native HTML `maxlength` attribute) enforce it.

When unset (or `0`), the default follows the table in "How a property decides its column" regardless of interface — for example, a `string` on `Hidden` defaults to 255 just like `Text`. For fields marked "None" that still need a cap, set `MaxLength` explicitly on `[CmsField]`.

Startup validation runs across collections, translation entities, and junction payloads:

- **Negative value or non-`string` property**: Throws `MetadataException`.
- **Exceeds column width**: Throws `MetadataException` naming the class, property, `MaxLength`, and column width. Values equal to or smaller than the column width are valid.
- **Skipped**: Properties with no column width ("None" and "Not applicable" rows), `Repeater` sub-fields, and properties with `[SugarColumn(IsIgnore = true)]`.

To store longer values than the default width, see "Storing long text and widening existing columns".

## Required, read-only, hidden, and system fields

### Required (`Required = true`)

- Always required on create (for non-nullable value-type fields, omitting the key on create also fails if the property still holds its type default after write interceptors run); on update, validated against the merged entity rather than the raw request body (see [Chapter 5: Defining Collections](05-collections.md)).
- `MultiSelect`, `CheckboxGroup`, `Tags`, `Files`, `KeyValue`, and `Repeater` fail `Required` on both frontend and backend when empty after cleanup; only `Json` accepts an empty `[]` or `{}`.
- `RichText` values that sanitize to visually blank HTML are coerced to `null` before `Required` runs, so seemingly non-empty markup can still fail; `<img>` and `<hr>` count as content.
- On create, `Required` is reported first; on update, length or structural violations in the request body are reported first.

### Read-only (`ReadOnly = true`) and system fields

- **`ReadOnly = true`** (readable, never client-writable):
  - **API and GraphQL**: Any key sent for a read-only field is ignored on create, update, and revert (including when it is a many-to-one foreign key), and GraphQL omits it from create/update inputs.
  - **Initial value on create**: Stores the property's initializer (e.g., `public string Source { get; set; } = "import";` stores `import`) or type default unless set by a write interceptor.
  - **Admin form behavior**: The input is disabled. Admin forms skip required and length checks (and omit the required asterisk) on non-editable fields (`ReadOnly = true`, `Hidden` interface, `Uuid` interface), so a `Required` + `ReadOnly` field saves normally once populated by an initializer or write interceptor.
- **Audit system fields**: The scanner registers the four audit properties automatically as read-only system fields (`DateTime` for timestamps, `Text` for users). The framework stamps all four on create and updates `UpdatedAt`/`UpdatedBy` on update, ignoring client-supplied values. System fields appear in read responses but are omitted from admin forms and list columns.

### Hidden fields (`Hidden = true`)

`[CmsField(Hidden = true)]` applies to any interface (for example, `Article.InternalNote` in the sample is a hidden `Text` field):

- **Excluded from reads and queries**: Removed from `GET /api/schema`, the GraphQL schema, item read responses, the query DSL's field allowlist and search whitelist, `translation.fields`, and external revision snapshots (the raw database snapshot still preserves the value for reverts).
- **When also a many-to-one foreign key**:
  - **Not addressable by field name**: GraphQL create, update, and filter inputs omit it, and REST `filter`, `sort`, `fields`, `facets`, and `aggregate` return `Unknown field`.
  - **Relation still works normally**: `deep`, `relation.field` filtering/sorting, and relation facets all work as usual, and `GET /api/schema` still exposes the `foreignKey` name on the relation.

::: danger Security Warning
`[CmsField(Hidden = true)]` is **not** a write-access boundary. REST create and update merge logic does not check `Hidden`, so a client that knows the field name can still write to it. Always pair `Hidden = true` with `ReadOnly = true` if clients must never modify the field.
:::

### Cleanup on write

Write payloads are normalized before persistence:

- **Unrecognized keys**: Silently dropped with no error — a misspelled field name still returns success without storing the value.
- **Choice and tags**: `MultiSelect` and `CheckboxGroup` deduplicate while preserving first occurrence; `Tags` rejects blank values and drops duplicates.
- **Files and repeaters**: `Files` drops `Guid.Empty` and duplicates; `Repeater` drops completely blank rows, while error messages still number rows 1-based against the original input order (including dropped rows).

## What `RichText` stores

Every `RichText` write through the API — from the admin editor, REST, GraphQL, or custom scripts — passes through a single server-side sanitizer (`GanssHtmlSanitizer`). Tags, attributes, and URL schemes each follow an explicit allowlist; disallowed elements are removed along with their entire subtrees (see [Chapter 19: Admin Customization](19-admin-customization.md) for editor-side considerations).

- **Allowed tags**: Basic text formatting, `h2` and lower headings, links, images, simple tables, `sub`/`sup`, and `span` (no `h1`, no `div`).
- **Allowed URL schemes**: Absolute URLs must use `http`, `https`, or `mailto`; relative paths (such as uploaded editor images) are preserved. A disallowed URL strips only that attribute, not the element.

### Links: `target` and `rel`

`rel` is never stored as submitted — the server always derives it from `target`:

| Submitted HTML | Stored HTML |
|---|---|
| `<a href="…" target="_blank">` | `<a href="…" target="_blank" rel="noopener">` |
| Any other `target` value | `<a href="…">` |

Only an exact, case-sensitive `_blank` survives. `_Blank`, `_self`, or a link whose `href` was stripped lose both `target` and `rel`. Although `target` is on the global attribute allowlist, it is retained only on `<a>` and stripped unconditionally from all other elements.

### Images: `width` and `height`

- **`width`**: Survives only on `<img>` and only when the entire value matches `\A[1-9][0-9]{0,4}\z` (a 1-to-5-digit pixel integer with no leading zero, unit, percentage, or whitespace). `width` is stripped from all other elements.
- **`height`**: Not allowlisted and never stored. Sending both dimensions into a layout constrained only by `max-width: 100%` squashes images; render `RichText` images with `max-width: 100%` and unconstrained height so the stored `width` preserves aspect ratio.

::: info Info
Both rules are centralized policy in `GanssHtmlSanitizer`. To allow `noreferrer`, percentage widths, or stored heights, customize that class directly rather than the editor dialog. The same sanitizer also normalizes table `<thead>` elements (see [Chapter 19](19-admin-customization.md)).
:::

## Adding a custom field editor

The walkthrough below replaces the default `TextField` for `Color` with a native color swatch picker. Every field editor component accepts the same three props (`field`, `modelValue`, optional `disabled`) and emits `update:modelValue`:

```ts
defineProps<{ field: FieldMeta; modelValue: unknown; disabled?: boolean }>()
defineEmits<{ (e: 'update:modelValue', v: unknown): void }>()
```

**1. Create the component** — `frontend/src/components/fields/ColorSwatchField.vue`: <!-- citation-guard:allow: the file the reader creates in this walkthrough -->

```vue
<script setup lang="ts">
import { Input } from '@/components/ui/input'
import type { FieldMeta } from '../../types/schema'

defineProps<{ field: FieldMeta; modelValue: unknown; disabled?: boolean }>()
const emit = defineEmits<{ (e: 'update:modelValue', v: unknown): void }>()

// The native color input uses the #rrggbb form; fall back to black while the field is still empty.
function onPick(e: Event): void {
  emit('update:modelValue', (e.target as HTMLInputElement).value)
}
</script>

<template>
  <div class="flex items-center gap-2">
    <input
      type="color"
      :value="(modelValue as string) || '#000000'"
      :disabled="disabled"
      class="border-input h-9 w-12 shrink-0 cursor-pointer rounded-md border p-0.5"
      @input="onPick"
    />
    <Input
      :model-value="(modelValue as string)"
      :disabled="disabled"
      :maxlength="field.maxLength ?? undefined"
      @update:model-value="(v) => emit('update:modelValue', v)"
    />
  </div>
</template>
```

**2. Register it** — swap the `color` entry in `frontend/src/lib/fieldTypes/registry.ts`; defaults, parsing, serialization, and list formatting remain valid for a string field:

```ts
import ColorSwatchField from '../../components/fields/ColorSwatchField.vue'
// …
color: def({ component: ColorSwatchField, listColumn: asString }),
```

`FieldInput.vue` resolves components by `field.interface`, so every `Color` field across all collections updates automatically.

**3. Verify** — restart the admin SPA dev server and open any item with a `Color` field to see the color swatch beside the text input.

::: tip Tip: Editor implementation notes
- **Fallthrough `id` attribute**: `FieldInput.vue` forwards an `id` binding as a fallthrough attribute (not a declared prop). Editors whose root element is a native input receive it automatically for `<label>` association; editors wrapped in a `div` receive `id` on the wrapper instead and must wire labeling internally.
- **Blank-value conventions**: Non-string fields (`number`, `slider`, `rating`, `boolean`, `checkbox`, `uuid`, etc.) emit `null` when cleared; text interfaces deliberately emit an empty string `""` so clearing a text field actually empties it.
:::

::: warning Caution: Adding a brand-new `FieldInterface`
The `FieldInterface` union in `frontend/src/lib/fieldTypes/types.ts` is closed. Introducing a genuinely new interface value (rather than swapping an existing editor) requires updating the backend `FieldInterface` enum, the frontend union type, and the registry together. Schema contract tests catch drift in both directions (missing frontend entries or stale frontend entries).

To regenerate the schema snapshot used by contract tests, run the backend test once with `UPDATE_SCHEMA_SNAPSHOT=1`, then unset the variable immediately afterward so subsequent unrelated test runs validate rather than overwrite the snapshot.
:::

## What's next

With field interfaces selected, the next step is storing per-language values — covered in [Chapter 7: Multilingual Content](07-i18n.md).
