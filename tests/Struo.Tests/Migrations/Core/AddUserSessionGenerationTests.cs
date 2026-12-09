using AwesomeAssertions;
using FluentMigrator.Runner;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SqlSugar;
using Struo.Infrastructure.Identity;
using Struo.Infrastructure.Migrations;
using Struo.Infrastructure.Migrations.Core;
using Xunit;

namespace Struo.Tests.Migrations.Core;

// The users table carries a non-null session generation that starts at 0.
public sealed class AddUserSessionGenerationTests : IDisposable
{
    private const string Column = "sessiongeneration";

    private readonly CoreMigrationHarness _h = new();

    public void Dispose() => _h.Dispose();

    private string UsersTable => _h.Prefix + "users";

    private DbColumnInfo? GenerationColumn() =>
        _h.Db().DbMaintenance.GetColumnInfosByTableName(UsersTable, false)
            .FirstOrDefault(c => string.Equals(c.DbColumnName, Column, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public async Task The_full_migrate_adds_a_non_null_generation_column_to_users()
    {
        await _h.Host(CoreMigrationHarness.Seed()).ApplyAsync(default);

        GenerationColumn().Should().NotBeNull().And.Match<DbColumnInfo>(c => !c.IsNullable);
    }

    [Fact]
    public async Task A_user_inserted_without_the_column_has_generation_zero()
    {
        await _h.Host(CoreMigrationHarness.Seed()).ApplyAsync(default);
        var db = _h.Db();
        var id = Guid.CreateVersion7();
        var now = DateTime.UtcNow;

        // Every other required column is named, so only the database default can fill the generation.
        await db.Insertable(new Dictionary<string, object>
        {
            ["id"] = id, ["email"] = "gen@corp.test", ["password"] = "x", ["isactive"] = true,
            ["createdat"] = now, ["updatedat"] = now, ["version"] = 0L,
        }).AS(UsersTable).ExecuteCommandAsync();

        (await db.Queryable<User>().Where(u => u.Id == id).FirstAsync()).SessionGeneration.Should().Be(0);
    }

    [Fact]
    public async Task Rolling_back_removes_the_column_and_applying_again_restores_it()
    {
        var host = _h.Host(CoreMigrationHarness.Seed());
        await host.ApplyAsync(default);

        using (var sp = host.BuildRunner(preview: false, NullLoggerFactory.Instance))
        using (var scope = sp.CreateScope())
            scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateDown(AddFileStorageKeyIndex.Version);
        GenerationColumn().Should().BeNull();

        var applied = await host.ApplyAsync(default);

        applied.Select(m => m.Version).Should().Equal(AddUserSessionGeneration.Version);
        GenerationColumn().Should().NotBeNull();
    }
}
