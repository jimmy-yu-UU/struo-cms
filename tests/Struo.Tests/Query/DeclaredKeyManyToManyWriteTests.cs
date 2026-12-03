using System.Text.Json;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Application.Localization;
using Struo.Application.Query;
using Struo.Domain.Localization;
using Struo.Domain.Query;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Infrastructure.Revisions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Query;

// A many-to-many array of targets whose key property is not named Id is validated, written and reverted
// through the declared key, using the PkOwner / PkTag collections of DeclaredPrimaryKeyExpansionTests.
public sealed class DeclaredKeyManyToManyWriteTests : IDisposable
{
    private sealed class Languages : ILanguageProvider
    {
        public Task<IReadOnlyList<LanguageInfo>> GetEnabledAsync() => Task.FromResult<IReadOnlyList<LanguageInfo>>([]);
        public Task<string> DefaultCodeAsync() => Task.FromResult("en");
        public Task<bool> IsEnabledAsync(string code) => Task.FromResult(true);
        public Task<string?> CanonicalizeAsync(string code) => Task.FromResult<string?>(code);
        public void Invalidate() { }
    }

    private readonly ITestDatabase _file = TestBackend.CreateUnitDatabase();
    private readonly ISqlSugarClient _db;
    private readonly ItemService _items;

    public DeclaredKeyManyToManyWriteTests()
    {
        var user = new TestCurrentUserAccessor(Guid.Empty);
        _db = SqlSugarClientFactory.Create(_file.Options(), user);
        _db.CodeFirst.InitTables<PkOwner>();
        _db.CodeFirst.InitTables<PkChild>();
        _db.CodeFirst.InitTables<PkTag>();
        _db.CodeFirst.InitTables<PkOwnerTag>();
        _db.CodeFirst.InitTables<Revision>();

        Type[] types = [typeof(PkOwner), typeof(PkChild), typeof(PkTag)];
        var collections = MetadataScanner.ScanTypes(types);
        var provider = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var graph = new RelationshipGraph(collections, MetadataScanner.CollectionTypeMap(types));
        var options = new StruoQueryOptions();
        var repo = new SqlSugarItemRepository(_db, registry, graph, provider, options);
        _items = TestItemService.Create(
            repo, provider, registry, graph, new RelationExpander(repo, graph, options), graph, new Languages(), user,
            new SqlSugarRevisionStore(_db, user), new RevisionSnapshotBuilder(repo, provider, registry, graph), options: options);
    }

    public void Dispose() => _file.Dispose();

    private static JsonElement Body(object value) => JsonSerializer.SerializeToElement(value);

    private async Task<Guid> TagAsync(string label)
    {
        var tag = new PkTag { TagKey = Guid.NewGuid(), Label = label };
        await _db.Insertable(tag).ExecuteCommandAsync();
        return tag.TagKey;
    }

    private async Task<List<Guid>> LinkedAsync(Guid owner) =>
        (await _db.Queryable<PkOwnerTag>().Where(l => l.OwnerRef == owner).ToListAsync()).Select(l => l.TagRef).Order().ToList();

    [Fact]
    public async Task Creating_and_updating_an_owner_with_a_tag_array_links_the_tags()
    {
        var (first, second) = (await TagAsync("x"), await TagAsync("y"));

        var created = await _items.CreateAsync("pkOwner", Body(new { name = "o", tags = new[] { first } }));
        var owner = Guid.Parse(created["id"]!.ToString()!);
        await _items.UpdateAsync("pkOwner", owner.ToString(), Body(new { name = "o", tags = new[] { first, second } }));

        (await LinkedAsync(owner)).Should().Equal(new[] { first, second }.Order());
    }

    [Fact]
    public async Task An_unknown_tag_id_is_a_clean_validation_error()
    {
        var act = () => _items.CreateAsync("pkOwner", Body(new { name = "o", tags = new[] { Guid.NewGuid() } }));

        (await act.Should().ThrowAsync<QueryException>()).Which.Message.Should().Contain("'tags'").And.Contain("'pkTag'");
    }

    [Fact]
    public async Task Reverting_to_a_revision_that_carries_the_links_restores_them()
    {
        var (first, second) = (await TagAsync("x"), await TagAsync("y"));
        var created = await _items.CreateAsync("pkOwner", Body(new { name = "o", tags = new[] { first } }));
        var owner = created["id"]!.ToString()!;
        await _items.UpdateAsync("pkOwner", owner, Body(new { name = "o", tags = new[] { first, second } }));
        var revisions = (await _items.ListRevisionsAsync("pkOwner", owner))!;

        await _items.RevertAsync("pkOwner", owner, revisions.Min(r => r.RevisionNumber));

        (await LinkedAsync(Guid.Parse(owner))).Should().Equal(first);
    }
}
