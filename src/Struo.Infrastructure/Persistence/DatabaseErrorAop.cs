using System.Data;
using DbType = SqlSugar.DbType;
using SqlSugar;
using Struo.Domain.Query;

namespace Struo.Infrastructure.Persistence;

/// <summary>
/// The one <c>Aop.OnError</c> registration of every client <see cref="SqlSugarClientFactory"/> builds. A
/// failed command whose connection is not open (it could not be opened, or it was lost) is rethrown as
/// <see cref="DatabaseUnavailableException"/>; an ordinary command error leaves the connection open and
/// is rethrown unchanged. A cancelled request is never reported as unavailable, and on SQL Server it
/// becomes <see cref="OperationCanceledException"/> (see <see cref="CancellationAop"/>). The decision
/// reads the connection state, never message text or provider error codes.
/// </summary>
internal static class DatabaseErrorAop
{
    public static void Register(ISqlSugarClient client)
    {
        var dbType = client.CurrentConnectionConfig.DbType;

        // OnError runs inside the catch of every Ado command, before SqlSugar closes the connection;
        // throwing here replaces the rethrow.
        client.Aop.OnError = error =>
        {
            if (Translate(error, dbType, client.Ado.Connection.State, client.Ado.CancellationToken) is { } replacement)
                throw replacement;
        };
    }

    // The exception to throw in place of `error`, or null when the error is an ordinary failure.
    internal static Exception? Translate(Exception error, DbType dbType, ConnectionState state, CancellationToken? token)
    {
        if (dbType == DbType.SqlServer && CancellationAop.Translate(error, token) is { } cancelled) return cancelled;
        return IsUnavailable(error, state, token) ? Wrap(error) : null;
    }

    // True when the connection is not usable and the failure is not a cancellation.
    internal static bool IsUnavailable(Exception error, ConnectionState state, CancellationToken? token) =>
        state is ConnectionState.Closed or ConnectionState.Broken or ConnectionState.Connecting
        && !CancellationAop.IsCancellation(error, token);

    internal static DatabaseUnavailableException Wrap(Exception error) =>
        new("The database connection could not be opened or was lost: " + error.Message, error);
}
