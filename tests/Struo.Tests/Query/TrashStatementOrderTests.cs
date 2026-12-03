// tests/Struo.Tests/Query/TrashStatementOrderTests.cs
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Application.Query;
using Struo.Domain.Auditing;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Query;
using Struo.Infrastructure.Localization;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Infrastructure.Revisions;
using Struo.Infrastructure.Security;
using Struo.Tests.Fixtures;
using Struo.Tests.Support;
using Struo.Tests.Support.Seeding;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// A trash runs its soft-delete UPDATE first and the Restrict read after it, in one transaction. On
/// InnoDB (REPEATABLE READ) the first consistent read of a transaction fixes its snapshot, so a Restrict
/// read ahead of the UPDATE would hide a revision a concurrent writer commits while the UPDATE waits for
/// the row lock.
/// </summary>
public sealed class TrashStatementOrderTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private readonly ITestDatabase _database = TestBackend.CreateUnitDatabase();
    private readonly ConcurrentQueue<string> _calls = [];
    private readonly ItemService _service;

    public TrashStatementOrderTests()
    {
        _service = Build(true, RecordCalls, []);
    }

    public void Dispose()
    {
        _database.Dispose();
        GC.SuppressFinalize(this);
    }

    private void RecordCalls(string call) => _calls.Enqueue(call);

    private ItemService Build(
        bool createTables, Action<string> record, IEnumerable<IItemWriteInterceptor> interceptors,
        Func<Task>? beforeSoftDelete = null)
    {
        var currentUser = new TestCurrentUserAccessor(Guid.Empty);
        var db = SqlSugarClientFactory.Create(_database.Options(), currentUser);
        if (createTables)
        {
            db.CodeFirst.InitTables<FxCategory>();
            db.CodeFirst.InitTables<FxArticle>();
            db.CodeFirst.InitTables<FxArticleTranslation>();
            db.CodeFirst.InitTables<FxTag>();
            db.CodeFirst.InitTables<Struo.Infrastructure.Files.MediaFolder>();
            db.CodeFirst.InitTables<Struo.Infrastructure.Files.File>();
            db.CodeFirst.InitTables<Struo.Infrastructure.Files.FileTranslation>();
            db.CodeFirst.InitTables<FxArticleTag>();
            db.CodeFirst.InitTables<RestrictRef>();
            db.CodeFirst.InitTables<CascadeNode>();
            db.CodeFirst.InitTables<CascadeNodeTranslation>();
            db.CodeFirst.InitTables<TrashedNodeRef>();
            db.CodeFirst.InitTables<SelfRestrictNode>();
            db.CodeFirst.InitTables<Language>();
            db.CodeFirst.InitTables<Revision>();
            LanguageSeeder.SeedAsync(db, TestLocalization.Default).GetAwaiter().GetResult();
        }

        var types = new[] { typeof(FxCategory), typeof(FxArticle), typeof(FxTag), typeof(Struo.Infrastructure.Files.File), typeof(Struo.Infrastructure.Files.MediaFolder), typeof(RestrictRef), typeof(CascadeNode), typeof(TrashedNodeRef), typeof(SelfRestrictNode) };
        var collections = MetadataScanner.ScanTypes(types);
        var provider = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var collectionTypes = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["fxCategory"] = typeof(FxCategory),
            ["fxArticle"] = typeof(FxArticle),
            ["fxTag"] = typeof(FxTag),
            ["file"] = typeof(Struo.Infrastructure.Files.File),
            ["mediafolder"] = typeof(Struo.Infrastructure.Files.MediaFolder),
            ["restrictRef"] = typeof(RestrictRef),
            ["cascadeNode"] = typeof(CascadeNode),
            ["trashedNodeRef"] = typeof(TrashedNodeRef),
            ["selfRestrictNode"] = typeof(SelfRestrictNode),
        };
        var graph = new RelationshipGraph(collections, collectionTypes);
        var repo = RecordingRepository.Wrap(
            new SqlSugarItemRepository(db, registry, graph, provider, new StruoQueryOptions()), record, beforeSoftDelete);
        return TestItemService.Create(
            repo, provider, registry, graph, new RelationExpander(repo, graph, new StruoQueryOptions()), graph,
            new LanguageProvider(db), currentUser, new SqlSugarRevisionStore(db, currentUser),
            new RevisionSnapshotBuilder(repo, provider, registry, graph), interceptors: interceptors);
    }

    private static JsonElement BodyOf(object obj) => JsonSerializer.SerializeToElement(obj);

    private static async Task<Guid> CreateCategoryAsync(ItemService svc) =>
        (Guid)(await svc.CreateAsync("fxCategory", BodyOf(new { name = "Cat" })))["id"]!;

    private static async Task<Guid> CreateNodeAsync(ItemService svc) =>
        (Guid)(await svc.CreateAsync("cascadeNode", BodyOf(new
        {
            name = "Node",
            translations = new Dictionary<string, object> { ["en"] = new { title = "T" } },
        })))["id"]!;

    private ISqlSugarClient NewClient() =>
        SqlSugarClientFactory.Create(_database.Options(), new TestCurrentUserAccessor(Guid.Empty));

    private async Task<FxCategory> StoredCategoryAsync(Guid id) =>
        await NewClient().Queryable<FxCategory>().ClearFilter<Struo.Domain.Auditing.ISoftDeletable>()
            .Where(c => c.Id == id).FirstAsync();

    // The statements of the DeleteAsync call under test: everything after the create.
    private string[] CallsSince(int skip) => _calls.Skip(skip).ToArray();

    [Fact]
    public async Task Trash_writes_the_soft_delete_before_the_restrict_read()
    {
        var id = await CreateCategoryAsync(_service);
        var skip = _calls.Count;

        (await _service.DeleteAsync("fxCategory", id.ToString())).Should().BeTrue();

        var calls = CallsSince(skip);
        var update = Array.IndexOf(calls, nameof(IItemRepository.SoftDeleteAsync));
        var restrictRead = Array.FindIndex(calls, c => c.StartsWith("QueryWhereIn", StringComparison.Ordinal));
        update.Should().BeGreaterThanOrEqualTo(0);
        restrictRead.Should().BeGreaterThanOrEqualTo(0, "a Restrict relation points at the category");
        update.Should().BeLessThan(restrictRead);
    }

    [Fact]
    public async Task A_restrict_violation_after_the_soft_delete_rolls_the_trash_back()
    {
        var id = await CreateCategoryAsync(_service);
        await NewClient().Insertable(new RestrictRef { Id = Guid.NewGuid(), Name = "R", CategoryId = id })
            .ExecuteCommandAsync();
        var versionBefore = (await StoredCategoryAsync(id)).Version;
        var skip = _calls.Count;

        var act = () => _service.DeleteAsync("fxCategory", id.ToString());

        await act.Should().ThrowAsync<RelationConflictException>();
        CallsSince(skip).Should().Contain(nameof(IItemRepository.SoftDeleteAsync),
            "the UPDATE ran before the check refused, so the rollback is what leaves the row live");
        var stored = await StoredCategoryAsync(id);
        stored.DeletedAt.Should().BeNull();
        stored.Version.Should().Be(versionBefore);
    }

    [Fact]
    public async Task A_repeat_delete_of_a_trashed_row_still_meets_the_restrict_check()
    {
        var id = await CreateCategoryAsync(_service);
        (await _service.DeleteAsync("fxCategory", id.ToString())).Should().BeTrue();
        await NewClient().Insertable(new RestrictRef { Id = Guid.NewGuid(), Name = "R", CategoryId = id })
            .ExecuteCommandAsync();

        var act = () => _service.DeleteAsync("fxCategory", id.ToString());

        await act.Should().ThrowAsync<RelationConflictException>();
    }

    // A writer holds the node's row lock after its own writes and before it captures its revision. A trash
    // started meanwhile waits for that lock at its UPDATE; once the writer commits, the trash must read the
    // writer's revision number. Needs two concurrent transactions, which SQLite's single writer rules out.
    [LiveOnlyFact("two concurrent transactions on one row")]
    public async Task A_trash_waiting_for_a_writer_numbers_its_revision_after_the_writers()
    {
        var nodeId = await CreateNodeAsync(_service);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var trashAtUpdate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = Build(false, _ => { }, [new HoldUpdate(held, release)]);
        var trasher = Build(false, _ => { }, [], () =>
        {
            trashAtUpdate.TrySetResult();
            return Task.CompletedTask;
        });

        var update = Task.Run(() => writer.UpdateAsync("cascadeNode", nodeId.ToString(), BodyOf(new { name = "Renamed" })));
        await held.Task.WaitAsync(Wait);
        var trash = Task.Run(() => trasher.DeleteAsync("cascadeNode", nodeId.ToString()));
        await trashAtUpdate.Task.WaitAsync(Wait);
        await Task.Delay(TimeSpan.FromSeconds(1));
        release.SetResult();

        await update.WaitAsync(Wait);
        (await trash.WaitAsync(Wait)).Should().BeTrue();
        var revisions = await new SqlSugarRevisionStore(NewClient(), new TestCurrentUserAccessor(Guid.Empty))
            .ListAsync("cascadeNode", nodeId.ToString());
        revisions.Select(r => (r.RevisionNumber, r.Operation)).Should()
            .Equal((3L, "delete"), (2L, "update"), (1L, "create"));
    }

    // A row whose own Restrict key points at itself. The Restrict read runs after the soft-delete UPDATE, so
    // the trashed row no longer counts as a live reference to itself and the trash succeeds. A purge of the
    // live row is still refused, because the live row references itself; once trashed, the purge clears the
    // key of the trashed row and removes it.
    [Fact]
    public async Task A_row_whose_restrict_key_points_at_itself_can_be_trashed_and_then_purged()
    {
        var id = Guid.CreateVersion7();
        await NewClient().Insertable(new SelfRestrictNode { Id = id, Name = "Loop", ParentId = id })
            .ExecuteCommandAsync();

        var purgeLive = () => _service.DeleteAsync("selfRestrictNode", id.ToString(), purge: true);
        await purgeLive.Should().ThrowAsync<RelationConflictException>();
        (await _service.DeleteAsync("selfRestrictNode", id.ToString())).Should().BeTrue();
        (await _service.DeleteAsync("selfRestrictNode", id.ToString(), purge: true)).Should().BeTrue();

        (await NewClient().Queryable<SelfRestrictNode>().ClearFilter<ISoftDeletable>().Where(n => n.Id == id).CountAsync())
            .Should().Be(0);
    }

    private sealed class HoldUpdate(TaskCompletionSource held, TaskCompletionSource release) : IItemWriteInterceptor
    {
        public bool AppliesTo(string collection) =>
            string.Equals(collection, "CascadeNode", StringComparison.OrdinalIgnoreCase);

        public async Task InTransactionAsync(ItemWriteContext context, CancellationToken ct)
        {
            if (context.Operation != ItemWriteOperation.Update) return;
            held.TrySetResult();
            await release.Task.WaitAsync(Wait, ct);
        }
    }

    /// <summary>Forwards every call, records its name, and can hold the soft-delete call.</summary>
    private class RecordingRepository : DispatchProxy
    {
        private IItemRepository _inner = null!;
        private Action<string> _record = null!;
        private Func<Task>? _beforeSoftDelete;

        public static IItemRepository Wrap(IItemRepository inner, Action<string> record, Func<Task>? beforeSoftDelete)
        {
            var proxy = Create<IItemRepository, RecordingRepository>();
            var self = (RecordingRepository)(object)proxy;
            self._inner = inner;
            self._record = record;
            self._beforeSoftDelete = beforeSoftDelete;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            _record(targetMethod!.Name);
            if (targetMethod.Name == nameof(IItemRepository.SoftDeleteAsync) && _beforeSoftDelete is not null)
                return HoldThenAsync(targetMethod, args);
            return Forward(targetMethod, args);
        }

        private async Task<bool> HoldThenAsync(MethodInfo method, object?[]? args)
        {
            await _beforeSoftDelete!();
            return await (Task<bool>)Forward(method, args)!;
        }

        private object? Forward(MethodInfo method, object?[]? args)
        {
            try
            {
                return method.Invoke(_inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }
    }
}

/// <summary>Soft-deletable row with a nullable Restrict key to its own collection.</summary>
[SugarTable("test_self_restrict_nodes")]
[CmsCollection("SelfRestrictNode")]
internal sealed class SelfRestrictNode : AuditableEntity, ISoftDeletable
{
    [SugarColumn(IsPrimaryKey = true)] public override Guid Id { get; set; }

    public DateTime? DeletedAt { get; set; }
    public Guid? DeletedBy { get; set; }

    [CmsField(Label = "Name", Interface = FieldInterface.Text, Required = true)]
    public string Name { get; set; } = "";

    [SugarColumn(IsNullable = true)]
    public Guid? ParentId { get; set; }

    [Navigate(NavigateType.OneToOne, nameof(ParentId))]
    [CmsRelation(Interface = RelationInterface.Dropdown, OnDelete = OnDelete.Restrict)]
    [SugarColumn(IsIgnore = true)]
    public SelfRestrictNode? Parent { get; set; }
}
