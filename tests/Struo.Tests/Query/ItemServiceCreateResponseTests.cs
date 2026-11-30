// tests/Struo.Tests/Query/ItemServiceCreateResponseTests.cs
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Application.Query;
using Struo.Domain.Auditing;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Infrastructure.Localization;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Infrastructure.Revisions;
using Struo.Tests.Fixtures;
using Struo.Tests.Support;
using Struo.Tests.Support.Seeding;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// What <see cref="ItemService.CreateAsync"/> returns is the row as the database holds it after the commit,
/// not the entity the service built in memory: a backend that stores a timestamp at a coarser precision than
/// the process holds it hands back a different value on every later read. The repository here answers every
/// read of the row with timestamps the write never produced, which only a response built from a read shows.
/// </summary>
public sealed class ItemServiceCreateResponseTests : IDisposable
{
    private static readonly DateTime ReadAudit = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
    private static readonly DateTime ReadStart = new(2002, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    [SugarTable("create_response_widget")]
    [CmsCollection("CreateResponseWidget")]
    public sealed class Widget : AuditableEntity
    {
        [SugarColumn(IsPrimaryKey = true)] public override Guid Id { get; set; }

        [CmsField(Label = "Name", Interface = FieldInterface.Text, Required = true)]
        public string Name { get; set; } = string.Empty;

        [SugarColumn(IsNullable = true)]
        [CmsField(Label = "Starts at", Interface = FieldInterface.DateTime)]
        public DateTime? StartsAt { get; set; }
    }

    /// <summary>Forwards every call to the real repository and rewrites what a read of a single row returns.</summary>
    public class ReadRewritingRepository : DispatchProxy
    {
        internal IItemRepository Inner { get; set; } = null!;
        internal Func<object?, object?> Rewrite { get; set; } = row => row;
        internal int ReadCount;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            object? result;
            try
            {
                result = targetMethod!.Invoke(Inner, args);
            }
            catch (TargetInvocationException e)
            {
                ExceptionDispatchInfo.Capture(e.InnerException!).Throw();
                throw;
            }

            if (targetMethod.Name != nameof(IItemRepository.GetByIdAsync)) return result;
            Interlocked.Increment(ref ReadCount);
            return RewriteAsync((Task<object?>)result!);
        }

        private async Task<object?> RewriteAsync(Task<object?> read) => Rewrite(await read);
    }

    private readonly ITestDatabase file = TestBackend.CreateUnitDatabase();
    private readonly ReadRewritingRepository repo;
    private readonly ItemService svc;

    public ItemServiceCreateResponseTests()
    {
        var db = SqlSugarClientFactory.Create(file.Options(), new TestCurrentUserAccessor(Guid.Empty));
        db.CodeFirst.InitTables<Widget>();
        db.CodeFirst.InitTables<Language>();
        db.CodeFirst.InitTables<Revision>();
        LanguageSeeder.SeedAsync(db, TestLocalization.Default).GetAwaiter().GetResult();

        var types = new[] { typeof(Widget) };
        var collections = MetadataScanner.ScanTypes(types);
        var provider = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var graph = new RelationshipGraph(collections, new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["widget"] = typeof(Widget),
        });
        var real = new SqlSugarItemRepository(db, registry, graph, provider, new StruoQueryOptions());
        var items = DispatchProxy.Create<IItemRepository, ReadRewritingRepository>();
        repo = (ReadRewritingRepository)items;
        repo.Inner = real;
        repo.Rewrite = row =>
        {
            if (row is Widget widget)
            {
                widget.CreatedAt = ReadAudit;
                widget.UpdatedAt = ReadAudit;
                widget.StartsAt = ReadStart;
            }

            return row;
        };

        var revisionUser = new TestCurrentUserAccessor(Guid.Empty);
        svc = TestItemService.Create(
            items, provider, registry, graph, new RelationExpander(items, graph, new StruoQueryOptions()), graph,
            new LanguageProvider(db), revisionUser, new SqlSugarRevisionStore(db, revisionUser),
            new RevisionSnapshotBuilder(items, provider, registry, graph));
    }

    public void Dispose() => file.Dispose();

    private static JsonElement Body(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public async Task A_create_answers_the_timestamps_the_database_holds_after_the_commit()
    {
        var created = await svc.CreateAsync("widget", Body("""{"name":"w","startsAt":"2030-01-02T03:04:05.1234567Z"}"""));

        created["createdAt"].Should().Be(ReadAudit);
        created["updatedAt"].Should().Be(ReadAudit);
        created["startsAt"].Should().Be(ReadStart);
        created["name"].Should().Be("w");
        created["version"].Should().Be(0L);
        repo.ReadCount.Should().Be(1);
    }

    [Fact]
    public async Task A_create_keeps_the_keys_of_the_row()
    {
        var created = await svc.CreateAsync("widget", Body("""{"name":"w"}"""));

        created.Keys.Should().Equal(
            "id", "version", "name", "startsAt", "createdAt", "createdBy", "updatedAt", "updatedBy");
    }

    [Fact]
    public async Task A_create_answers_what_it_wrote_when_the_row_is_gone_before_the_read()
    {
        repo.Rewrite = _ => null;

        var created = await svc.CreateAsync("widget", Body("""{"name":"gone"}"""));

        created["name"].Should().Be("gone");
        created["id"].Should().NotBeNull();
        repo.ReadCount.Should().Be(1);
    }

    [Fact]
    public async Task A_create_answers_the_row_the_next_read_returns()
    {
        var created = await svc.CreateAsync("widget", Body("""{"name":"same"}"""));

        var read = await svc.GetAsync("widget", created["id"]!.ToString()!);

        read.Should().NotBeNull();
        created["createdAt"].Should().Be(read!["createdAt"]);
        created["startsAt"].Should().Be(read["startsAt"]);
    }
}
