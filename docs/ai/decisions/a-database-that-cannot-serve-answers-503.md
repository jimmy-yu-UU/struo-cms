# A database that cannot serve the request answers 503

## Decision

A request fails with `DATABASE_UNAVAILABLE` in three situations, each decided where the information
is:

- **The command never got its connection.** `DatabaseErrorAop` keeps a `ConnectionOpenTracker` for
  each inner client. The tracker records that the running command tried to open its connection and
  whether the open succeeded, from SqlSugar's connection check hooks and from the connection's
  `StateChange` event. `Aop.OnError` rethrows a command that tried and did not succeed as
  `DatabaseUnavailableException`.
- **The connection was lost while a command ran.** The provider's exception reaches the caller
  unchanged. `DatabaseUnavailable.IsMatch` recognises it along the `InnerException` chain: a
  `DbException` whose `IsTransient` is true, a `DbException` caused by an `IOException` or a
  `SocketException`, or a SQL Server error of severity class 20 or above.
- **A transaction could not begin or commit.** `DatabaseTransaction` throws
  `DatabaseUnavailableException` when a begin or a commit fails and the connection is not open. A
  rollback leaves the client without a transaction and without a broken connection, however it
  ends.

A client stays usable after any of these. Outside a transaction, `Aop.OnError` closes a connection
the failed command left `Broken`, so the client's next command opens a new one; inside a
transaction the rollback does it. This covers the client the command ran on. A copy made with
`CopyNew()` carries the hooks of its source, and they act on the source's connection;
`DbReadinessCheck`, the one caller, disposes its copy after the probe. The migration lock holds a
client of its own, without these hooks.

The response is HTTP 503 on REST and on `/graphql`, with the fixed message
`DomainErrorMap.DatabaseUnavailableMessage` and a `Retry-After` header of
`Database:UnavailableRetryAfterSeconds`. The provider's error is logged once at Warning and is not
sent. The request log line of that response is a Warning as well: the exception handler and the
GraphQL error filter mark the response, and `RequestLogLevel` answers Warning for a marked 503. The
503 of `/health/ready` carries no mark and stays an Error. The API does not retry.

Limits of the rule:

- A cancelled request is never reported as unavailable.
- `DomainErrorMap.Map` asks the unique-key and deadlock checks first, so those stay 409.
- A missing table or column and a refused permission stay 500.
- What a driver marks transient is accepted as it is, so the set differs by backend. PostgreSQL's
  command timeout answers 503; the command timeout of MySQL, MariaDB and SQL Server answers 500.
- A GraphQL result that holds partial `data` next to this error is sent as 503 too. An incremental
  or a batched response keeps the status HotChocolate gives it.

## Why

- The connection state at `OnError` time does not tell an outage from an ordinary error. Outside a
  transaction SqlSugar runs readers with `CommandBehavior.CloseConnection`, so PostgreSQL, MySQL,
  MariaDB and SQL Server close the connection themselves when such a command fails. A missing table
  then looks like a lost connection.
- A failed open reaches the caller as a `SqlSugarException` with no inner exception. Nothing in the
  exception identifies it, so the hooks have to.
- The tracker listens to two signals because an async MySQL or MariaDB command opens its connection
  without calling the connection check hooks. Only `StateChange` shows that open.
- `OnError` receives SqlSugar's own wrapper, whose inner exception is null, so a lost connection
  cannot be recognised there. The provider exception the caller receives carries the type, the
  `IsTransient` mark and the inner transport exception.
- `BeginTranAsync` and `CommitTranAsync` run outside the catch that invokes `OnError`, and no
  connection-closing reader runs behind them, so the connection state is reliable at that point.
- A rollback on a lost connection throws and leaves `Ado.Transaction` set. MySQL and MariaDB also
  leave the connection `Broken`, which SqlSugar's `Ado.Close()` does not clear. Closing both lets
  the failure that caused the rollback reach the caller and lets the next command open a fresh
  connection.
- Message text is never read: it varies with the server version and its language.
- 503 with `Retry-After` tells a caller that the same request can succeed shortly, which 500 does
  not. The fixed message keeps the database host out of the response.

