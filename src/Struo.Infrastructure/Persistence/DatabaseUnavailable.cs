using System.Data.Common;
using Struo.Domain.Query;

namespace Struo.Infrastructure.Persistence;

/// <summary>
/// Backend-neutral detection of a database that cannot serve a request right now: a
/// <see cref="DatabaseUnavailableException"/> (thrown when a connection could not be opened or was lost)
/// or a provider exception that reports itself transient. Never reads message text or provider error
/// codes, and walks the <c>InnerException</c> chain because SqlSugar and callers wrap exceptions.
/// A caller that also checks <see cref="DeadlockVictim"/> or <see cref="UniqueViolation"/> asks those first:
/// a deadlock victim is transient on some providers and is a conflict, not an outage.
/// </summary>
public static class DatabaseUnavailable
{
    /// <summary>True when <paramref name="exception"/> or anything it wraps shows the database to be unavailable.</summary>
    public static bool IsMatch(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DatabaseUnavailableException or DbException { IsTransient: true }) return true;
        }
        return false;
    }
}
