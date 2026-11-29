using System.Diagnostics;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Domain.Query;
using Struo.Infrastructure.Identity;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Tests.Support;
using Xunit;
using Xunit.Abstractions;

namespace Struo.Tests.Persistence;

/// <summary>
/// A database whose address refuses connections, on every driver and without a database server: a command
/// that never got a connection is DatabaseUnavailableException, a command that failed before it asked for
/// one is not. Each driver reports the failed open its own way (an event on the connection object, or a
/// connection check around the open), so every driver runs every case.
/// </summary>
public sealed class DatabaseUnavailableDriverTests(ITestOutputHelper output)
{
    public static TheoryData<StruoDbType> Drivers => new()
    {
        StruoDbType.PostgreSQL,
        StruoDbType.MySql,
        StruoDbType.SqlServer,
        StruoDbType.Sqlite,
    };

    private static string UnreachableConnectionString(StruoDbType dbType) => dbType switch
    {
        StruoDbType.PostgreSQL => "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=3",
        StruoDbType.MySql => "Server=127.0.0.1;Port=1;Database=x;Uid=x;Pwd=x;Connection Timeout=3",
        StruoDbType.SqlServer => "Server=127.0.0.1,1;Database=x;User Id=x;Password=x;TrustServerCertificate=true;Connect Timeout=3",
        StruoDbType.Sqlite => "Data Source=" + Path.Combine(Path.GetTempPath(), "struo-no-such-dir-" + Guid.NewGuid().ToString("N"), "x.db"),
        _ => throw new ArgumentOutOfRangeException(nameof(dbType), dbType, null),
    };

    private static ISqlSugarClient Unreachable(StruoDbType dbType)
    {
        var db = SqlSugarClientFactory.Create(
            new DatabaseOptions { DbType = dbType, ConnectionString = UnreachableConnectionString(dbType) },
            new TestCurrentUserAccessor(null));
        return InnerClientPinned.To(db);
    }

    private async Task<T> TimedAsync<T>(StruoDbType dbType, string what, Func<Task<T>> act)
    {
        var watch = Stopwatch.StartNew();
        try { return await act(); }
        finally { output.WriteLine($"{dbType} {what}: {watch.ElapsedMilliseconds} ms"); }
    }

    private static Role NewRole() => new() { Id = Guid.NewGuid(), Name = "r-" + Guid.NewGuid().ToString("N") };

    [Theory]
    [MemberData(nameof(Drivers))]
    public async Task A_reader_command_on_an_unreachable_database_throws_DatabaseUnavailableException(StruoDbType dbType)
    {
        using var db = Unreachable(dbType);

        var thrown = await TimedAsync(dbType, "reader", () =>
            Assert.ThrowsAsync<DatabaseUnavailableException>(() => db.Queryable<Role>().ToListAsync()));

        thrown.InnerException.Should().NotBeNull();
        DatabaseUnavailable.IsMatch(thrown).Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Drivers))]
    public async Task A_non_query_command_on_an_unreachable_database_throws_DatabaseUnavailableException(StruoDbType dbType)
    {
        using var db = Unreachable(dbType);

        await TimedAsync(dbType, "insert", () =>
            Assert.ThrowsAsync<DatabaseUnavailableException>(() => db.Insertable(NewRole()).ExecuteCommandAsync()));
    }

    [Theory]
    [MemberData(nameof(Drivers))]
    public async Task A_count_on_an_unreachable_database_throws_DatabaseUnavailableException(StruoDbType dbType)
    {
        using var db = Unreachable(dbType);

        await TimedAsync(dbType, "count", () =>
            Assert.ThrowsAsync<DatabaseUnavailableException>(() => db.Queryable<Role>().CountAsync()));
    }

    [Theory]
    [MemberData(nameof(Drivers))]
    public async Task A_transaction_on_an_unreachable_database_throws_DatabaseUnavailableException_and_leaves_no_transaction(StruoDbType dbType)
    {
        using var db = Unreachable(dbType);
        var bodyRan = false;

        var act = () => new TransactionRunner(db).InTransactionAsync(() =>
        {
            bodyRan = true;
            return Task.CompletedTask;
        });

        await TimedAsync(dbType, "transaction", () => Assert.ThrowsAsync<DatabaseUnavailableException>(act));
        bodyRan.Should().BeFalse();
        db.Ado.Transaction.Should().BeNull();
    }

    [Fact]
    public async Task A_copy_of_the_client_runs_the_hooks_of_the_inner_client_it_was_copied_from()
    {
        using var db = Unreachable(StruoDbType.Sqlite);
        using var copy = db.CopyNew();

        copy.CurrentConnectionConfig.AopEvents.DataExecuting.Should().NotBeNull();
        await Assert.ThrowsAsync<DatabaseUnavailableException>(() => copy.Queryable<Role>().ToListAsync());
    }

    [Theory]
    [MemberData(nameof(Drivers))]
    public async Task A_command_that_fails_before_it_asks_for_a_connection_is_not_unavailable(StruoDbType dbType)
    {
        using var db = Unreachable(dbType);
        db.Aop.OnExecutingChangeSql = (_, _) => throw new InvalidOperationException("before the connection");

        var thrown = await Record.ExceptionAsync(() => db.Queryable<Role>().ToListAsync());

        thrown.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("before the connection");
        DatabaseUnavailable.IsMatch(thrown!).Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(Drivers))]
    public async Task A_failed_open_does_not_make_the_next_command_that_fails_before_its_open_unavailable(StruoDbType dbType)
    {
        using var db = Unreachable(dbType);
        await Assert.ThrowsAsync<DatabaseUnavailableException>(() => db.Queryable<Role>().ToListAsync());
        db.Aop.OnExecutingChangeSql = (_, _) => throw new InvalidOperationException("before the connection");

        var thrown = await Record.ExceptionAsync(() => db.Queryable<Role>().ToListAsync());

        thrown.Should().BeOfType<InvalidOperationException>();
        DatabaseUnavailable.IsMatch(thrown!).Should().BeFalse();
    }
}
