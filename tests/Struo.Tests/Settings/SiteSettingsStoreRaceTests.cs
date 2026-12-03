// tests/Struo.Tests/Settings/SiteSettingsStoreRaceTests.cs
using AwesomeAssertions;
using SqlSugar;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Settings;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Settings;

/// <summary>
/// The first-save race of <see cref="SqlSugarSiteSettingsStore.UpsertAsync"/>: another save inserts the
/// singleton row after this call's UPDATE found none and before its INSERT. The row is inserted from the
/// UPDATE's own log hook, which runs once the UPDATE has finished.
/// </summary>
public sealed class SiteSettingsStoreRaceTests : IDisposable
{
    private readonly ITestDatabase _database = TestBackend.CreateUnitDatabase();
    private readonly ISqlSugarClient _db;

    public SiteSettingsStoreRaceTests()
    {
        _db = SqlSugarClientFactory.Create(_database.Options(), new TestCurrentUserAccessor(Guid.Empty));
        _db.CodeFirst.InitTables<SiteSettings>();
        var raced = false;
        _db.Aop.OnLogExecuted = (sql, _) =>
        {
            if (raced || !sql.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)) return;
            raced = true;
            _db.Insertable(new SiteSettings
            {
                Id = SiteSettings.SingletonId, BrandName = "Winner", UpdatedAt = DateTime.UtcNow,
            }).ExecuteCommand();
        };
    }

    public void Dispose()
    {
        _database.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<string> StoredBrandAsync() =>
        (await _db.Queryable<SiteSettings>().Where(s => s.Id == SiteSettings.SingletonId).FirstAsync()).BrandName;

    [Fact]
    public async Task A_lost_insert_race_in_the_stores_own_transaction_retries_as_an_update()
    {
        await new SqlSugarSiteSettingsStore(_db).UpsertAsync("Loser", null, null);

        (await StoredBrandAsync()).Should().Be("Loser");
        _db.Ado.Transaction.Should().BeNull();
    }

    [Fact]
    public async Task A_lost_insert_race_inside_an_outer_transaction_propagates_the_unique_violation()
    {
        await DatabaseTransaction.BeginAsync(_db, CancellationToken.None);
        try
        {
            var act = () => new SqlSugarSiteSettingsStore(_db).UpsertAsync("Loser", null, null);

            var thrown = await Assert.ThrowsAnyAsync<Exception>(act);
            UniqueViolation.IsMatch(thrown).Should().BeTrue();
            _db.Ado.Transaction.Should().NotBeNull("the outer transaction is the caller's to end");
        }
        finally
        {
            await DatabaseTransaction.RollbackAsync(_db);
        }
    }
}
