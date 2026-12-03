using SqlSugar;
using Struo.Application.Settings;
using Struo.Infrastructure.Persistence;

namespace Struo.Infrastructure.Settings;

public sealed class SqlSugarSiteSettingsStore(ISqlSugarClient db) : ISiteSettingsStore
{
    public async Task<SiteSettingsRecord?> GetAsync(CancellationToken ct = default)
    {
        var row = await db.Queryable<SiteSettings>()
            .Where(s => s.Id == SiteSettings.SingletonId).FirstAsync(ct);
        return row is null ? null : new SiteSettingsRecord(row.BrandName, row.LogoFileId);
    }

    /// <summary>
    /// Upserts the singleton settings row as UPDATE-first, INSERT-on-miss, retry-on-conflict: (1) try
    /// the UPDATE — if a row already exists this is the entire operation, and a single UPDATE statement
    /// is atomic on its own, no wrapping transaction needed; (2) if zero rows were affected, no row
    /// exists yet, so attempt the INSERT; (3) if a concurrent request won the same race and inserted
    /// first, this INSERT fails with 23505 — caught and retried as an UPDATE (the row now exists). The
    /// INSERT attempt runs inside its own transaction specifically so a caught 23505 can be cleanly
    /// rolled back before the fallback UPDATE runs: Postgres marks a transaction "aborted" after any
    /// statement error, and further statements in that same transaction fail with "current transaction
    /// is aborted" — rolling back first avoids that trap. When the connection is already inside a
    /// caller's transaction, a duplicate-key failure is not retried (the caller's transaction is the
    /// aborted one on PostgreSQL) and propagates. <see cref="SiteSettings"/> has no
    /// version/rowver column, so a genuine concurrent *update* (not the first-insert race) is
    /// last-writer-wins.
    ///
    /// Considered and rejected: SqlSugar's <c>Storageable</c> upsert helper. Per SqlSugar's own docs
    /// (functional/simplified Storageable usage), it works by querying which primary keys already exist,
    /// splitting the batch into insert/update lists in memory, then executing
    /// <c>Db.Insertable(...).ExecuteCommand()</c> / <c>Db.Updateable(...).ExecuteCommand()</c> against
    /// those lists — a check-then-branch with no atomicity between the check and the act, so two
    /// concurrent first-saves could both observe no row and both attempt an insert, with the loser
    /// hitting an unmapped Postgres 23505 (unique_violation). Not a single atomic
    /// `INSERT ... ON CONFLICT DO UPDATE`, so it does not close the first-save race the sequence above
    /// handles.
    /// </summary>
    public async Task UpsertAsync(string brandName, Guid? logoFileId, Guid? updatedBy, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        var updatedRows = await UpdateRowAsync(db, brandName, logoFileId, updatedBy, now, ct);
        if (updatedRows > 0) return;

        // No row existed as of the UPDATE above — attempt the insert. Scoped to its own transaction so a
        // caught duplicate-key failure can be rolled back cleanly (see method doc) — UNLESS the scoped
        // connection is already inside an ambient transaction (an outer caller's), in which case the insert
        // joins it rather than opening — and committing/rolling back — a second one, which would end the
        // outer transaction early. Mirrors SqlSugarItemRepository.InTransactionAsync's nesting guard.
        // Inside an outer transaction a duplicate-key failure is not retried: on PostgreSQL the failed
        // statement aborts that transaction, so the follow-up UPDATE would fail with 25P02. The exception
        // propagates and the outer caller ends its transaction. The only caller, SettingsController, runs
        // this outside any transaction.
        var ownsTransaction = db.Ado.Transaction is null;
        if (ownsTransaction) await DatabaseTransaction.BeginAsync(db, ct);
        try
        {
            await db.Insertable(new SiteSettings
            {
                Id = SiteSettings.SingletonId, BrandName = brandName, LogoFileId = logoFileId,
                UpdatedAt = now, UpdatedBy = updatedBy
            }).ExecuteCommandAsync(ct);
            if (ownsTransaction) await DatabaseTransaction.CommitAsync(db, ct);
        }
        catch (Exception ex) when (ownsTransaction && UniqueViolation.IsMatch(ex))
        {
            await DatabaseTransaction.RollbackAsync(db);
            // Lost the insert race to a concurrent first save: the singleton row now exists, so the
            // update this method started with will succeed this time.
            await UpdateRowAsync(db, brandName, logoFileId, updatedBy, now, ct);
        }
        catch
        {
            // Any OTHER insert failure (not a duplicate-key race the store retries) must still roll back
            // its own transaction before propagating — otherwise the scoped connection is left with an open (Postgres: aborted)
            // transaction and the next DB call on this request fails with an unrelated 25P02.
            if (ownsTransaction) await DatabaseTransaction.RollbackAsync(db);
            throw;
        }
    }

    private static Task<int> UpdateRowAsync(
        ISqlSugarClient db, string brandName, Guid? logoFileId, Guid? updatedBy, DateTime now, CancellationToken ct) =>
        // Entity-typed SetColumns so the nullable logofileid gets a typed NULL (Postgres 42804 fix).
        db.Updateable<SiteSettings>()
            .SetColumns(s => new SiteSettings
            {
                BrandName = brandName, LogoFileId = logoFileId, UpdatedAt = now, UpdatedBy = updatedBy
            })
            .Where(s => s.Id == SiteSettings.SingletonId)
            .ExecuteCommandAsync(ct);
}
