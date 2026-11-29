using System.Data;
using DbType = SqlSugar.DbType;
using SqlSugar;
using Struo.Domain.Query;

namespace Struo.Infrastructure.Persistence;

/// <summary>
/// The Aop registration of every client <see cref="SqlSugarClientFactory"/> builds that finds a command
/// which never got its connection. A <see cref="ConnectionOpenTracker"/> per inner client records whether
/// the running command tried to open its connection and whether that open succeeded; <c>Aop.OnError</c>
/// rethrows a command that tried and did not succeed as <see cref="DatabaseUnavailableException"/>, and
/// leaves every other error to reach the caller unchanged. A cancelled request is never reported as
/// unavailable, and on SQL Server it becomes <see cref="OperationCanceledException"/> (see
/// <see cref="CancellationAop"/>).
/// That decision never reads the connection state at <c>OnError</c> time: outside a transaction SqlSugar
/// runs readers with <c>CommandBehavior.CloseConnection</c>, so PostgreSQL, MySQL, MariaDB and SQL Server
/// close the connection themselves when such a command fails, and a missing table would look like an
/// outage. A connection lost while a command runs reaches the caller as a provider exception that
/// <see cref="DatabaseUnavailable"/> recognises. A command outside a transaction that leaves its connection
/// Broken (MySQL and MariaDB do this when the server drops the session) has that connection closed in
/// <c>OnError</c>, so the client's next command opens a new one. Never reads message text or provider error codes.
/// Assigning <c>OnError</c>, <c>OnLogExecuting</c>, <c>OnLogExecuted</c> or a connection check hook on a
/// built client replaces this registration on that inner client.
/// Why: docs/ai/decisions/a-database-that-cannot-serve-answers-503.md
/// </summary>
internal static class DatabaseErrorAop
{
    internal const string OpenFailedMessage = "The database connection could not be opened";
    internal const string ConnectionLostMessage = "The database connection was lost";

    public static void Register(ISqlSugarClient client)
    {
        var dbType = client.CurrentConnectionConfig.DbType;
        var tracker = new ConnectionOpenTracker();

        // A hook placed on the connection config before the client is built (a statement logger, say) stays
        // in place: each hook below calls the one it found first.
        var events = client.CurrentConnectionConfig.AopEvents ??= new AopEvents();
        var loggingStatement = events.OnLogExecuting;
        var checkingConnection = events.CheckConnectionExecuting;
        var checkedConnection = events.CheckConnectionExecuted;
        var loggedStatement = events.OnLogExecuted;

        client.Aop.OnLogExecuting = (sql, parameters) =>
        {
            tracker.CommandStarting(client.Ado.Connection);
            loggingStatement?.Invoke(sql, parameters);
        };
        client.Aop.CheckConnectionExecuting = connection =>
        {
            tracker.OpenStarting(connection);
            checkingConnection?.Invoke(connection);
        };
        client.Aop.CheckConnectionExecuted = (connection, elapsed) =>
        {
            tracker.OpenSucceeded();
            checkedConnection?.Invoke(connection, elapsed);
        };
        client.Aop.OnLogExecuted = (sql, parameters) =>
        {
            tracker.CommandFinished();
            loggedStatement?.Invoke(sql, parameters);
        };

        // OnError runs inside the catch of the Ado command that failed; throwing here replaces the rethrow.
        client.Aop.OnError = error =>
        {
            CloseBrokenConnection(client.Ado.Connection, client.Ado.Transaction is not null);
            if (Translate(error, dbType, tracker.TakeOpenFailed(), client.Ado.CancellationToken) is { } replacement)
                throw replacement;
        };
    }

    // Closes a Broken connection that no transaction holds, so the client's next command opens a new one
    // (MySQL and MariaDB leave the connection Broken when the server drops the session mid-command). A
    // transaction's connection is released by DatabaseTransaction after the rollback.
    internal static void CloseBrokenConnection(IDbConnection connection, bool hasTransaction)
    {
        if (hasTransaction) return;
        try
        {
            if (connection.State == ConnectionState.Broken) connection.Close();
        }
        catch (Exception)
        {
            // Cleanup is best effort: a failure here must not replace the error being reported.
        }
    }

    // The exception to throw in place of `error`, or null when the error is an ordinary failure.
    internal static Exception? Translate(Exception error, DbType dbType, bool openFailed, CancellationToken? token)
    {
        if (dbType == DbType.SqlServer && CancellationAop.Translate(error, token) is { } cancelled) return cancelled;
        return IsUnavailable(error, openFailed, token) ? Wrap(error, OpenFailedMessage) : null;
    }

    // True when the command tried to open its connection without success and the failure is not a cancellation.
    internal static bool IsUnavailable(Exception error, bool openFailed, CancellationToken? token) =>
        openFailed && !CancellationAop.IsCancellation(error, token);

    internal static DatabaseUnavailableException Wrap(Exception error, string description) =>
        new(description + ": " + error.Message, error);
}
