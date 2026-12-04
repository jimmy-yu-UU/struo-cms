# 24. Joining a Database Built by v0.8.x

This chapter walks through bringing a database created by v0.8.x startup CodeFirst under FluentMigrator management so you can run `migrate` as described in [Chapter 21: Schema Management and Upgrades](21-schema-and-upgrades.md).

Such a database contains the framework tables without a version table. `migrate:baseline` is built specifically for this: it records the migrations matching the v0.8 schema as applied without executing them. Every step below has been verified on PostgreSQL, SQL Server, MySQL, and MariaDB.

::: danger Before you start: back up and keep the table prefix
- **Back up the database first**: No command reverses a migration.
- **Keep `Database:TablePrefix` unchanged**: Changing the prefix causes `migrate` to create a second, empty set of framework tables under the new names instead of joining your existing data.
:::

## Step-by-step procedure

1. **Back up the database.**
2. **Merge the newer core and build**, keeping `Database:TablePrefix` identical to your existing deployment.
3. **Remove `Database:MigrationsPath` and `Database:AutoSyncSchema`** from all `appsettings.*` files and environment variables. Both keys have no effect, and the API logs a startup warning for each one still present:

   ```
   [17:42:58 WRN] The configuration key Database:MigrationsPath is not used: migrations are code in the scanned assemblies and are applied with the 'migrate' command.
   …
   ```

   `.sql` scripts are not executed by the host. Any schema changes they already applied stay in the database; confirm your entity classes accurately describe them.

