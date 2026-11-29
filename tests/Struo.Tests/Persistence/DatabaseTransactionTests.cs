using System.Data;
using System.Data.Common;
using System.Reflection;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Domain.Query;
using Struo.Infrastructure.Identity;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Infrastructure.Settings;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Persistence;

/// <summary>Begin, commit and rollback of a transaction on SQLite, where the connection can be closed from the test.</summary>
public sealed class DatabaseTransactionTests : IDisposable
{
    private readonly List<string> _files = [];

    private sealed class RecordingConnection(bool failOnClose) : DbConnection
    {
        public int CloseCalls { get; private set; }

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get; set; } = "";

        public override string Database => "fake";

        public override string DataSource => "fake";

        public override string ServerVersion => "0";

        public override ConnectionState State => ConnectionState.Broken;

        public override void ChangeDatabase(string databaseName) { }

        public override void Close()
        {
            CloseCalls++;
            if (failOnClose) throw new InvalidOperationException("close failed");
        }

        public override void Open() { }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }

    public void Dispose()
    {
        foreach (var file in _files.Where(File.Exists))
        {
            try { File.Delete(file); }
            catch (IOException) { continue; }
        }
    }

    private ISqlSugarClient CreateWithRoleTable()
    {
        var file = Path.Combine(Path.GetTempPath(), "struo-tran-" + Guid.NewGuid().ToString("N") + ".db");
        _files.Add(file);
        var db = InnerClientPinned.To(SqlSugarClientFactory.Create(
            new DatabaseOptions { DbType = StruoDbType.Sqlite, ConnectionString = "Data Source=" + file },
            new TestCurrentUserAccessor(null)));
        db.CodeFirst.InitTables<Role>();
        return db;
    }

    private static async Task AssertClientStillWorksAsync(ISqlSugarClient db)
    {
        db.Ado.Transaction.Should().BeNull();
        (await db.Queryable<Role>().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_commit_that_fails_on_a_lost_connection_throws_DatabaseUnavailableException_and_leaves_no_transaction()
    {
        using var db = CreateWithRoleTable();

        var act = () => new TransactionRunner(db).InTransactionAsync(() =>
        {
            db.Ado.Connection.Close();
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<DatabaseUnavailableException>(act);
        await AssertClientStillWorksAsync(db);
    }

    [Fact]
    public async Task A_body_failure_on_a_lost_connection_is_not_hidden_by_the_rollback_failure()
    {
        using var db = CreateWithRoleTable();

        var act = () => new TransactionRunner(db).InTransactionAsync(() =>
        {
            db.Ado.Connection.Close();
            throw new InvalidOperationException("body failed");
        });

        (await Assert.ThrowsAsync<InvalidOperationException>(act)).Message.Should().Be("body failed");
        await AssertClientStillWorksAsync(db);
    }

    [Fact]
    public async Task A_rollback_that_fails_on_an_open_connection_propagates_and_leaves_no_transaction()
    {
        using var db = CreateWithRoleTable();
        await DatabaseTransaction.BeginAsync(db, CancellationToken.None);
        db.Ado.Transaction.Commit();

        var thrown = await Record.ExceptionAsync(() => DatabaseTransaction.RollbackAsync(db));

        thrown.Should().NotBeNull();
        db.Ado.Transaction.Should().BeNull();
        await AssertClientStillWorksAsync(db);
    }

    [Fact]
    public async Task A_rollback_that_fails_on_a_closed_connection_is_dropped_and_leaves_no_transaction()
    {
        using var db = CreateWithRoleTable();
        await DatabaseTransaction.BeginAsync(db, CancellationToken.None);
        db.Ado.Connection.Close();

        await DatabaseTransaction.RollbackAsync(db);

        await AssertClientStillWorksAsync(db);
    }

    [Fact]
    public async Task A_rollback_that_succeeds_leaves_no_transaction()
    {
        using var db = CreateWithRoleTable();
        await DatabaseTransaction.BeginAsync(db, CancellationToken.None);

        await DatabaseTransaction.RollbackAsync(db);

        await AssertClientStillWorksAsync(db);
    }

    [Fact]
    public async Task A_commit_failure_inside_the_site_settings_upsert_leaves_no_transaction()
    {
        using var db = CreateWithRoleTable();
        db.CodeFirst.InitTables<SiteSettings>();
        db.Aop.OnLogExecuted = (sql, _) =>
        {
            if (sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)) db.Ado.Connection.Close();
        };

        var act = () => new SqlSugarSiteSettingsStore(db).UpsertAsync("Acme", null, null);

        await Assert.ThrowsAsync<DatabaseUnavailableException>(act);
        await AssertClientStillWorksAsync(db);
    }

    [Fact]
    public async Task Hooks_set_on_the_connection_config_before_the_inner_client_exists_keep_running()
    {
        var file = Path.Combine(Path.GetTempPath(), "struo-hooks-" + Guid.NewGuid().ToString("N") + ".db");
        _files.Add(file);
        using var scope = SqlSugarClientFactory.Create(
            new DatabaseOptions { DbType = StruoDbType.Sqlite, ConnectionString = "Data Source=" + file },
            new TestCurrentUserAccessor(null));
        var configs = (List<ConnectionConfig>)typeof(SqlSugarScope)
            .GetField("_configs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(scope)!;
        var statements = 0;
        var checking = 0;
        var checkedOpen = 0;
        var executed = 0;
        foreach (var config in configs)
        {
            config.AopEvents ??= new AopEvents();
            config.AopEvents.OnLogExecuting = (_, _) => statements++;
            config.AopEvents.CheckConnectionExecuting = _ => checking++;
            config.AopEvents.CheckConnectionExecuted = (_, _) => checkedOpen++;
            config.AopEvents.OnLogExecuted = (_, _) => executed++;
        }
        InnerClientPinned.To(scope);
        scope.CodeFirst.InitTables<Role>();

        await scope.Queryable<Role>().CountAsync();

        statements.Should().BeGreaterThan(0);
        checking.Should().BeGreaterThan(0);
        checkedOpen.Should().BeGreaterThan(0);
        executed.Should().BeGreaterThan(0);
    }

    [Fact]
    public void A_broken_connection_is_closed_when_the_transaction_is_released()
    {
        using var db = CreateWithRoleTable();
        using var broken = new RecordingConnection(failOnClose: false);
        db.Ado.Connection = broken;

        DatabaseTransaction.ReleaseTransaction(db);

        broken.CloseCalls.Should().Be(1);
    }

    [Fact]
    public void A_failure_while_releasing_the_transaction_does_not_escape()
    {
        using var db = CreateWithRoleTable();
        using var broken = new RecordingConnection(failOnClose: true);
        db.Ado.Connection = broken;

        var thrown = Record.Exception(() => DatabaseTransaction.ReleaseTransaction(db));

        thrown.Should().BeNull();
        broken.CloseCalls.Should().Be(1);
    }
}
