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