## Evidence

Measured 2026-11-30 through the published API in an SDK container, against PostgreSQL 17.11, MySQL
8.4.13, MariaDB 11.8.9 and SQL Server 2025 CU6 in disposable containers, and SQLite 3.53.3; drivers
Npgsql 10.0.4, MySqlConnector 2.6.2, Microsoft.Data.SqlClient 6.0.1, SqlSugarCore 5.1.4.221. Each
case ran twice with the same result. `Database:CommandTimeoutSeconds` was 20.

| Case | PostgreSQL | MySQL, MariaDB | SQL Server |
|---|---|---|---|
| Server stopped: read, write, GraphQL, login | 503 | 503 | 503 |
| Server connection limit reached | 503 | 503 | 503 |
| Session ended while a read waited on a lock | 503 | 503 | 503 |
| Session ended while a write waited inside its transaction | 503 | 503 | 503 |
| First request after a restart or after pooled sessions were ended | 503 | 200 | 200 |
| Read, write or GraphQL blocked by a table lock for 20 s | 503 | 500 | 500 |
| Paused container, request on a pooled connection | 503 after 50 s | 503 after 15 s | 500 after 25 s |
| Paused container, request on a new connection | 503 after 15 s | 503 after 15 s | 503 after 15 s |
| Missing table, missing column, refused permission | 500 | 500 | 500 |
| Unique-key violation, version conflict, deadlock | 409 | 409 | 409 |

- All 168 responses with `DATABASE_UNAVAILABLE` carried `Retry-After: 5`. None of 397 failure
  bodies held a provider name, a host, a table name or exception text.
- After a session was ended mid-request, the next read, write and GraphQL request answered 200 on
  all four backends.
- PostgreSQL, 30 requests after a restart with 23 pooled connections: 29 answered 200 and one 503.
- SQL Server, requests sent right after `docker unpause`: 6 of 64 answered 503 in 12 to 20 ms.
- SQLite: a database file whose directory is missing gives `DatabaseUnavailableException`; a
  database locked by another connection answers 500 after 20 s.
- Below HTTP, with a client built by `SqlSugarClientFactory.Create` per case: an unresolvable host,
  a refused port, a refused password and a missing database each gave
  `DatabaseUnavailableException` for a reader, a count, a non-query and a transaction begin, 16 of
  16 on each of the four backends. A missing table, a missing column and a unique-key violation
  gave the provider exception with `IsMatch` false, in and out of a transaction, on all five.
- The live test classes `DatabaseUnavailableBackendTests`, `DatabaseUnavailableDriverTests`,
  `DatabaseTransactionTests`, `DatabaseUnavailableTests` and `CommandTimeoutTests` passed on all
  four network backends, 123 tests each.

The release before, measured 2026-11-29 with its command timeout of 300 s: the stopped-server,
connection-limit and restart cells that read 503 above answered 500, and the paused-container
request on a pooled connection answered 500 after 330 s on PostgreSQL and 305 s on SQL Server. A
first form of the rule, which read the connection state at `OnError`, answered 503 for a missing
table, a missing column and a refused permission on the four network backends when measured the same
day.

The `Broken` connection, measured 2026-11-30 below HTTP on MySQL 8.4.13 and MariaDB 11.8.9: a
non-query command outside a transaction whose session the server ended left the connection `Broken`,
and the next command of the same client failed with `Cannot Open when State is Broken`, 2 of 2 on
each. With the close in `OnError` the connection is `Closed` and the next command succeeds, 2 of 2
on each. The same run gave the lines of the run before for every other ended-session case on the
four network backends and for the missing-table and unique-key cases on all five.

Read from the decompiled assemblies: SqlSugarCore 5.1.4.221 (`AdoProvider.IsAutoClose`,
`GetDataReaderAsync`, `MySqlProvider.GetCommandAsync`, `SqlSugarScope.CopyNew`) and MySqlConnector
2.6.2 (`SetState` raises `StateChange`; the transient error numbers are 1040, 1042, 1205, 1213 and
1614). Microsoft.Data.SqlClient 6.0.1 does not override `IsTransient`.

