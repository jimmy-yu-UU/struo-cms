using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Application.Query;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Query;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Query;

[SugarTable("test_pk_owners")]
[CmsCollection("PkOwner")]
internal sealed class PkOwner
{
    [SugarColumn(IsPrimaryKey = true)] public Guid OwnerKey { get; set; }

    [CmsField(Label = "Name", Interface = FieldInterface.Text)]
    public string Name { get; set; } = "";

    [Navigate(NavigateType.OneToMany, nameof(PkChild.OwnerRef))]
    [CmsRelation(Interface = RelationInterface.TagSelect)]
    [SugarColumn(IsIgnore = true)]
    public List<PkChild> Children { get; set; } = [];

    [Navigate(typeof(PkOwnerTag), nameof(PkOwnerTag.OwnerRef), nameof(PkOwnerTag.TagRef))]
    [CmsRelation(Interface = RelationInterface.TagSelect)]
    [SugarColumn(IsIgnore = true)]
    public List<PkTag> Tags { get; set; } = [];
}

[SugarTable("test_pk_children")]
[CmsCollection("PkChild")]
internal sealed class PkChild
{
    [SugarColumn(IsPrimaryKey = true)] public Guid ChildKey { get; set; }

    [CmsField(Label = "Name", Interface = FieldInterface.Text)]
    public string Name { get; set; } = "";

    [SugarColumn(IsNullable = true)]
    public Guid? OwnerRef { get; set; }

    [Navigate(NavigateType.OneToOne, nameof(OwnerRef))]
    [CmsRelation(Interface = RelationInterface.Dropdown)]
    [SugarColumn(IsIgnore = true)]
    public PkOwner? Owner { get; set; }
}

[SugarTable("test_pk_tags")]
[CmsCollection("PkTag")]
internal sealed class PkTag
{
    [SugarColumn(IsPrimaryKey = true)] public Guid TagKey { get; set; }

    [CmsField(Label = "Label", Interface = FieldInterface.Text)]
    public string Label { get; set; } = "";
}

[SugarTable("test_pk_owner_tags")]
internal sealed class PkOwnerTag
{
    [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
    public Guid OwnerRef { get; set; }
    public Guid TagRef { get; set; }
}

// Collections whose primary key is not called Id expand through every relation kind and level.
public sealed class DeclaredPrimaryKeyExpansionTests : IDisposable
{
    private readonly ITestDatabase _file = TestBackend.CreateUnitDatabase();
    private readonly ISqlSugarClient _db;
    private readonly SqlSugarItemRepository _repo;
    private readonly RelationExpander _expander;

    public DeclaredPrimaryKeyExpansionTests()
    {
        _db = SqlSugarClientFactory.Create(_file.Options(), new TestCurrentUserAccessor(Guid.Empty));
        _db.CodeFirst.InitTables<PkOwner>();
        _db.CodeFirst.InitTables<PkChild>();
        _db.CodeFirst.InitTables<PkTag>();
        _db.CodeFirst.InitTables<PkOwnerTag>();

        Type[] types = [typeof(PkOwner), typeof(PkChild), typeof(PkTag)];
        var collections = MetadataScanner.ScanTypes(types);
        var provider = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var graph = new RelationshipGraph(collections, MetadataScanner.CollectionTypeMap(types));
        var options = new StruoQueryOptions();
        _repo = new SqlSugarItemRepository(_db, registry, graph, provider, options);
        _expander = new RelationExpander(_repo, graph, options);
    }

    public void Dispose() => _file.Dispose();

    private static object? Read(object entity, string name) =>
        entity.GetType().GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase)
            ?.GetValue(entity);

    private static EntityAccessors Accessors(string rootKey) =>
        new(
            (_, entity, _) => new Dictionary<string, object?> { ["name"] = Read(entity, "name") ?? Read(entity, "label") },
            entity => Read(entity, rootKey)!,
            Read);

    private static DeepSpec Deep(params (string Name, DeepRelationSpec Spec)[] relations) =>
        new(relations.ToDictionary(r => r.Name, r => r.Spec));

    private sealed record Seed(Guid OwnerA, Guid OwnerB, Guid ChildA1, Guid ChildA2, Guid ChildB1, Guid TagX, Guid TagY);

