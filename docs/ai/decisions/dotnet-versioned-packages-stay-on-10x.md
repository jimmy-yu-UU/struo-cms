# Packages versioned with .NET stay on the 10.x line

## Decision

The packages that Microsoft versions together with the .NET release stay on 10.x in
`Directory.Packages.props` while the project targets `net10.0`: `Microsoft.AspNetCore.*`,
`Microsoft.Extensions.*`, `Microsoft.Bcl.Cryptography`, `Microsoft.Data.Sqlite` and
`System.Security.Cryptography.Pkcs`. `Npgsql` and `Serilog.AspNetCore` stay on 10.x with them.
`.github/dependabot.yml` ignores `version-update:semver-major` for all of these in the `nuget` entry, so
Dependabot proposes 10.x updates only.

## Why

The host runs on the ASP.NET Core 10 shared framework, which carries the 10.x builds of the
`Microsoft.Extensions.*` assemblies. An 11.x package reference replaces a single assembly of that set
with a build made for the next framework, and it brings the 11.x API surface with it: types the 10.x
code uses are marked obsolete there, and the build treats warnings as errors.

`Npgsql` and `Serilog.AspNetCore` are not Microsoft packages, but their 11.0.0 requires
`Microsoft.Extensions.*` 11.0.0 on `net10.0`, so either one brings the 11.x set in transitively.

The major for these packages moves together with the target framework, the SDK in `global.json` and the
`dotnet/*` base images, in one change. The root Dockerfile entry of `.github/dependabot.yml` ignores
`dotnet/*` majors for the same reason.

## Evidence

Measured 2026-12-17 in CI, each on a branch that changed only the named pins from 10.0.16 to 11.0.0:

- `Microsoft.AspNetCore.DataProtection.StackExchangeRedis` 11.0.0: the build fails with SYSLIB0066 at
  `src/Struo.Api/Hosting/StruoCmsStartupChecks.cs`, "'IStartupValidator' is obsolete: 'Implement
  IAsyncStartupValidator instead.'" The package brings `Microsoft.Extensions.Options` 11.x transitively.
- `Microsoft.Extensions.Caching.Abstractions`, `Microsoft.Extensions.Caching.Memory` and
  `Microsoft.Extensions.DependencyInjection.Abstractions` 11.0.0: the same SYSLIB0066 error.
- `Microsoft.Bcl.Cryptography` 11.0.0: restore fails with NU1903, advisory GHSA-jhxf-6qff-p2jg (high).
  10.0.16 is the patched version on the 10.x line.
- `Microsoft.Data.Sqlite` 11.0.0: the backend, e2e and docker jobs pass. It is held on 10.x with the
  others so that the whole set moves in one change.

Measured 2026-12-24, in CI and in the nuspec files on nuget.org:

- `Npgsql` 11.0.0: its `net10.0` group requires `Microsoft.Extensions.DependencyInjection.Abstractions`
  and `Microsoft.Extensions.Logging.Abstractions` 11.0.0. With both `Npgsql` and
  `Microsoft.Extensions.DependencyInjection.Abstractions` at 11.0.0, the backend, e2e and docker jobs
  pass.
- `Serilog.AspNetCore` 11.0.0: restore fails with NU1903 for `System.Text.Json` 11.0.0, advisories
  GHSA-jhxf-6qff-p2jg and GHSA-mr7c-36pq-2g89 (both high). The path is `Serilog.Settings.Configuration`
  11.0.0, then `Microsoft.Extensions.DependencyModel` 11.0.0.

## Unknowns

Whether the 11.x packages other than those listed above build against `net10.0` has not been tried.

Whether a later 11.0.x of `Microsoft.Bcl.Cryptography` carries the fix for GHSA-jhxf-6qff-p2jg has not
been checked.

Delete the ignore rules when the project moves to .NET 11.

## Referenced from

- `AGENTS.md`, "Prohibitions"
- `.github/dependabot.yml`, the `nuget` entry's `ignore` rules
