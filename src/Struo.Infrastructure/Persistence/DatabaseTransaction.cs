using System.Data;
using SqlSugar;
using Struo.Domain.Query;

namespace Struo.Infrastructure.Persistence;

/// <summary>
/// Begin, commit and rollback of an Ado transaction. SqlSugar opens the connection for a transaction
/// outside the catch that runs <c>Aop.OnError</c>, so begin and commit decide for themselves: a begin or
/// commit that fails on a connection that is not open throws <see cref="DatabaseUnavailableException"/>
/// (a begin has no step before the open that could fail; a commit has no connection-closing reader
/// behind it, so the connection state is reliable there, unlike at <see cref="DatabaseErrorAop"/>).
/// The transaction methods take no token (SqlSugar 5.1.4.221); <c>ct</c> only keeps a cancelled request
/// from being reported as unavailable.
/// A rollback leaves no transaction on the client however it ends.
/// </summary>
internal static class DatabaseTransaction
{
    public static async Task BeginAsync(ISqlSugarClient db, CancellationToken ct)
    {
        try
        {
            await db.Ado.BeginTranAsync();
        }
        catch (Exception error) when (IsUnavailable(db, error, ct))
        {
            throw DatabaseErrorAop.Wrap(error, DatabaseErrorAop.OpenFailedMessage);
        }
    }

    public static async Task CommitAsync(ISqlSugarClient db, CancellationToken ct)
    {
        try
        {
            await db.Ado.CommitTranAsync();
        }
        catch (Exception error) when (IsUnavailable(db, error, ct))
        {
            throw DatabaseErrorAop.Wrap(error, DatabaseErrorAop.ConnectionLostMessage);
        }
    }

    /// <summary>
    /// Rolls back after a failure. A rollback that fails on a connection that is not open is dropped, so
    /// the failure that caused it reaches the caller; one that fails on an open connection propagates.
    /// Either way the client is left without a transaction, and without a broken connection.
    /// </summary>
    public static async Task RollbackAsync(ISqlSugarClient db)
    {
        try
        {
            await db.Ado.RollbackTranAsync();
        }
        catch (Exception) when (!IsOpen(db))
        {
            // The transaction went down with the connection; the failure that caused the rollback is the one to report.
        }
        finally
        {
            ReleaseTransaction(db);
        }
    }

    // Ado.Close() clears a transaction that is still attached and closes an open connection. A connection
    // left Broken stays Broken through it, so the ADO.NET Close() runs as well; the next command then
    // opens a fresh one.
    internal static void ReleaseTransaction(ISqlSugarClient db)
    {
        try
        {
            if (db.Ado.Transaction is not null) db.Ado.Close();
            if (db.Ado.Connection.State == ConnectionState.Broken) db.Ado.Connection.Close();
        }
        catch (Exception)
        {
            // Cleanup is best effort: a failure here must not replace the exception being propagated.
        }
    }

    private static bool IsUnavailable(ISqlSugarClient db, Exception error, CancellationToken ct) =>
        DatabaseErrorAop.IsUnavailable(error, !IsOpen(db), ct);

    private static bool IsOpen(ISqlSugarClient db) =>
        db.Ado.Connection.State is not (ConnectionState.Closed or ConnectionState.Broken or ConnectionState.Connecting);
}
