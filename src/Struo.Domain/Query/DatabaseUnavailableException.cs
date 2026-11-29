namespace Struo.Domain.Query;

/// <summary>
/// Thrown when the database cannot serve a request right now: its connection could not be opened, or
/// the connection was lost while a command ran. Mapped to <c>DATABASE_UNAVAILABLE</c> / 503 with a FIXED
/// client-facing message and a <c>Retry-After</c> header; this exception's own message and its inner
/// exception are logged server-side and never sent to the client, so they may name hosts or endpoints.
/// </summary>
public sealed class DatabaseUnavailableException : Exception
{
    /// <summary>Creates the exception with the failure that showed the database to be unavailable.</summary>
    public DatabaseUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}