4. **Before baselining, author migrations for your fork's existing tables.** Run `make:migration` once for each collection, translation sidecar, and junction whose table already exists (the example below uses an example content project at `src/Acme.Content`; point `--output` and `--namespace` at your own content project):

   ```
   $ ./struo make:migration CreateNotes --entity Note --output src/Acme.Content/Migrations --namespace Acme.Content.Migrations
   Created /srv/struo-cms/src/Acme.Content/Migrations/202612041340_CreateNotes.cs
   ```

   Review the generated files and rebuild (and rebuild container images if you deploy via images). When run via `./struo`, relative `--output` paths resolve against the **directory where the command was started** (such as `src/Acme.Content/Migrations`); when run via the long form `dotnet run --project src/Struo.Api`, they resolve against `src/Struo.Api`. In either case, the directory must already exist ([Chapter 21, "Writing a migration"](21-schema-and-upgrades.md#writing-a-migration)).

   ::: warning Two critical constraints for step 4
   - **Never generate a migration for a table that does not exist yet**: `migrate:baseline` marks every present fork migration as applied without running it, so a non-existent table would never be created. Add migrations for new tables only after step 5.
   - **Forks with multiple v0.8.x databases**: Baseline **every** pre-migration database before adding any fork migration beyond step 4; otherwise migrations added after the first baseline will be skipped on databases baselined later. Before baselining any database, confirm its live schema already contains everything created by the migrations present at that moment.
   :::

5. **Run `migrate:baseline` once.** Until you do, both `migrate` and API startup refuse with instructions to run `migrate:baseline`. The command acquires the migration lock, writes version rows in a single transaction — core up through `SeedCoreData`, the sample if enabled, and your fork's migrations — and logs FluentMigrator's SQL:

   ```
   $ ./struo migrate:baseline
   …
   Recorded 202610080000  CreateCoreSchema
   Recorded 202610080001  SeedCoreData
   Recorded 202612041340  CreateNotes
   3 migration(s) recorded as applied.
   ```

   ::: info Safety of `migrate:baseline`
   `SeedCoreData` is recorded without executing, leaving existing users, roles, and languages untouched. Because baseline only creates the version table, it can run while v0.8.x instances are still serving. It refuses with exit code `1` if version records already exist or framework tables are missing.
   :::

6. **MySQL and MariaDB only: convert the database and framework tables to `utf8mb4`.** `migrate` refuses databases whose default (or any framework table's default) is not `utf8mb4`, so complete "MySQL/MariaDB: character set to utf8mb4" below before step 7. PostgreSQL and SQL Server proceed directly to step 7.

7. **Run `migrate`.** Applies core migrations newer than `SeedCoreData` (`AddLanguageCodeUniqueIndex`, `CreateRoleCapabilities`, `DropRoleCapabilities`, `ConvertStringColumnsToUtf8Mb4`, `AddFileStorageKeyIndex`) plus any migrations added after baseline; prints `Nothing to migrate.` if none are pending.
   - **Duplicate language codes**: If two language codes compare equal on your database, `AddLanguageCodeUniqueIndex` stops the run.
   - **MySQL/MariaDB collation collisions**: If two values in a unique column compare equal under the `utf8mb4` collation, `ConvertStringColumnsToUtf8Mb4` stops as well (see the [changelog](changelog.md) for queries to locate and deduplicate them).
   - **Write locks on large file tables**: `AddFileStorageKeyIndex` (`202612030000`) adds a non-unique index on the files table's `storagekey` column; on a large table, writes may be blocked while the index builds.
   - **Step 6 skipped**: `migrate` stops before applying anything and prints the required conversion statements.

8. **Run `migrate:check`.**
   - PostgreSQL should report `0 error(s), 0 warning(s)`.
   - MySQL and MariaDB report `0 error(s), 0 warning(s)` once all string columns are `utf8mb4`, or warn per non-`utf8mb4` column.
   - SQL Server warns once per `varchar` string column:

   ```
   $ dotnet run --project src/Struo.Api -- migrate:check
   WARNING article_tags.note: database has non-Unicode varchar (length 255); characters outside the collation's code page are lost, use nvarchar
   …
   0 error(s), 30 warning(s)
   ```

   Warning counts vary with your tables. Any **error** signals a mismatch between an entity and its live table (typically a column declared on an entity missing from the table, or a `.sql` script change not reflected on the entity). Resolve all errors before starting in Development, where startup checks refuse on errors.

9. **Complete your backend's Step 9 items under "Per-backend manual SQL steps" below.** `migrate:check` cannot inspect SQL Server's access-token index or MySQL/MariaDB timestamp precision. On SQL Server, complete those steps before starting the API so Chinese or emoji characters are not corrupted into `?`.

10. **Start the API.**

## Per-backend manual SQL steps

Stop the API before executing these statements. Table and index names assume the default `struo_` prefix; adjust them if you customized `Database:TablePrefix`. Each subsection notes where it fits in the ten-step sequence above.

### SQL Server: the access-token index (required)

> **When to run**: Step 9 (after `migrate` and `migrate:check`, before starting the API).

v0.8.x created a unique index on `struo_users.accesstoken`. Because SQL Server unique indexes allow only a single `NULL`, creating a second user without an access token fails. Replace it with a non-unique index:

```sql
DROP INDEX ux_struo_users_accesstoken ON struo_users;
CREATE INDEX ix_struo_users_accesstoken ON struo_users (accesstoken);
```

On PostgreSQL and MySQL/MariaDB, multiple `NULL`s do not collide, so this step is optional (PostgreSQL's `DROP INDEX` omits `ON struo_users`; the rest is identical).

### SQL Server: `varchar` to `nvarchar`

> **When to run**: Step 9 (after replacing the access-token index above, before starting the API).

::: danger Convert before storing non-ASCII text
v0.8.x created string columns as `varchar`. Characters outside the collation's code page (such as Chinese text or emoji under a Latin1 collation) are saved as `?`, and converting to `nvarchar` later cannot recover corrupted values.
:::

Indexed columns cannot be altered in place: each index must be dropped, the column altered, and the index recreated. The read-only query below generates all three steps across core, sample, and fork tables while preserving lengths, nullability, index names, uniqueness, and key column order:

```sql
WITH cols AS (
    SELECT c.object_id, c.column_id, c.name, c.max_length, c.is_nullable
    FROM sys.columns c
    JOIN sys.tables t ON t.object_id = c.object_id
    JOIN sys.types ty ON ty.user_type_id = c.user_type_id
    WHERE ty.name = 'varchar' AND t.is_ms_shipped = 0
),
idx AS (
    SELECT DISTINCT i.object_id, i.index_id, i.name, i.is_unique
    FROM sys.indexes i
    JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
    JOIN cols ON cols.object_id = ic.object_id AND cols.column_id = ic.column_id
    WHERE i.is_primary_key = 0 AND i.is_unique_constraint = 0
)
SELECT stmt FROM (
    SELECT 1 AS step, OBJECT_NAME(object_id) AS tbl, name AS item,
           'DROP INDEX ' + QUOTENAME(name) + ' ON ' + QUOTENAME(OBJECT_NAME(object_id)) + ';' AS stmt
    FROM idx
    UNION ALL
    SELECT 2, OBJECT_NAME(object_id), name,
           'ALTER TABLE ' + QUOTENAME(OBJECT_NAME(object_id)) + ' ALTER COLUMN ' + QUOTENAME(name)
           + ' nvarchar(' + CASE WHEN max_length = -1 OR max_length > 4000 THEN 'max'
                                 ELSE CAST(max_length AS varchar(4)) END + ')'
           + CASE WHEN is_nullable = 1 THEN ' NULL;' ELSE ' NOT NULL;' END
    FROM cols
    UNION ALL
    SELECT 3, OBJECT_NAME(object_id), name,
           'CREATE ' + CASE WHEN is_unique = 1 THEN 'UNIQUE ' ELSE '' END + 'INDEX ' + QUOTENAME(name)
           + ' ON ' + QUOTENAME(OBJECT_NAME(object_id)) + ' ('
           + (SELECT STRING_AGG(QUOTENAME(c.name) + CASE WHEN ic.is_descending_key = 1 THEN ' DESC' ELSE '' END, ', ')
                     WITHIN GROUP (ORDER BY ic.key_ordinal)
              FROM sys.index_columns ic
              JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
              WHERE ic.object_id = idx.object_id AND ic.index_id = idx.index_id AND ic.is_included_column = 0)
           + ');'
    FROM idx
) s
ORDER BY step, tbl, item;
```

Complete the access-token index change first, review the generated statements, and execute them together between `SET XACT_ABORT ON; BEGIN TRANSACTION;` and `COMMIT;`. Afterwards, `migrate:check` should report `0 error(s), 0 warning(s)`.

### MySQL/MariaDB: `datetime` to `datetime(6)`

> **When to run**: Step 9 (after `migrate` and `migrate:check`, before starting the API).

Most timestamp columns created by v0.8.x use whole-second `datetime`, whereas new databases use microsecond `datetime(6)`. Without microsecond precision, rows inserted within the same second cannot be ordered consistently by the default `createdAt` sort.

The query below generates one `ALTER TABLE` statement per table across core, sample, and fork tables (skipping columns already at `datetime(6)` and the version table's `appliedon`) while preserving nullability:

```sql
SET SESSION group_concat_max_len = 1000000;
SELECT CONCAT('ALTER TABLE `', TABLE_NAME, '` ',
              GROUP_CONCAT(CONCAT('MODIFY `', COLUMN_NAME, '` datetime(6) ',
                                  IF(IS_NULLABLE = 'YES', 'NULL', 'NOT NULL'))
                           ORDER BY ORDINAL_POSITION SEPARATOR ', '),
              ';') AS stmt
FROM information_schema.COLUMNS
WHERE TABLE_SCHEMA = DATABASE()
  AND COLUMN_TYPE = 'datetime'
  AND TABLE_NAME <> 'struo_schema_versions'
GROUP BY TABLE_NAME
ORDER BY TABLE_NAME;
```

::: warning `MODIFY` defaults and avoiding a fork migration
- `MODIFY` drops any column default value not restated in the clause. None of the core or sample timestamp columns declare a default; if any of yours do, restore them in the generated statement.
- Do not package this change as a fork migration — any deployment baselined later would record it as applied without executing it.
:::

### MySQL/MariaDB: character set to utf8mb4

> **When to run**: Step 6 (after `migrate:baseline`, before running `migrate`).

String columns outside `utf8mb4` reject 4-byte characters such as emoji (causing `INTERNAL_SERVER_ERROR`), and `migrate:check` warns on each one. Because columns declared without a character set inherit their table's default, `migrate` and `Database:MigrateOnStartup` read the database's default character set/collation and each existing framework table's default collation before applying anything — if any defaults to a non-`utf8mb4` charset (such as `utf8mb3` or `latin1`), nothing is applied or modified, `migrate` exits `1`, the API refuses to start, and the output lists the exact `ALTER` statements to run.

::: details Example output: `migrate` refusal on a MySQL 8.4 `utf8mb3` database
```
migrate failed: migrations on MySQL and MariaDB need utf8mb4 as the default character set of the database and the framework tables, and the items below do not have it, so nothing was applied or changed.
Database `u3` has the default character set utf8mb3.
Table `struo_file_translations` has the default collation utf8mb3_general_ci.
Table `struo_files` has the default collation utf8mb3_general_ci.
Table `struo_languages` has the default collation utf8mb3_general_ci.
Table `struo_media_folders` has the default collation utf8mb3_general_ci.
Table `struo_permissions` has the default collation utf8mb3_general_ci.
Table `struo_revisions` has the default collation utf8mb3_general_ci.
Table `struo_roles` has the default collation utf8mb3_general_ci.
Table `struo_schema_versions` has the default collation utf8mb3_general_ci.
Table `struo_site_settings` has the default collation utf8mb3_general_ci.
Table `struo_user_roles` has the default collation utf8mb3_general_ci.
Table `struo_user_sessions` has the default collation utf8mb3_general_ci.
Table `struo_users` has the default collation utf8mb3_general_ci.
Run these statements, then run 'migrate' again:
ALTER DATABASE `u3` CHARACTER SET utf8mb4;
ALTER TABLE `struo_file_translations` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_files` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_languages` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_media_folders` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_permissions` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_revisions` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_roles` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_schema_versions` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_site_settings` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_user_roles` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_user_sessions` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_users` CONVERT TO CHARACTER SET utf8mb4;
Convert tables of your own that do not default to utf8mb4 with ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4;
'migrate:check' lists their columns.
```
:::

Choose statements based on the database's current default:

| Database default | Statements to run |
|---|---|
| Not `utf8mb4` | Run `ALTER DATABASE` first, then `ALTER TABLE` per table |
| `utf8mb4` (any collation) | Run `ALTER TABLE` per table with the database collation |

You can run the statements printed by the error, or use the query below to generate `ALTER TABLE` statements covering all tables — including your fork's own tables and any `utf8mb4` table that still holds a non-`utf8mb4` column:

- **Execution order**: When the database default is not `utf8mb4`, **run `ALTER DATABASE` first** before running the `ALTER TABLE` statements or the generator query (the query reads the database's collation, and appending a non-`utf8mb4` collation like `COLLATE latin1_swedish_ci` to `CONVERT TO CHARACTER SET utf8mb4` is rejected); skip `ALTER DATABASE` if the database already defaults to `utf8mb4`. Either way, converted tables and future tables share the same collation, preventing `Illegal mix of collations` errors when comparing columns.
- **Verified combinations**: Tested on MySQL 8.4 and MariaDB 11.8 across `utf8mb3` databases, `latin1` databases, and `utf8mb4_unicode_ci` databases with `utf8mb3` tables.

```sql
ALTER DATABASE `<your database>` CHARACTER SET utf8mb4;
```

```sql
SELECT CONCAT('ALTER TABLE `', t.TABLE_NAME, '` CONVERT TO CHARACTER SET utf8mb4 COLLATE ',
              s.DEFAULT_COLLATION_NAME, ';') AS stmt
FROM information_schema.TABLES t
JOIN information_schema.SCHEMATA s ON s.SCHEMA_NAME = t.TABLE_SCHEMA
WHERE t.TABLE_SCHEMA = DATABASE()
  AND t.TABLE_TYPE = 'BASE TABLE'
  AND (t.TABLE_COLLATION NOT LIKE 'utf8mb4\_%'
       OR EXISTS (SELECT 1 FROM information_schema.COLUMNS c
                  WHERE c.TABLE_SCHEMA = t.TABLE_SCHEMA
                    AND c.TABLE_NAME = t.TABLE_NAME
                    AND c.CHARACTER_SET_NAME IS NOT NULL
                    AND c.CHARACTER_SET_NAME <> 'utf8mb4'))
ORDER BY t.TABLE_NAME;
```

::: warning Side effects of `CONVERT TO`
- **All text columns in the table are converted**: `CONVERT TO` converts every text column (preserving indexes and nullability, with existing `utf8mb3`/`latin1` text reading identically) and sets the table's default character set and collation. Columns intentionally declared with another charset such as `ascii` are converted too — review generated statements for such tables first.
- **`TEXT` widens to `MEDIUMTEXT`**: On both MySQL 8.4 and MariaDB 11.8 (for `latin1` and `utf8mb3`), `CONVERT TO` widens `TEXT` columns to `MEDIUMTEXT`, and `migrate:check` accepts the result cleanly. Core tables have no `TEXT` columns, though fork tables created with `AsString` (8193–65535) or `AsFixedLengthString` (256–65535) may.
:::

Once executed, the generator query returns zero rows, `migrate` succeeds, and `migrate:check` reports no character-set warnings.

#### Comparison after the conversion

A converted column's final collation depends on the path taken:

| Path | Resulting column collation |
|---|---|
| `CONVERT TO` without `COLLATE` | Character set's default collation |
| `CONVERT TO` with `COLLATE <c>` | `<c>` |
| Column re-declared by `migrate` | Table's default collation |

The default collation for `utf8mb4` is `utf8mb4_0900_ai_ci` on MySQL 8.4 and `utf8mb4_uca1400_ai_ci` on MariaDB 11.8, regardless of the database collation. Expand the reference tables below to inspect equality and sort changes across five common starting collations; for other starting collations or custom `COLLATE` targets, use the duplicate-value query in the [changelog](changelog.md) entry on MySQL/MariaDB string columns under your target collation to detect colliding pairs beforehand.

::: details Expand: Equality and sort changes across five starting collations (MySQL 8.4 / MariaDB 11.8)
- **A**: MySQL 8.4, `utf8mb3_general_ci` → `utf8mb4_0900_ai_ci`
- **B**: MariaDB 11.8, `utf8mb3_general_ci` → `utf8mb4_uca1400_ai_ci`
- **C**: MariaDB 11.8, `utf8mb3_uca1400_ai_ci` → `utf8mb4_uca1400_ai_ci`
- **D**: MySQL 8.4, `latin1_swedish_ci` → `utf8mb4_0900_ai_ci`
- **E**: MariaDB 11.8, `latin1_swedish_ci` → `utf8mb4_uca1400_ai_ci`

Each cell shows "before → after", where `yes` means the pair compares equal; the last row indicates whether `a` sorts before `_`.

**Conversions A, B, and C:**

| Pair of values | A | B | C |
|---|---|---|---|
| `a` and `a` + trailing space | yes → no | yes → yes | yes → yes |
| `ß` (sharp s) and `ss` | no → yes | no → yes | yes → yes |
| `ß` (sharp s) and `s` | yes → no | yes → no | no → no |
| full-width `Ａ` and `A` | no → yes | no → yes | yes → yes |
| `a` and `a` + U+200B | no → yes | no → yes | yes → yes |
| `a` sorts before `_` | yes → no | yes → no | no → no |

**Conversions D and E (a dash means `latin1` cannot store the pair):**

| Pair of values | D | E |
|---|---|---|
| `a` and `a` + trailing space | yes → no | yes → yes |
| `ß` (sharp s) and `ss` | no → yes | no → yes |
| `ß` (sharp s) and `s` | no → no | no → no |
| full-width `Ａ` and `A` | — | — |
| `a` and `a` + U+200B | — | — |
| `a` sorts before `_` | yes → no | yes → no |
:::

## Leftovers

- **`struo_schema_migrations` table**: Deployments that configured `MigrationsPath` retain this table. Nothing reads it and `migrate:check` ignores it; drop it once your entities reflect all scripts, or retain it for historical records.
- **`db/migrations/` directory**: Safe to delete from your fork.
- **Index naming**: v0.8.x named unique group indexes and translation-sidecar indexes `Index_{table}_{columns}_Unique` (lowercase on PostgreSQL), whereas new databases name them `ux_…`. `migrate:check` matches by columns rather than names; before dropping or renaming one by name in a future migration, look up its actual name first.

## If step 4 was skipped

Skipping step 4 omits your fork's migrations from the baseline. Initially nothing breaks (`migrate:check` compares entities to live tables, so the API starts normally). Once you add the migration later, `migrate:status` marks it `Pending`, the API refuses to start, and `migrate` fails because the table already exists:

```
$ ./struo migrate
…
migrate failed: Migration run failed; lowest unrecorded version: 202612041340. 42P07: relation "notes" already exists
```

Provided no migration has been applied since the baseline, clear the version table, add the step 4 migrations, re-run `migrate:baseline`, and verify with `migrate:status`, `migrate`, and `migrate:check`:

```sql
DELETE FROM struo_schema_versions;
```

## What's next

Once joined, return to [Chapter 21: Schema Management and Upgrades](21-schema-and-upgrades.md) for day-to-day schema management and core upgrades, and see the [changelog](changelog.md) for per-release details.
