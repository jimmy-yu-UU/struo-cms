// tests/Struo.Tests/Query/LanguageWriteLockTests.cs
using System.Text.Json;
using AwesomeAssertions;
using SqlSugar;
using Struo.Api.Http;
using Struo.Application.Configuration;
using Struo.Application.Localization;
using Struo.Application.Query;
using Struo.Infrastructure.Localization;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Infrastructure.Revisions;
using Struo.Infrastructure.Security;
using Struo.Tests.Support;
using Struo.Tests.Support.Seeding;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// A language write locks every language row inside its transaction, before it writes and before the
/// invariants are checked, so two writes of case-variant codes run one after the other.
/// </summary>
public sealed class LanguageWriteLockTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private readonly ITestDatabase _database = TestBackend.CreateUnitDatabase();
    private readonly List<string> _calls = [];
    private readonly ISqlSugarClient _reader;
    private readonly ItemService _service;

    public LanguageWriteLockTests()
    {
        _reader = SqlSugarClientFactory.Create(_database.Options(), new TestCurrentUserAccessor(Guid.Empty));
        _service = Build(true, record: true, []);
    }

    public void Dispose()
    {
        _database.Dispose();
        GC.SuppressFinalize(this);
    }

    private ItemService Build(bool createTables, bool record, IEnumerable<IItemWriteInterceptor> extra)
    {
        var currentUser = new TestCurrentUserAccessor(Guid.Empty);
        var db = SqlSugarClientFactory.Create(_database.Options(), currentUser);
        if (createTables)
        {
            db.CodeFirst.InitTables<Language>();
            db.CodeFirst.InitTables<Revision>();
            LanguageSeeder.SeedAsync(db, TestLocalization.Default).GetAwaiter().GetResult();
        }

        var types = new[] { typeof(Language) };
        var collections = MetadataScanner.ScanTypes(types);
        var provider = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var graph = new RelationshipGraph(collections, new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["language"] = typeof(Language),
        });
        var repo = new SqlSugarItemRepository(db, registry, graph, provider, new StruoQueryOptions());
        var languages = new LanguageProvider(db);
        ILanguageCollectionRules rules = new SqlSugarLanguageCollectionRules(db);
        if (record) rules = new RecordingRules(rules, db, _calls);
        return TestItemService.Create(
            repo, provider, registry, graph, new RelationExpander(repo, graph, new StruoQueryOptions()), graph,
            languages, currentUser, new SqlSugarRevisionStore(db, currentUser),
            new RevisionSnapshotBuilder(repo, provider, registry, graph),
            interceptors: [new LanguageWriteInterceptor(rules, languages), .. extra]);
    }

    private static JsonElement BodyOf(object obj) => JsonSerializer.SerializeToElement(obj);

    private static object NewLanguage(string code) =>
        new { code, name = code, isDefault = false, enabled = false, sort = 90 };

    [Fact]
    public async Task A_create_locks_the_language_rows_inside_the_transaction_before_the_invariants_are_checked()
    {
        await _service.CreateAsync("language", BodyOf(NewLanguage("xx-A")));

        _calls.Should().Equal("lock:tran", "ensure:tran");
    }

    [Fact]
    public async Task An_update_locks_the_language_rows_before_the_invariants_are_checked()
    {
        var created = await _service.CreateAsync("language", BodyOf(NewLanguage("xx-B")));
        _calls.Clear();

        await _service.UpdateAsync("language", created["id"]!.ToString()!, BodyOf(new { name = "Renamed" }));

        _calls.Should().Equal("lock:tran", "ensure:tran");
    }

    [Fact]
    public async Task A_purge_locks_the_language_rows_before_the_invariants_are_checked()
    {
        var created = await _service.CreateAsync("language", BodyOf(NewLanguage("xx-C")));
        _calls.Clear();

        await _service.DeleteAsync("language", created["id"]!.ToString()!, purge: true);

        _calls.Should().Equal("lock:tran", "ensure:tran");
    }

    [Fact]
    public async Task Locking_the_rows_leaves_them_unchanged()
    {
        var before = await _reader.Queryable<Language>().OrderBy(l => l.Id).ToListAsync();
        var db = SqlSugarClientFactory.Create(_database.Options(), new TestCurrentUserAccessor(Guid.Empty));

        await ((ILanguageCollectionRules)new SqlSugarLanguageCollectionRules(db)).LockLanguageRowsAsync();

        var after = await _reader.Queryable<Language>().OrderBy(l => l.Id).ToListAsync();
        after.Should().BeEquivalentTo(before);
    }

    // The lock statement itself, run where the rules skip it: it must not change any column, the audit
    // timestamps included.
    [Fact]
    public async Task The_lock_statement_leaves_every_column_as_it_is()
    {
        var before = await _reader.Queryable<Language>().OrderBy(l => l.Id).ToListAsync();
        var db = SqlSugarClientFactory.Create(_database.Options(), new TestCurrentUserAccessor(Guid.Empty));

        var affected = await db.Updateable<Language>().SetColumns(l => new Language { Sort = l.Sort })
            .Where(l => true).ExecuteCommandAsync();

        affected.Should().Be(before.Count);
        (await _reader.Queryable<Language>().OrderBy(l => l.Id).ToListAsync()).Should().BeEquivalentTo(before);
    }

    // Writer A has created en-US and holds its transaction open after the check; writer B creates EN-us
    // meanwhile. B waits for A's row locks, then reads A's committed row and is refused as a duplicate.
    // Needs two concurrent transactions, which a single-writer SQLite rules out.
    [LiveOnlyFact("two concurrent transactions")]
    public async Task Case_variant_codes_created_at_the_same_time_commit_once()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writerA = Build(false, record: false, [new HoldCreate(held, release)]);
        var writerB = Build(false, record: false, []);

        var a = Task.Run(() => writerA.CreateAsync("language", BodyOf(NewLanguage("en-US"))));
        await held.Task.WaitAsync(Wait);
        var b = Task.Run(() => writerB.CreateAsync("language", BodyOf(NewLanguage("EN-us"))));
        await Task.Delay(TimeSpan.FromSeconds(1));
        release.SetResult();

        await a.WaitAsync(Wait);
        var loser = await Record.ExceptionAsync(() => b.WaitAsync(Wait));
        loser.Should().NotBeNull();
        StruoExceptionHandler.Map(loser!, true).Status.Should().Be(409);
        var rows = await _reader.Queryable<Language>().ToListAsync();
        rows.Count(l => string.Equals(l.Code, "en-US", StringComparison.OrdinalIgnoreCase)).Should().Be(1);
    }

    private sealed class HoldCreate(TaskCompletionSource held, TaskCompletionSource release) : IItemWriteInterceptor
    {
        public bool AppliesTo(string collection) =>
            string.Equals(collection, "language", StringComparison.OrdinalIgnoreCase);

        public async Task InTransactionAsync(ItemWriteContext context, CancellationToken ct)
        {
            held.TrySetResult();
            await release.Task.WaitAsync(Wait, ct);
        }
    }

    private sealed class RecordingRules(ILanguageCollectionRules inner, ISqlSugarClient db, List<string> calls)
        : ILanguageCollectionRules
    {
        public Task EnsureInvariantsAsync(CancellationToken ct = default)
        {
            calls.Add($"ensure:{(db.Ado.IsAnyTran() ? "tran" : "none")}");
            return inner.EnsureInvariantsAsync(ct);
        }

        public Task LockLanguageRowsAsync(CancellationToken ct = default)
        {
            calls.Add($"lock:{(db.Ado.IsAnyTran() ? "tran" : "none")}");
            return inner.LockLanguageRowsAsync(ct);
        }
    }
}
