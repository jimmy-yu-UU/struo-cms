# StruoCMS

[![CI](https://github.com/jimmy-yu-UU/struo-cms/actions/workflows/ci.yml/badge.svg)](https://github.com/jimmy-yu-UU/struo-cms/actions/workflows/ci.yml)

StruoCMS is a headless CMS template built on .NET 10 and SqlSugar, verified on PostgreSQL, SQL Server, MySQL, and MariaDB, with a Vue 3 single-page application as its admin UI. After forking, you declare content collections in your own project, and StruoCMS turns them into database tables, APIs, and admin screens. `./struo project:init <Name>` gives your fork its own solution file name, user-secrets id and default project name.

Your content model starts with you: a fresh install ships with zero business collections—Article, Tag, and Category are all yours to declare. `./struo sample:install` optionally copies a small blog sample (Article, Tag, Category and related entities, plus its migration) into the host project, showing how to define collections using the core primitives. The copied files are yours from then on: keep, edit or delete them.

> [!NOTE]
> **Project status**: StruoCMS is at the release-candidate stage of 1.0: the features planned for 1.0 are complete, and only fixes go in before the final release. A fix can still be a breaking change, such as a default configuration value, a table schema, or an endpoint shape. The current version and every breaking change are tracked in the [changelog](CHANGELOG.md). Review each breaking entry against your fork before merging a newer core release.

## What it includes

- **Collection engine**: Declare a C# entity with attributes, and StruoCMS derives the table schema, REST endpoints, GraphQL schema, query DSL, and admin form screens from that single definition.
- **REST and GraphQL APIs**: Both are generated from the same collection metadata, and every REST response follows a unified response envelope.
- **Authentication and role-based permissions (RBAC)**: Supports cookie and bearer-token authentication, Argon2id password hashing, and OpenID Connect (OIDC) single sign-on (disabled by default), with read, write, and delete permissions granted per collection.
- **Files and media**: Local-disk or S3-compatible storage backends, with on-the-fly image transforms during downloads.
- **Revisions and soft delete**: Core capabilities that can be toggled independently per collection.
- **Multilingual content, site settings, and branding**: Store per-language field translations and manage site-wide settings directly in the admin UI as a super-admin.
- **Admin SPA**: A Vue 3 single-page application that brings every capability above into one interface.

## Quick start

### Option 1: Full stack with Docker Compose

The fastest way to run StruoCMS for development and testing requires only Docker with Compose.

> [!IMPORTANT]
> Before starting the stack, copy `.env.example` to `.env` and set `STRUO_ADMIN_PASSWORD` (and change `STRUO_ADMIN_EMAIL` from the default). Compose refuses to start if `STRUO_ADMIN_PASSWORD` is empty.

```bash
cp .env.example .env
# Edit .env to set STRUO_ADMIN_PASSWORD (and update STRUO_ADMIN_EMAIL)

docker compose up -d --build
docker compose ps   # Wait until postgres, redis, and api show (healthy)
```

Open `http://localhost:8080` and sign in using `STRUO_ADMIN_EMAIL` (default `admin@admin.com`) and the password you set. The API is available at `http://localhost:8081`. On first startup, the API runs database migrations and seeds this administrator account.

- **Port overrides**: If a default port is already in use, override `STRUO_ADMIN_PORT`, `STRUO_API_PORT`, `STRUO_PG_PORT`, or `STRUO_REDIS_PORT` in `.env`.
- **HTTPS and `Secure` cookies**: The Compose stack runs in the `Production` environment, so the session cookie carries the `Secure` attribute. Local login works on `http://localhost`, but any other hostname requires HTTPS in front.
- **Keeping or wiping data**: `docker compose down` preserves database and upload volumes; `docker compose down -v` deletes them.

> [!WARNING]
> Ports bind to `127.0.0.1` by default. Setting `STRUO_BIND_ADDRESS=0.0.0.0` exposes the services to the network along with the fixed development passwords and password-less Redis instance.

### Option 2: Run the API and admin SPA locally

For active development or custom setups, start only PostgreSQL and Redis via Compose and run the API and admin UI directly on your machine.

**Prerequisites**: .NET SDK 10.0.x, Node.js 24, pnpm 10.x, and Docker with Compose.

> [!NOTE]
> Docker Compose evaluates the entire `docker-compose.yml` on every command. Even when you do not start `api`, `STRUO_ADMIN_PASSWORD` must still be set to a non-empty value in `.env` or your environment.

```bash
# 1. Start PostgreSQL and Redis
docker compose up -d postgres redis

# 2. Create the local settings file (gitignored)
cp src/Struo.Api/appsettings.Development.json.example src/Struo.Api/appsettings.Development.json

# 3. Create the schema and seed data (requires setting the bootstrap admin password first)
./struo migrate    # .\struo migrate on Windows

# 4. Run the API (listens on http://localhost:5221)
./struo

# 5. In a second terminal, run the admin SPA (listens on http://localhost:5173, proxies /api to :5221)
cd frontend
pnpm install
pnpm dev
```

Open `http://localhost:5173` to sign in. The `migrate` command seeds the bootstrap administrator account and requires `Auth__BootstrapAdmin__Password` (or the matching key in `appsettings.Development.json`); you should also set `Auth__BootstrapAdmin__Email` to replace the default. The API refuses to start until pending migrations have been applied.

For full setup details—including port overrides and health checks—see [Chapter 3: Getting Started](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/03-getting-started).

## Architecture

The backend consists of four projects with strict one-way dependencies (`Struo.Domain`, `Struo.Application`, `Struo.Infrastructure`, `Struo.Api`), paired with the standalone `frontend/` workspace and `schema/` contract snapshots. See [Chapter 2: Architecture](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/02-architecture) for the complete picture.

## Documentation

The complete manual is published on the [official site](https://jimmy-yu-uu.github.io/struo-cms-official-site/) in both English and Traditional Chinese, chapter for chapter:

- **Start here**: Read [Chapter 1: What StruoCMS Is](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/01-what-is-struocms).
- **After forking**: Walk through [Chapter 25: After Forking](https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/25-after-forking).
- **Working with AI coding agents**: Read [`AGENTS.md`](AGENTS.md) first.

## CI and SonarQube Cloud

The `sonar-backend` and `sonar-frontend` jobs in `.github/workflows/ci.yml` analyze code on SonarQube Cloud. To enable them in a fork, configure the repository variables `SONAR_ORGANIZATION`, `SONAR_BACKEND_PROJECT_KEY`, and `SONAR_FRONTEND_PROJECT_KEY`, plus the `SONAR_TOKEN` secret. Both jobs are skipped automatically when `SONAR_ORGANIZATION` is unset.

## License

StruoCMS is released under the [MIT License](LICENSE). Third-party components in the container images whose declared licenses are not MIT, ISC, BSD, or 0BSD are listed with their license terms in [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) (API image) and [`frontend/THIRD-PARTY-NOTICES.md`](frontend/THIRD-PARTY-NOTICES.md) (admin image). These files are not an exhaustive inventory of everything inside the images.

---

[繁體中文說明](README.zh-TW.md)
