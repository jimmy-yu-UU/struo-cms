// src/Struo.Domain/Query/ConcurrencyConflictException.cs
namespace Struo.Domain.Query;

/// <summary>
/// Thrown when an optimistic-concurrency guard fails: the row was modified by someone else since the
/// caller read it (the update matched zero rows on <c>WHERE version = expected</c>). The API maps this
/// to HTTP 409 Conflict. Web-free by design.
/// </summary>
public sealed class ConcurrencyConflictException(string message) : Exception(message)
{
    /// <summary>The message of a version guard that matched no row.</summary>
    public const string StaleRecordMessage =
        "The record was modified by someone else since you loaded it. Reload and try again.";
}
