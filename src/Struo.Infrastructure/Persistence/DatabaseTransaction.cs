using System.Data;
using SqlSugar;
using Struo.Domain.Query;

namespace Struo.Infrastructure.Persistence;

/// <summary>
/// Begin, commit and rollback of an Ado transaction. SqlSugar opens the connection for a transaction
/// outside the catch that runs <c>Aop.OnError</c>, so these methods apply the same decision as
/// <see cref="DatabaseErrorAop"/>: a begin or commit that fails on a connection that is not open
/// throws <see cref="DatabaseUnavailableException"/>. The transaction methods take no token
/// (SqlSugar 5.1.4.221); <c>ct</c> only keeps a cancelled request from being reported as unavailable.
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
            throw DatabaseErrorAop.Wrap(error);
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
            throw DatabaseErrorAop.Wrap(error);
        }
    }

    /// <summary>
    /// Rolls back after a failure. A rollback that fails on a connection that is not open is dropped, so
    /// the failure that caused it reaches the caller; one that fails on an open connection propagates.
    /// Either way no transaction stays attached to the client.
    /// </summary>
    public static async Task RollbackAsync(ISqlSugarClient db)
    {
        try
        {
            await db.Ado.RollbackTranAsync();
        }
        catch (Exception) when (!IsOpen(db))
        {
            db.Ado.Transaction = null;
        }
    }

    private static bool IsUnavailable(ISqlSugarClient db, Exception error, CancellationToken ct) =>
        DatabaseErrorAop.IsUnavailable(error, db.Ado.Connection.State, ct);

    private static bool IsOpen(ISqlSugarClient db) =>
        db.Ado.Connection.State is not (ConnectionState.Closed or ConnectionState.Broken or ConnectionState.Connecting);
}
