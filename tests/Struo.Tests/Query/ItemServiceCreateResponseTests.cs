// tests/Struo.Tests/Query/ItemServiceCreateResponseTests.cs
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Changes;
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
/// What <see cref="ItemService.CreateAsync"/> returns is the row as the database holds it,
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

    [SugarTable("create_response_soft_widget")]
    [CmsCollection("CreateResponseSoftWidget")]
    public sealed class SoftWidget : AuditableEntity, ISoftDeletable
    {
        [SugarColumn(IsPrimaryKey = true)] public override Guid Id { get; set; }

        [SugarColumn(IsNullable = true)] public DateTime? DeletedAt { get; set; }
        [SugarColumn(IsNullable = true)] public Guid? DeletedBy { get; set; }

        [CmsField(Label = "Name", Interface = FieldInterface.Text, Required = true)]
        public string Name { get; set; } = string.Empty;
    }

    private sealed class RecordingNotifier : IItemChangeNotifier
    {
        internal int Notified;

        public Task NotifyAsync(IReadOnlyList<ItemChange> changes, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Notified);
            return Task.CompletedTask;
        }
    }

    private sealed class CreateHook : IItemWriteInterceptor
    {
        internal Func<ItemWriteContext, Task>? InTransaction { get; set; }
        internal int AfterCommit;

        public bool AppliesTo(string collection) => true;

        public Task InTransactionAsync(ItemWriteContext context, CancellationToken ct) =>
            InTransaction?.Invoke(context) ?? Task.CompletedTask;

        public Task AfterCommitAsync(ItemWriteContext context, CancellationToken ct)
        {
            Interlocked.Increment(ref AfterCommit);
            return Task.CompletedTask;
        }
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
    private readonly ISqlSugarClient db;
    private readonly SqlSugarItemRepository real;
    private readonly RecordingNotifier notifier = new();
    private readonly CreateHook hook = new();

    public ItemServiceCreateResponseTests()
    {
        db = SqlSugarClientFactory.Create(file.Options(), new TestCurrentUserAccessor(Guid.Empty));
        db.CodeFirst.InitTables<Widget>();
        db.CodeFirst.InitTables<SoftWidget>();
        db.CodeFirst.InitTables<Language>();
        db.CodeFirst.InitTables<Revision>();
        LanguageSeeder.SeedAsync(db, TestLocalization.Default).GetAwaiter().GetResult();

        var types = new[] { typeof(Widget), typeof(SoftWidget) };
        var collections = MetadataScanner.ScanTypes(types);
        var provider = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var graph = new RelationshipGraph(collections, new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["widget"] = typeof(Widget),
            ["softwidget"] = typeof(SoftWidget),
        });
        real = new SqlSugarItemRepository(db, registry, graph, provider, new StruoQueryOptions());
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

            if (row is SoftWidget soft) soft.CreatedAt = ReadAudit;

            return row;
        };

        var revisionUser = new TestCurrentUserAccessor(Guid.Empty);
        svc = TestItemService.Create(
            items, provider, registry, graph, new RelationExpander(items, graph, new StruoQueryOptions()), graph,
            new LanguageProvider(db), revisionUser, new SqlSugarRevisionStore(db, revisionUser),
            new RevisionSnapshotBuilder(items, provider, registry, graph),
            notifier: notifier, interceptors: [hook]);
    }

    public void Dispose() => file.Dispose();

    private static JsonElement Body(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public async Task A_create_answers_the_timestamps_the_database_holds()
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
    public async Task A_create_fails_and_rolls_back_when_the_row_cannot_be_read_back()
    {
        repo.Rewrite = _ => null;

        var act = () => svc.CreateAsync("widget", Body("""{"name":"gone"}"""));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*could not be read back*");
        (await db.Queryable<Widget>().Where(w => w.Name == "gone").CountAsync()).Should().Be(0);
        notifier.Notified.Should().Be(0);
        hook.AfterCommit.Should().Be(0);
    }

    [Fact]
    public async Task A_create_answers_the_stored_row_when_a_hook_trashes_it_in_the_transaction()
    {
        hook.InTransaction = ctx => real.SoftDeleteAsync(
            "softwidget", ctx.Id!, DateTime.UtcNow, deletedBy: null, CancellationToken.None);

        var created = await svc.CreateAsync("softwidget", Body("""{"name":"trashed"}"""));

        created["name"].Should().Be("trashed");
        created["createdAt"].Should().Be(ReadAudit);
        repo.ReadCount.Should().Be(1);
        var row = await db.Queryable<SoftWidget>().ClearFilter<ISoftDeletable>().Where(w => w.Name == "trashed").FirstAsync();
        row.DeletedAt.Should().NotBeNull();
        notifier.Notified.Should().Be(1);
        hook.AfterCommit.Should().Be(1);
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
