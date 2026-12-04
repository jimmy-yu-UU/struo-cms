// tests/Struo.Tests/Query/SoftDeleteUpdateGuardTests.cs
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Application.Query;
using Struo.Domain.Auditing;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// An UPDATE of a soft-deletable collection that is not an <c>AuditableEntity</c> (no version guard) must not
/// write a row a concurrent request trashed after the update loaded it.
/// </summary>
public sealed class SoftDeleteUpdateGuardTests : IDisposable
{
    private readonly ITestDatabase _database = TestBackend.CreateUnitDatabase();
    private readonly ISqlSugarClient _db;
    private readonly ISqlSugarClient _other;
    private readonly SqlSugarItemRepository _repo;

    public SoftDeleteUpdateGuardTests()
    {
        var user = new TestCurrentUserAccessor(Guid.Empty);
        _db = SqlSugarClientFactory.Create(_database.Options(), user);
        _other = SqlSugarClientFactory.Create(_database.Options(), user);
        _db.CodeFirst.InitTables<CascadeNode>();
        var types = new[] { typeof(CascadeNode) };
        var collections = MetadataScanner.ScanTypes(types);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var graph = new RelationshipGraph(collections, new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["cascadeNode"] = typeof(CascadeNode),
        });
        _repo = new SqlSugarItemRepository(
            _db, registry, graph, new CachedMetadataProvider(collections), new StruoQueryOptions());
    }

    public void Dispose()
    {
        _database.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<string> StoredNameAsync(Guid id) =>
        (await _other.Queryable<CascadeNode>().ClearFilter<ISoftDeletable>().Where(n => n.Id == id).FirstAsync()).Name;

    // SqlSugar's global ISoftDeletable filter is registered for queries; this pins whether a plain
    // Updateable<T> honours it, which decides whether the repository must add its own condition.
    [Fact]
    public async Task A_plain_sqlsugar_update_is_not_subject_to_the_soft_delete_filter()
    {
        var id = Guid.CreateVersion7();
        await _db.Insertable(new CascadeNode { Id = id, Name = "original", DeletedAt = DateTime.UtcNow }).ExecuteCommandAsync();

        var affected = await _db.Updateable(new CascadeNode { Id = id, Name = "changed", DeletedAt = DateTime.UtcNow })
            .ExecuteCommandAsync();

        affected.Should().Be(1);
        (await StoredNameAsync(id)).Should().Be("changed");
    }

    [Fact]
    public async Task The_update_of_a_non_auditable_row_is_conditioned_on_the_row_being_live()
    {
        var id = Guid.CreateVersion7();
        await _db.Insertable(new CascadeNode { Id = id, Name = "original" }).ExecuteCommandAsync();
        var statements = new List<string>();
        _db.Aop.OnLogExecuting = (sql, _) => statements.Add(sql);

        await _repo.UpdateAsync("cascadeNode", id.ToString(), new CascadeNode { Id = id, Name = "changed" });

        var update = statements.Single(s => s.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase));
        update[update.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase)..].ToLowerInvariant()
            .Should().Contain("deletedat", "the UPDATE only matches a live row");
    }

    // The row is trashed after the update's first read. The guarded UPDATE then affects no row and the
    // update answers null at once: a second read could still return the live row from an older snapshot
    // (InnoDB REPEATABLE READ), which would let the caller go on writing for a trashed item.
    [Fact]
    public async Task An_update_whose_guarded_write_changes_no_row_answers_null_without_reading_again()
    {
        var id = Guid.CreateVersion7();
        await _db.Insertable(new CascadeNode { Id = id, Name = "original" }).ExecuteCommandAsync();
        var statements = new List<string>();
        var trashed = false;
        // The row is trashed through a second connection just before the update's UPDATE runs.
        _db.Aop.OnLogExecuting = (sql, _) =>
        {
            statements.Add(sql);
            if (trashed || !sql.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)) return;
            trashed = true;
            _other.Updateable<CascadeNode>().SetColumns(n => new CascadeNode { DeletedAt = DateTime.UtcNow })
                .Where(n => n.Id == id).ExecuteCommand();
        };

        var result = await _repo.UpdateAsync("cascadeNode", id.ToString(), new CascadeNode { Id = id, Name = "changed" });

        trashed.Should().BeTrue();
        result.Should().BeNull();
        statements.Last().TrimStart().Should().StartWith("UPDATE", "no read follows the guarded UPDATE");
        (await StoredNameAsync(id)).Should().Be("original");
    }

    // The real interleaving: the update's transaction has read the row when a trash commits. Needs two
    // concurrent connections, which a single-writer SQLite rules out; on InnoDB the transaction's snapshot
    // still shows the live row after the trash.
    [LiveOnlyFact("two concurrent connections; the stale snapshot is InnoDB's")]
    public async Task An_update_that_meets_a_trash_committed_after_its_first_read_answers_null()
    {
        var id = Guid.CreateVersion7();
        await _db.Insertable(new CascadeNode { Id = id, Name = "original" }).ExecuteCommandAsync();
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var paused = false;
        _db.Aop.OnLogExecuted = (sql, _) =>
        {
            if (paused || !sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)) return;
            paused = true;
            held.Set();
            release.Wait(TimeSpan.FromSeconds(30));
        };

        var update = Task.Run(() => _repo.InTransactionAsync(() =>
            _repo.UpdateAsync("cascadeNode", id.ToString(), new CascadeNode { Id = id, Name = "changed" })));
        held.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
        await _other.Updateable<CascadeNode>().SetColumns(n => new CascadeNode { DeletedAt = DateTime.UtcNow })
            .Where(n => n.Id == id).ExecuteCommandAsync();
        release.Set();

        // MariaDB with innodb_snapshot_isolation refuses the UPDATE of a row changed since the snapshot; the API answers that as a retryable conflict.
        var refused = await Record.ExceptionAsync(async () =>
            (await update.WaitAsync(TimeSpan.FromSeconds(30))).Should().BeNull());
        if (refused is not null)
        {
            TestBackend.Current.Should().Be(TestBackendKind.MariaDb, refused.ToString());
            DeadlockVictim.IsMatch(refused).Should().BeTrue(refused.ToString());
        }
        (await StoredNameAsync(id)).Should().Be("original");
    }

    [Fact]
    public async Task An_update_that_changes_no_value_still_finds_its_row()
    {
        var id = Guid.CreateVersion7();
        await _db.Insertable(new CascadeNode { Id = id, Name = "same" }).ExecuteCommandAsync();

        // The guard reads zero affected rows as not found, so the provider must count a matched row even when no value changes.
        var result = await _repo.UpdateAsync("cascadeNode", id.ToString(), new CascadeNode { Id = id, Name = "same" });

        result.Should().NotBeNull();
        (await StoredNameAsync(id)).Should().Be("same");
    }

    [Fact]
    public async Task An_update_of_a_live_row_still_writes_it_with_last_write_wins()
    {
        var id = Guid.CreateVersion7();
        await _db.Insertable(new CascadeNode { Id = id, Name = "original" }).ExecuteCommandAsync();

        var result = await _repo.UpdateAsync("cascadeNode", id.ToString(), new CascadeNode { Id = id, Name = "first" });
        await _repo.UpdateAsync("cascadeNode", id.ToString(), new CascadeNode { Id = id, Name = "second" });

        result.Should().NotBeNull();
        (await StoredNameAsync(id)).Should().Be("second");
    }
}