The wait on a frozen server, measured 2026-11-30 on the same PostgreSQL, SQL Server and MySQL
servers and drivers with `docker pause`, one run per combination. On PostgreSQL the request on a
pooled connection answered 503 after the command timeout plus twice the connect timeout of the
connection string: with `Timeout=15`, 38 s at a command timeout of 8, 50 s at 20 and 330 s at the
default of 300; with `Timeout=5`, 18 s and 30 s. `Cancellation Timeout=-1` gave the same 50 s. On
SQL Server it answered 500 after the command timeout plus 5 s, 13 s and 25 s, with
`Connect Timeout` at 15 and at 5 alike. A request on a new connection waited the connect timeout,
15 s or 5 s on PostgreSQL and SQL Server and 15 s on MySQL, where every request took that path.

The conditions of the PostgreSQL wait, measured 2026-12-01 on PostgreSQL 17.11 with Npgsql 10.0.4,
a command timeout of 8 and `Timeout=15` unless stated, two runs per case unless stated. With
`GSS Encryption Mode=Prefer` the request on a pooled connection answered 503 after 38 s, as without
the key; with `Disable` after 23 s, and after 25 s at a command timeout of 20 with `Timeout=5`.
After 40 s without a request the pool still held its connection and the wait was 38 s; with
`Connection Idle Lifetime=10` and `Connection Pruning Interval=5` the pool was empty and the wait
was 15 s, as it was after 330 s without a request on the defaults, one run. A started API that had
served no request held one connection, and its first request waited 38 s.

`GSS Encryption Mode` against `SSL Mode`, measured 2026-12-02 on the same versions with a command
timeout of 8 and `Timeout=15`, two runs per case, on a server with `ssl` off and on one with `ssl`
on and a self-signed certificate. The request on a pooled connection answered 503 after 23 s with
`GSS Encryption Mode=Disable`, with `SSL Mode=Disable` and with both, and after 38 s with neither
key, with `SSL Mode=Prefer` and with `SSL Mode=Require`. The server's `ssl` setting changed no
case: with `SSL Mode=Require` the connection used SSL and the wait was 38 s, and 23 s once
`GSS Encryption Mode=Disable` was added.

## Unknowns

- Oracle is not measured.
- A connection lost while rows are read from an open reader is not measured.
- Errors a driver marks transient without any connection problem are only partly measured.
  PostgreSQL's command timeout is; a MySQL lock wait timeout (1205) and PostgreSQL's
  `lock_timeout` are read from the driver and not run through the API.
- SQL Server reports a paused server on a pooled connection as error -2 of class 11, the shape of
  an ordinary command timeout, so that one request answers 500.
- Why the PostgreSQL wait on a pooled connection holds the connect timeout once with
  `GSS Encryption Mode=Disable` or `SSL Mode=Disable` and twice with neither is not measured.
- SqlClient fails new connection attempts at once for about five seconds after a failed one. That
  it is the pool blocking period is inferred from `Pool Blocking Period=NeverBlock` removing it.
- A rollback that fails on a connection that is still open replaces the exception that caused it;
  no case produced one.
- After a begin that could not open the connection, the tracker keeps its flags until the next
  command on that client starts.
- A fork that assigns `Aop.OnError`, `OnLogExecuting`, `OnLogExecuted` or a connection check hook on
  a built client replaces this registration on that inner client.
- A `CopyNew()` copy carries the hooks of the client it was copied from, bound to that client's
  tracker, so an async MySQL or MariaDB command of the copy that cannot open its connection is not
  recognised. `DbReadinessCheck`, the one caller, reads synchronously and catches every failure.

## Referenced from

- `src/Struo.Infrastructure/Persistence/DatabaseErrorAop.cs`
- `src/Struo.Infrastructure/Persistence/DatabaseUnavailable.cs`
- `AGENTS.md` ("Verification")
- `docs/ai/conventions.md`
