using System.Data;
using DbType = SqlSugar.DbType;
using System.Data.Common;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Domain.Query;
using Struo.Infrastructure.Identity;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Persistence;

/// <summary>Detection of a database that cannot serve a request, on the pure functions and on real SQLite.</summary>
public sealed class DatabaseUnavailableTests : IDisposable
{
    private readonly List<string> _files = [];

    private sealed class FakeDbException(bool transient) : DbException("fake")
    {
        public override bool IsTransient { get; } = transient;
    }

    public void Dispose()
    {
        foreach (var file in _files.Where(File.Exists))
        {
            try { File.Delete(file); }
            catch (IOException) { continue; }
        }
    }

    private static ISqlSugarClient Create(string connectionString) => SqlSugarClientFactory.Create(
        new DatabaseOptions { DbType = StruoDbType.Sqlite, ConnectionString = connectionString },
        new TestCurrentUserAccessor(null));

    private static string UnreachableConnectionString() =>
        "Data Source=" + Path.Combine(Path.GetTempPath(), "struo-no-such-dir-" + Guid.NewGuid().ToString("N"), "x.db");

    private string FileConnectionString()
    {
        var file = Path.Combine(Path.GetTempPath(), "struo-unavail-" + Guid.NewGuid().ToString("N") + ".db");
        _files.Add(file);
        return "Data Source=" + file;
    }

    [Fact]
    public void IsMatch_finds_the_exception_and_a_transient_DbException_along_the_chain()
    {
        var transient = new FakeDbException(transient: true);

        DatabaseUnavailable.IsMatch(new DatabaseUnavailableException("down", new InvalidOperationException())).Should().BeTrue();
        DatabaseUnavailable.IsMatch(transient).Should().BeTrue();
        DatabaseUnavailable.IsMatch(new InvalidOperationException("wrapped", transient)).Should().BeTrue();
        DatabaseUnavailable.IsMatch(new FakeDbException(transient: false)).Should().BeFalse();
        DatabaseUnavailable.IsMatch(new InvalidOperationException("plain")).Should().BeFalse();
    }

    [Theory]
    [InlineData(ConnectionState.Closed)]
    [InlineData(ConnectionState.Broken)]
    [InlineData(ConnectionState.Connecting)]
    public void A_connection_that_is_not_open_becomes_DatabaseUnavailableException(ConnectionState state)
    {
        var error = new SqlSugarException("connection lost");

        var result = DatabaseErrorAop.Translate(error, DbType.PostgreSQL, state, CancellationToken.None);

        result.Should().BeOfType<DatabaseUnavailableException>().Which.InnerException.Should().BeSameAs(error);
    }

    [Theory]
    [InlineData(ConnectionState.Open)]
    [InlineData(ConnectionState.Executing)]
    [InlineData(ConnectionState.Fetching)]
    public void A_usable_connection_leaves_the_error_alone(ConnectionState state)
    {
        DatabaseErrorAop.Translate(new SqlSugarException("bad sql"), DbType.PostgreSQL, state, null).Should().BeNull();
    }

    [Theory]
    [InlineData(DbType.PostgreSQL)]
    [InlineData(DbType.Sqlite)]
    public void A_cancelled_token_is_never_reported_as_unavailable(DbType dbType)
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        DatabaseErrorAop.Translate(new SqlSugarException("x"), dbType, ConnectionState.Closed, cts.Token).Should().BeNull();
    }

    [Fact]
    public void An_inner_OperationCanceledException_is_never_reported_as_unavailable()
    {
        var error = new InvalidOperationException("x", new OperationCanceledException());

        DatabaseErrorAop.Translate(error, DbType.PostgreSQL, ConnectionState.Closed, null).Should().BeNull();
    }

    [Fact]
    public void SqlServer_keeps_translating_cancellation_into_OperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        DatabaseErrorAop.Translate(new SqlSugarException("x"), DbType.SqlServer, ConnectionState.Closed, cts.Token)
            .Should().BeOfType<OperationCanceledException>();
    }

    [Fact]
    public async Task A_query_on_a_database_that_cannot_be_opened_throws_DatabaseUnavailableException()
    {
        var db = Create(UnreachableConnectionString());
        _ = db.Ado.CommandTimeOut;

        var thrown = await Assert.ThrowsAsync<DatabaseUnavailableException>(() => db.Queryable<Role>().ToListAsync());

        thrown.InnerException.Should().NotBeNull();
    }

    [Fact]
    public async Task A_transaction_on_a_database_that_cannot_be_opened_throws_DatabaseUnavailableException_and_leaves_no_transaction()
    {
        var db = Create(UnreachableConnectionString());
        _ = db.Ado.CommandTimeOut;
        var bodyRan = false;

        var act = () => new TransactionRunner(db).InTransactionAsync(() =>
        {
            bodyRan = true;
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<DatabaseUnavailableException>(act);
        bodyRan.Should().BeFalse();
        db.Ado.Transaction.Should().BeNull();
    }

    [Fact]
    public async Task A_commit_that_fails_on_a_lost_connection_throws_DatabaseUnavailableException_and_leaves_no_transaction()
    {
        var db = Create(FileConnectionString());
        _ = db.Ado.CommandTimeOut;
        db.CodeFirst.InitTables<Role>();

        var act = () => new TransactionRunner(db).InTransactionAsync(() =>
        {
            db.Ado.Connection.Close();
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<DatabaseUnavailableException>(act);
        db.Ado.Transaction.Should().BeNull();
    }

    [Fact]
    public async Task A_body_failure_on_a_lost_connection_is_not_hidden_by_the_rollback_failure()
    {
        var db = Create(FileConnectionString());
        _ = db.Ado.CommandTimeOut;
        db.CodeFirst.InitTables<Role>();

        var act = () => new TransactionRunner(db).InTransactionAsync(() =>
        {
            db.Ado.Connection.Close();
            throw new InvalidOperationException("body failed");
        });

        (await Assert.ThrowsAsync<InvalidOperationException>(act)).Message.Should().Be("body failed");
        db.Ado.Transaction.Should().BeNull();
    }

    [Fact]
    public async Task Ordinary_command_errors_on_an_open_connection_are_not_unavailable()
    {
        var db = Create(FileConnectionString());
        _ = db.Ado.CommandTimeOut;

        var missingTable = await Record.ExceptionAsync(() => db.Queryable<Role>().ToListAsync());
        missingTable.Should().NotBeNull().And.NotBeOfType<DatabaseUnavailableException>();
        DatabaseUnavailable.IsMatch(missingTable!).Should().BeFalse();

        db.CodeFirst.InitTables<Role>();
        var id = Guid.NewGuid();
        await db.Insertable(new Role { Id = id, Name = "first-" + id.ToString("N") }).ExecuteCommandAsync();
        var duplicate = await Record.ExceptionAsync(() =>
            db.Insertable(new Role { Id = id, Name = "second-" + id.ToString("N") }).ExecuteCommandAsync());

        duplicate.Should().NotBeNull().And.NotBeOfType<DatabaseUnavailableException>();
        UniqueViolation.IsMatch(duplicate!).Should().BeTrue();
        DatabaseUnavailable.IsMatch(duplicate!).Should().BeFalse();
    }
}
