using System.Data;
using System.Data.Common;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Microsoft.Data.SqlClient;
using SqlSugar;
using Struo.Domain.Query;
using Struo.Infrastructure.Persistence;
using Xunit;
using DbType = SqlSugar.DbType;

namespace Struo.Tests.Persistence;

/// <summary>The pure decisions of unavailable-database detection: the exception matcher, the OnError rule and the open tracker.</summary>
public sealed class DatabaseUnavailableTests
{
    private sealed class FakeDbException(bool transient, Exception? inner = null) : DbException("fake", inner)
    {
        public override bool IsTransient { get; } = transient;
    }

    private sealed class FakeConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ConnectionString { get; set; } = "";

        public override string Database => "fake";

        public override string DataSource => "fake";

        public override string ServerVersion => "0";

        public override ConnectionState State => _state;

        public void Raise(ConnectionState next)
        {
            var original = _state;
            _state = next;
            OnStateChange(new StateChangeEventArgs(original, next));
        }

        public override void ChangeDatabase(string databaseName) { }

        public override void Close() => _state = ConnectionState.Closed;

        public override void Open() => _state = ConnectionState.Open;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }

    // SqlException has no public constructor; build one whose first error carries the severity class.
    private static SqlException SqlServerOfClass(byte errorClass)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var error = (SqlError)RuntimeHelpers.GetUninitializedObject(typeof(SqlError));
        typeof(SqlError).GetField("_errorClass", all)!.SetValue(error, errorClass);
        var errors = (SqlErrorCollection)RuntimeHelpers.GetUninitializedObject(typeof(SqlErrorCollection));
        typeof(SqlErrorCollection).GetField("_errors", all)!.SetValue(errors, new List<object> { error });
        var ex = (SqlException)RuntimeHelpers.GetUninitializedObject(typeof(SqlException));
        typeof(SqlException).GetField("_errors", all)!.SetValue(ex, errors);
        return ex;
    }

    [Fact]
    public void A_DatabaseUnavailableException_matches()
    {
        DatabaseUnavailable.IsMatch(new DatabaseUnavailableException("down", new InvalidOperationException())).Should().BeTrue();
    }

    [Fact]
    public void A_transient_DbException_matches()
    {
        DatabaseUnavailable.IsMatch(new FakeDbException(transient: true)).Should().BeTrue();
    }

    [Fact]
    public void A_DbException_caused_by_an_IOException_matches()
    {
        DatabaseUnavailable.IsMatch(new FakeDbException(false, new IOException("reset"))).Should().BeTrue();
    }

    [Fact]
    public void A_DbException_caused_by_a_SocketException_below_other_exceptions_matches()
    {
        var cause = new Exception("mid", new SocketException());

        DatabaseUnavailable.IsMatch(new FakeDbException(false, cause)).Should().BeTrue();
    }

    [Theory]
    [InlineData((byte)20, true)]
    [InlineData((byte)21, true)]
    [InlineData((byte)19, false)]
    [InlineData((byte)11, false)]
    public void A_SQL_Server_error_matches_from_severity_class_20(byte errorClass, bool expected)
    {
        DatabaseUnavailable.IsMatch(SqlServerOfClass(errorClass)).Should().Be(expected);
    }

    [Fact]
    public void A_match_is_found_below_a_wrapping_exception()
    {
        var wrapped = new InvalidOperationException("outer", new Exception("mid", new FakeDbException(transient: true)));

        DatabaseUnavailable.IsMatch(wrapped).Should().BeTrue();
    }

    [Fact]
    public void A_DbException_that_is_not_transient_and_has_no_transport_cause_does_not_match()
    {
        DatabaseUnavailable.IsMatch(new FakeDbException(transient: false)).Should().BeFalse();
        DatabaseUnavailable.IsMatch(new FakeDbException(false, new InvalidOperationException("other"))).Should().BeFalse();
    }

    [Fact]
    public void An_IOException_that_is_not_below_a_DbException_does_not_match()
    {
        DatabaseUnavailable.IsMatch(new IOException("disk")).Should().BeFalse();
        DatabaseUnavailable.IsMatch(new InvalidOperationException("wrapped", new IOException("disk"))).Should().BeFalse();
    }

    [Fact]
    public void An_ordinary_exception_does_not_match()
    {
        DatabaseUnavailable.IsMatch(new InvalidOperationException("plain")).Should().BeFalse();
    }

    [Fact]
    public void An_outermost_OperationCanceledException_never_matches()
    {
        var cancelled = new OperationCanceledException("cancelled", new FakeDbException(transient: true));

        DatabaseUnavailable.IsMatch(cancelled).Should().BeFalse();
    }

    [Fact]
    public void A_command_that_tried_to_open_without_success_becomes_DatabaseUnavailableException()
    {
        var error = new SqlSugarException("connection lost");

        var result = DatabaseErrorAop.Translate(error, DbType.PostgreSQL, openFailed: true, CancellationToken.None);

        result.Should().BeOfType<DatabaseUnavailableException>().Which.InnerException.Should().BeSameAs(error);
    }

    [Fact]
    public void Any_other_error_is_left_alone()
    {
        DatabaseErrorAop.Translate(new SqlSugarException("bad sql"), DbType.PostgreSQL, openFailed: false, null).Should().BeNull();
    }

    [Theory]
    [InlineData(DbType.PostgreSQL, true)]
    [InlineData(DbType.PostgreSQL, false)]
    [InlineData(DbType.Sqlite, true)]
    [InlineData(DbType.Sqlite, false)]
    [InlineData(DbType.MySql, true)]
    public void A_cancelled_token_is_never_reported_as_unavailable(DbType dbType, bool openFailed)
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        DatabaseErrorAop.Translate(new SqlSugarException("x"), dbType, openFailed, cts.Token).Should().BeNull();
    }

    [Fact]
    public void An_inner_OperationCanceledException_is_never_reported_as_unavailable()
    {
        var error = new InvalidOperationException("x", new OperationCanceledException());

        DatabaseErrorAop.Translate(error, DbType.PostgreSQL, openFailed: true, null).Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SqlServer_keeps_translating_cancellation_into_OperationCanceledException(bool openFailed)
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        DatabaseErrorAop.Translate(new SqlSugarException("x"), DbType.SqlServer, openFailed, cts.Token)
            .Should().BeOfType<OperationCanceledException>();
    }

    [Fact]
    public void SqlServer_without_a_cancellation_follows_the_open_flag()
    {
        DatabaseErrorAop.Translate(new SqlSugarException("x"), DbType.SqlServer, openFailed: true, null)
            .Should().BeOfType<DatabaseUnavailableException>();
        DatabaseErrorAop.Translate(new SqlSugarException("x"), DbType.SqlServer, openFailed: false, null).Should().BeNull();
    }

    [Fact]
    public void A_command_with_no_open_attempt_did_not_fail_to_open()
    {
        var tracker = new ConnectionOpenTracker();

        tracker.CommandStarting(null);

        tracker.TakeOpenFailed().Should().BeFalse();
    }

    [Fact]
    public void An_open_that_started_and_did_not_succeed_failed()
    {
        var tracker = new ConnectionOpenTracker();
        tracker.CommandStarting(null);

        tracker.OpenStarting(null);

        tracker.TakeOpenFailed().Should().BeTrue();
    }

    [Fact]
    public void An_open_that_succeeded_did_not_fail()
    {
        var tracker = new ConnectionOpenTracker();
        tracker.CommandStarting(null);
        tracker.OpenStarting(null);

        tracker.OpenSucceeded();

        tracker.TakeOpenFailed().Should().BeFalse();
    }

    [Fact]
    public void Taking_the_result_clears_it()
    {
        var tracker = new ConnectionOpenTracker();
        tracker.OpenStarting(null);
        tracker.TakeOpenFailed().Should().BeTrue();

        tracker.TakeOpenFailed().Should().BeFalse();
    }

    [Fact]
    public void A_new_command_and_a_finished_command_start_clear()
    {
        var tracker = new ConnectionOpenTracker();
        tracker.OpenStarting(null);
        tracker.CommandStarting(null);
        tracker.TakeOpenFailed().Should().BeFalse();

        tracker.OpenStarting(null);
        tracker.CommandFinished();

        tracker.TakeOpenFailed().Should().BeFalse();
    }

    [Fact]
    public void A_connecting_state_change_without_a_following_open_is_a_failed_open()
    {
        var tracker = new ConnectionOpenTracker();
        using var connection = new FakeConnection();
        tracker.CommandStarting(connection);

        connection.Raise(ConnectionState.Connecting);
        connection.Raise(ConnectionState.Closed);

        tracker.TakeOpenFailed().Should().BeTrue();
    }

    [Fact]
    public void An_open_state_change_is_a_successful_open_and_a_later_close_does_not_undo_it()
    {
        var tracker = new ConnectionOpenTracker();
        using var connection = new FakeConnection();
        tracker.CommandStarting(connection);

        connection.Raise(ConnectionState.Connecting);
        connection.Raise(ConnectionState.Open);
        connection.Raise(ConnectionState.Closed);

        tracker.TakeOpenFailed().Should().BeFalse();
    }

    [Fact]
    public void Other_state_changes_are_not_an_open_attempt()
    {
        var tracker = new ConnectionOpenTracker();
        using var connection = new FakeConnection();
        tracker.CommandStarting(connection);

        connection.Raise(ConnectionState.Executing);
        connection.Raise(ConnectionState.Fetching);
        connection.Raise(ConnectionState.Broken);

        tracker.TakeOpenFailed().Should().BeFalse();
    }

    [Fact]
    public void The_tracker_follows_the_current_connection_and_lets_go_of_the_replaced_one()
    {
        var tracker = new ConnectionOpenTracker();
        using var first = new FakeConnection();
        using var second = new FakeConnection();
        tracker.CommandStarting(first);
        tracker.CommandStarting(first);
        tracker.CommandStarting(second);

        first.Raise(ConnectionState.Connecting);
        tracker.TakeOpenFailed().Should().BeFalse();

        second.Raise(ConnectionState.Connecting);
        tracker.TakeOpenFailed().Should().BeTrue();
    }
}
