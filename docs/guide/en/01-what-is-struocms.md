# 1. What StruoCMS Is

Building a content management system from scratch usually means rebuilding the same infrastructure every time: users and permissions, file storage, multilingual content, and REST and GraphQL APIs. StruoCMS is a forkable headless CMS template built on .NET 10 and SqlSugar, verified on PostgreSQL, SQL Server, MySQL, and MariaDB, with a Vue 3 single-page application as its admin UI.

After forking, you declare content collections in your own project. StruoCMS turns those declarations into database tables, APIs, and admin screens so your team can focus on the content model rather than boilerplate infrastructure.

## What it includes

- **Collection engine**: A single C# entity declaration drives the table schema, REST endpoints, GraphQL schema, query DSL, and admin form screens—update one place and all five layers stay in sync.
- **REST API**: Every response uses a unified envelope—`{success, data, meta?}` on success and `{success:false, error:{code, message, details?, traceId?}}` on failure—so clients handle responses consistently.
- **GraphQL API**: The schema is generated from the same collection metadata as REST, guaranteeing an identical data shape across both APIs.
- **Query DSL**: Every filter, sort, and relation path is validated against metadata before SQL is generated; misspelled field names are rejected up front.
- **Authentication**: Supports both cookie and bearer-token authentication, with Argon2id password hashing. OpenID Connect (OIDC) single sign-on is built into the core for integrating existing identity providers and is disabled by default.
- **Role-based permissions (RBAC)**: Read, write, and delete permissions are granted per collection.
- **Files and media**: Choose between local disk or S3-compatible storage, with on-the-fly image transforms during download—no separate transcoding service required.
- **Revisions and soft delete**: Core capabilities toggled independently per collection, rather than forced site-wide.
- **Multilingual content**: Fields can store independent translations per language so language variants of the same record do not interfere with one another.
- **Site settings and branding**: A single site-wide settings record that super-admins edit directly in the admin UI without touching config files or redeploying.
- **Admin SPA**: A Vue 3 single-page application bringing all of the above together in one interface.

## What you build yourself

The content model starts with you. A fresh StruoCMS install ships with zero business collections—Article, Tag, and Category are yours to declare. After forking, place your collection classes in the API host project (`Struo.Api`) or in a separate assembly listed in `Struo:ContentAssemblies`. StruoCMS scans those assemblies at startup to expose REST endpoints and the GraphQL schema automatically. Database tables come from migrations, which `make:migration` generates from those same entity classes.

Three responsibilities remain yours:

- Writing database migrations for your own collections.
- Implementing business logic in your own services or collections.
- Deploying the application to your target environment.

The core stays strictly at the framework layer.

::: tip Optional blog sample: `./struo sample:install`
`templates/samples/blog/` ships an optional blog sample as template files using collections like Article and Category to demonstrate how to define a content model with core primitives. Running `./struo sample:install` (`.\struo sample:install` on Windows) copies those files into the `src/Struo.Api` host project as ordinary fork source code that you can keep, edit, or delete. See [Chapter 23: Blog Sample Walkthrough](23-sample-walkthrough.md) for installation, walkthrough, and removal details.
:::

## What a fresh install looks like

A freshly installed StruoCMS instance with no custom collections looks like this:

- **Database**: After running `migrate`, the database contains exactly twelve tables—the eleven framework tables plus `struo_schema_versions`, which tracks applied migrations.
- **Admin sidebar**: There are no content groups, only System. For a super-admin, System lists Language, Role, and User. The other four framework collections (`File`, `MediaFolder`, `Permission`, and `UserRole`) set `Hidden = true`—a UI display flag, not a permission control—so they stay out of the sidebar.
- **Fixed items**: Dashboard is always visible; Media Library appears for callers with the `file.read` permission (or super-admins); Settings appears only for super-admins.

::: info Info
This empty state is intentional, not a broken install. The core deliberately ships with zero business content so your own collections can fill it in.
:::

## Supported databases

`Database:DbType` accepts five values: `PostgreSQL`, `MySql`, `SqlServer`, `Sqlite`, and `Oracle`.

| `DbType` | Status |
|---|---|
| `PostgreSQL` | Verified (PostgreSQL 13.2) |
| `SqlServer` | Verified (SQL Server 2025) |
| `MySql` | Verified (MySQL 8.4, MariaDB 11.8) |
| `Sqlite` | Test suite only |
| `Oracle` | Type mappings exist, unverified |

**Verified** means the entire test suite passes against that backend. MariaDB uses the `MySql` setting. On every backend, the framework tables are created by the same core migrations.

A few behavioral differences remain across backends:

- `id` ordering on SQL Server: see [Chapter 10](10-query-basics.md).
- Precision of averages: see [Chapter 11](11-query-advanced.md).
- MySQL/MariaDB character set and `sql_mode`, plus Oracle limitations: see [Chapter 21, "Backend differences"](21-schema-and-upgrades.md#backend-differences).

::: warning Caution
Oracle has never been verified against a live instance. Verify it thoroughly in your own environment before relying on it in production.
:::

## What's next

- To understand how the codebase is layered and where the core/sample boundary sits, read [Chapter 2: Architecture](02-architecture.md).
- To skip the theory and run the API and admin SPA right away, head to [Chapter 3: Getting Started](03-getting-started.md).
