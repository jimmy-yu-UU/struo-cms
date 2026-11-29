namespace Struo.Domain.Query;

/// <summary>
/// Thrown when the database cannot serve a request right now: a command or transaction could not get its
/// connection, or a commit found the connection gone. A connection lost while a command ran is recognised from
/// the provider's own exception by <c>DatabaseUnavailable.IsMatch</c> in the infrastructure layer. Mapped to
/// <c>DATABASE_UNAVAILABLE</c> / 503 with a FIXED client-facing message and a <c>Retry-After</c> header; this exception's own message and its inner
/// exception are logged server-side and never sent to the client, so they may name hosts or endpoints.
/// </summary>
public sealed class DatabaseUnavailableException : Exception
{
    /// <summary>Creates the exception with the failure that showed the database to be unavailable.</summary>
    public DatabaseUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}
