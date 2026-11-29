using System.Data.Common;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;
using Struo.Domain.Query;

namespace Struo.Infrastructure.Persistence;

/// <summary>
/// Backend-neutral detection of a database that cannot serve a request right now. Two situations, told
/// apart where the information is: a connection that could not be opened is a
/// <see cref="DatabaseUnavailableException"/> thrown by <see cref="DatabaseErrorAop"/> or
/// <see cref="DatabaseTransaction"/>; a connection lost while a command ran reaches the caller as the
/// provider's own exception, recognised here along the <c>InnerException</c> chain (SqlSugar and callers
/// wrap exceptions): a <see cref="DbException"/> that reports itself transient, a <see cref="DbException"/>
/// caused by an <see cref="IOException"/> or <see cref="SocketException"/>, or a SQL Server error whose
/// severity class is 20 or above, the severity at which the server ends the connection. An exception whose
/// outermost type is <see cref="OperationCanceledException"/> never matches. Never reads message text.
/// A caller that also checks <see cref="DeadlockVictim"/> or <see cref="UniqueViolation"/> asks those first:
/// a deadlock victim is transient on some providers and is a conflict, not an outage.
/// Why: docs/ai/decisions/a-database-that-cannot-serve-answers-503.md
/// </summary>
public static class DatabaseUnavailable
{
    // SQL Server severity class from which the server terminates the connection.
    private const byte SqlServerConnectionTerminatingClass = 20;

    /// <summary>True when <paramref name="exception"/> or anything it wraps shows the database to be unavailable.</summary>
    public static bool IsMatch(Exception exception)
    {
        if (exception is OperationCanceledException) return false;
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (MatchesLink(current)) return true;
        }
        return false;
    }

    private static bool MatchesLink(Exception exception) => exception switch
    {
        DatabaseUnavailableException => true,
        SqlException { Class: >= SqlServerConnectionTerminatingClass } => true,
        DbException { IsTransient: true } => true,
        DbException db => IsCausedByTransportFailure(db),
        _ => false,
    };

    private static bool IsCausedByTransportFailure(Exception exception)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is IOException or SocketException) return true;
        }
        return false;
    }
}
