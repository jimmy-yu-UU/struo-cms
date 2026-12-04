namespace Struo.Application.Localization;

/// <summary>
/// Invariants of the <c>language</c> collection, checked by <c>LanguageWriteInterceptor</c> inside the write
/// transaction after a create, update, revert or purge of a language row: codes unique (case-insensitive), at
/// least one enabled row, exactly one enabled row marked default. A duplicate code throws
/// <see cref="Struo.Domain.Query.ConflictException"/> (409); any other violation throws
/// <see cref="Struo.Domain.Query.QueryException"/> (400). Either way the transaction rolls back.
/// </summary>
public interface ILanguageCollectionRules
{
    Task EnsureInvariantsAsync(CancellationToken ct = default);

    /// <summary>
    /// Runs first inside the write transaction, before the row is written and the invariants are checked:
    /// locks every language row until the transaction ends, so concurrent language writes run one after the
    /// other and the later one reads the earlier one's committed rows. The default locks nothing.
    /// </summary>
    Task LockLanguageRowsAsync(CancellationToken ct = default) => Task.CompletedTask;
}