    private async Task<Seed> SeedAsync()
    {
        var s = new Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await _db.Insertable(new[] { new PkOwner { OwnerKey = s.OwnerA, Name = "A" }, new PkOwner { OwnerKey = s.OwnerB, Name = "B" } }).ExecuteCommandAsync();
        await _db.Insertable(new[]
        {
            new PkChild { ChildKey = s.ChildA1, Name = "a1", OwnerRef = s.OwnerA },
            new PkChild { ChildKey = s.ChildA2, Name = "a2", OwnerRef = s.OwnerA },
            new PkChild { ChildKey = s.ChildB1, Name = "b1", OwnerRef = s.OwnerB },
        }).ExecuteCommandAsync();
        await _db.Insertable(new[] { new PkTag { TagKey = s.TagX, Label = "x" }, new PkTag { TagKey = s.TagY, Label = "y" } }).ExecuteCommandAsync();
        await _db.Insertable(new[]
        {
            new PkOwnerTag { Id = Guid.NewGuid(), OwnerRef = s.OwnerA, TagRef = s.TagX },
            new PkOwnerTag { Id = Guid.NewGuid(), OwnerRef = s.OwnerA, TagRef = s.TagY },
            new PkOwnerTag { Id = Guid.NewGuid(), OwnerRef = s.OwnerB, TagRef = s.TagY },
        }).ExecuteCommandAsync();
        return s;
    }

    private static List<string?> Names(object? list) =>
        ((IEnumerable<IReadOnlyDictionary<string, object?>>)list!).Select(d => (string?)d["name"]).Order().ToList();

    private static string? NameOf(object? row) => (string?)((IReadOnlyDictionary<string, object?>)row!)["name"];

    [Fact]
    public async Task One_to_many_and_many_to_many_children_are_matched_by_the_declared_key()
    {
        var s = await SeedAsync();
        var parents = await _repo.QueryWhereInAsync("pkOwner", "ownerKey", [s.OwnerA, s.OwnerB]);

        var result = await _expander.ExpandAsync(
            "pkOwner", parents, Deep(("children", new DeepRelationSpec(null, null)), ("tags", new DeepRelationSpec(null, null))),
            Accessors("OwnerKey"));

        Names(result[s.OwnerA]["children"]).Should().Equal("a1", "a2");
        Names(result[s.OwnerB]["children"]).Should().Equal("b1");
        Names(result[s.OwnerA]["tags"]).Should().Equal("x", "y");
        Names(result[s.OwnerB]["tags"]).Should().Equal("y");
    }

    [Fact]
    public async Task Many_to_one_targets_are_found_by_the_declared_key()
    {
        var s = await SeedAsync();
        var parents = await _repo.QueryWhereInAsync("pkChild", "childKey", [s.ChildA1, s.ChildB1]);

        var result = await _expander.ExpandAsync(
            "pkChild", parents, Deep(("owner", new DeepRelationSpec(null, null))), Accessors("ChildKey"));

        NameOf(result[s.ChildA1]["owner"]).Should().Be("A");
        NameOf(result[s.ChildB1]["owner"]).Should().Be("B");
    }

    [Fact]
    public async Task A_nested_level_reads_its_own_declared_key()
    {
        var s = await SeedAsync();
        var parents = await _repo.QueryWhereInAsync("pkOwner", "ownerKey", [s.OwnerA, s.OwnerB]);
        var nested = new DeepSpec(new Dictionary<string, DeepRelationSpec> { ["owner"] = new(null, null) });

        var result = await _expander.ExpandAsync(
            "pkOwner", parents, Deep(("children", new DeepRelationSpec(null, null, nested))), Accessors("OwnerKey"));

        var childrenOfA = ((IEnumerable<IReadOnlyDictionary<string, object?>>)result[s.OwnerA]["children"]!).ToList();
        childrenOfA.Should().HaveCount(2);
        childrenOfA.Select(c => NameOf(c["owner"])).Should().OnlyContain(n => n == "A");
        NameOf(((IEnumerable<IReadOnlyDictionary<string, object?>>)result[s.OwnerB]["children"]!).Single()["owner"]).Should().Be("B");
    }
}
