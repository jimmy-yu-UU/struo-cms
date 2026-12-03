using SqlSugar;
using Struo.Application.Localization;
using Struo.Domain.Localization;
using Struo.Domain.Query;
using Struo.Infrastructure.Query;

namespace Struo.Infrastructure.Localization;

public sealed class SqlSugarLanguageCollectionRules(ISqlSugarClient db) : ILanguageCollectionRules
{
    // A typed update that leaves every column as it is: the database still locks the matched rows, on every
    // row-locking backend, until the transaction ends. SQLite has a single writer and needs no lock. A table
    // with no row has nothing to lock; the invariants keep at least one enabled row in it.
    public async Task LockLanguageRowsAsync(CancellationToken ct = default)
    {
        if (db.CurrentConnectionConfig.DbType == DbType.Sqlite) return;
        await db.Updateable<Language>().SetColumns(l => new Language { Sort = l.Sort }).Where(l => true)
            .ExecuteCommandAsync(ct);
    }

    public async Task EnsureInvariantsAsync(CancellationToken ct = default)
    {
        // Same client as the repository, so this reads the rows the surrounding transaction wrote; inside a
        // transaction the read locks the rows and returns the latest committed ones, so a row a concurrent
        // write committed is seen even where the transaction's snapshot is older.
        // Ordered so the duplicate-code message names the same row on every backend.
        var rows = await RepositoryHelpers.Locked(db, db.Queryable<Language>().OrderBy(l => l.Id)).ToListAsync(ct);

        var malformed = rows.FirstOrDefault(row => !LocaleFormat.IsValid(row.Code));
        if (malformed is not null)
            throw new QueryException(
                $"Language code '{malformed.Code}' contains invalid characters. Codes must match [A-Za-z0-9_-]{{1,35}}.");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var duplicate = rows.FirstOrDefault(row => !seen.Add(row.Code));
        if (duplicate is not null)
            throw new ConflictException($"Language code '{duplicate.Code}' already exists.");

        var enabled = rows.Where(r => r.Enabled).ToList();
        if (enabled.Count == 0)
            throw new QueryException("At least one language must remain enabled.");
        if (enabled.Count(r => r.IsDefault) != 1)
            throw new QueryException("Exactly one enabled language must be the default.");
    }
}
