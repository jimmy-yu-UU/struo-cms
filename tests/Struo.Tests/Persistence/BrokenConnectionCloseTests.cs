using System.Data;
using System.Data.Common;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Infrastructure.Persistence;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Persistence;

/// <summary>A connection left Broken by a command outside a transaction is closed so the client's next command opens a new one.</summary>
public sealed class BrokenConnectionCloseTests
{
    private sealed class StatefulConnection(ConnectionState state, bool failOnClose = false) : DbConnection
    {
        public int CloseCalls { get; private set; }

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get; set; } = "";

        public override string Database => "fake";

        public override string DataSource => "fake";

        public override string ServerVersion => "0";

        public override ConnectionState State => state;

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

    [Fact]
    public void A_broken_connection_without_a_transaction_is_closed_once()
    {
        using var connection = new StatefulConnection(ConnectionState.Broken);

        DatabaseErrorAop.CloseBrokenConnection(connection, hasTransaction: false);

        connection.CloseCalls.Should().Be(1);
    }

    [Fact]
    public void A_broken_connection_inside_a_transaction_is_left_alone()
    {
        using var connection = new StatefulConnection(ConnectionState.Broken);

        DatabaseErrorAop.CloseBrokenConnection(connection, hasTransaction: true);

        connection.CloseCalls.Should().Be(0);
    }

    [Theory]
    [InlineData(ConnectionState.Open)]
    [InlineData(ConnectionState.Closed)]
    [InlineData(ConnectionState.Connecting)]
    public void A_connection_that_is_not_broken_is_left_alone(ConnectionState state)
    {
        using var connection = new StatefulConnection(state);

        DatabaseErrorAop.CloseBrokenConnection(connection, hasTransaction: false);

        connection.CloseCalls.Should().Be(0);
    }

    [Fact]
    public void A_close_that_throws_is_swallowed()
    {
        using var connection = new StatefulConnection(ConnectionState.Broken, failOnClose: true);

        var act = () => DatabaseErrorAop.CloseBrokenConnection(connection, hasTransaction: false);

        act.Should().NotThrow();
        connection.CloseCalls.Should().Be(1);
    }

    [Fact]
    public void The_registered_OnError_closes_a_broken_connection_and_lets_the_error_through_unchanged()
    {
        using var db = InnerClientPinned.To(SqlSugarClientFactory.Create(
            new DatabaseOptions { DbType = StruoDbType.Sqlite, ConnectionString = "Data Source=:memory:" },
            new TestCurrentUserAccessor(null)));
        using var broken = new StatefulConnection(ConnectionState.Broken);
        db.Ado.Connection = broken;

        var act = () => ((AdoProvider)db.Ado).ErrorEvent(new SqlSugarException("provider failure"));

        act.Should().NotThrow();
        broken.CloseCalls.Should().Be(1);
    }
}
