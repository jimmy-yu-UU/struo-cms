using AwesomeAssertions;
using FluentMigrator.Runner;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Struo.Infrastructure.Files;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Migrations;
using Struo.Infrastructure.Migrations.Core;
using Struo.Infrastructure.Migrations.Schema;
using Xunit;
using File = Struo.Infrastructure.Files.File;

namespace Struo.Tests.Migrations.Core;

public sealed class AddFileStorageKeyIndexTests : IDisposable
{
    private static readonly string[] StorageKeyColumn = ["storagekey"];

    private readonly CoreMigrationHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task The_full_migrate_creates_a_non_unique_index_on_the_storage_key()
    {
        await _h.Host(CoreMigrationHarness.Seed()).ApplyAsync(default);
        var db = _h.Db();
        if (!IndexCatalog.IsSupported(_h.Database.DbType)) return;

        IndexCatalog.Read(db, _h.Database.DbType, _h.Prefix + "files")
            .Should().ContainSingle(i => i.Name == $"ix_{_h.Prefix}files_storagekey")
            .Which.Should().Match<DbIndex>(i => !i.IsUnique && i.Columns.SequenceEqual(StorageKeyColumn));
    }

    [Fact]
    public async Task Two_files_may_share_a_storage_key()
    {
        await _h.Host(CoreMigrationHarness.Seed()).ApplyAsync(default);
        var db = _h.Db();
        var now = DateTime.UtcNow;

        foreach (var id in new[] { Guid.NewGuid(), Guid.NewGuid() })
            db.Insertable(new File { Id = id, StorageKey = "same/key", FileName = "a.png", ContentType = "image/png", CreatedAt = now, UpdatedAt = now }).ExecuteCommand();

        db.Queryable<File>().Where(f => f.StorageKey == "same/key").Count().Should().Be(2);
    }

    [Fact]
    public async Task Rolling_back_removes_the_index_and_applying_again_restores_it()
    {
        var host = _h.Host(CoreMigrationHarness.Seed());
        await host.ApplyAsync(default);
        if (!IndexCatalog.IsSupported(_h.Database.DbType)) return;

        using (var sp = host.BuildRunner(preview: false, NullLoggerFactory.Instance))
        using (var scope = sp.CreateScope())
            scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateDown(ConvertStringColumnsToUtf8Mb4.Version);

        var table = _h.Prefix + "files";
        IndexCatalog.Read(_h.Db(), _h.Database.DbType, table).Should().NotContain(i => i.Name == $"ix_{table}_storagekey");

        var applied = await host.ApplyAsync(default);

        applied.Select(m => m.Version).Should().Equal(AddFileStorageKeyIndex.Version, AddUserSessionGeneration.Version);
        IndexCatalog.Read(_h.Db(), _h.Database.DbType, table).Should().Contain(i => i.Name == $"ix_{table}_storagekey");
    }
}
