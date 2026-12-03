// tests/Struo.Tests/Query/PurgeLoadTests.cs
using System.Reflection;
using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Application.Query;
using Struo.Domain.Auditing;
using Struo.Domain.Query;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Tests.Fixtures;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// The purge pipeline's reads: the Restrict check asks for one row, id-only reads project one column, and
/// an IN list longer than one chunk is split into chunks that share one row cap.
/// </summary>
public sealed class PurgeLoadTests : IDisposable
{
    private readonly ITestDatabase _database = TestBackend.CreateUnitDatabase();
    private readonly ISqlSugarClient _db;
    private readonly EntityRegistry _registry;
    private readonly RelationshipGraph _graph;
    private readonly CachedMetadataProvider _provider;
    private readonly List<string> _statements = [];

    public PurgeLoadTests()
    {
        _db = SqlSugarClientFactory.Create(_database.Options(), new TestCurrentUserAccessor(Guid.Empty));
        _db.CodeFirst.InitTables<FxArticle>();
        _db.CodeFirst.InitTables<FxArticleTranslation>();
        _db.CodeFirst.InitTables<FxTag>();
        _db.CodeFirst.InitTables<FxArticleTag>();
        _db.CodeFirst.InitTables<FxCategory>();
        _db.CodeFirst.InitTables<Struo.Infrastructure.Files.MediaFolder>();
        _db.CodeFirst.InitTables<Struo.Infrastructure.Files.File>();
        _db.CodeFirst.InitTables<Struo.Infrastructure.Files.FileTranslation>();
        _db.CodeFirst.InitTables<RestrictRef>();

        var types = new[]
        {
            typeof(FxArticle), typeof(FxCategory), typeof(FxTag), typeof(Struo.Infrastructure.Files.File),
            typeof(Struo.Infrastructure.Files.MediaFolder), typeof(RestrictRef),
        };
        var collections = MetadataScanner.ScanTypes(types);
        _provider = new CachedMetadataProvider(collections);
        _registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        _graph = new RelationshipGraph(collections, new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["fxArticle"] = typeof(FxArticle),
            ["fxCategory"] = typeof(FxCategory),
            ["fxTag"] = typeof(FxTag),
            ["file"] = typeof(Struo.Infrastructure.Files.File),
            ["mediafolder"] = typeof(Struo.Infrastructure.Files.MediaFolder),
            ["restrictRef"] = typeof(RestrictRef),
        });
        _db.Aop.OnLogExecuting = (sql, _) => _statements.Add(sql);
    }

    public void Dispose()
    {
        _database.Dispose();
        GC.SuppressFinalize(this);
    }

    private WhereInQueries NewQueries(int chunkSize) =>
        new(_db, _registry,
            new FilterTranslator(_db, _graph, _provider, _registry, new StruoQueryOptions()), chunkSize);

    private async Task<List<object>> InsertTagsAsync(int count)
    {
        var tags = Enumerable.Range(0, count)
            .Select(i => new FxTag { Id = Guid.CreateVersion7(), Name = $"t{i}" }).ToList();
        await _db.Insertable(tags).ExecuteCommandAsync();
        return tags.Select(t => (object)t.Id).ToList();
    }

    // ── the Restrict check asks for one row ─────────────────────────────────

    [Fact]
    public async Task The_restrict_check_requests_at_most_one_referencing_row()
    {
        var repo = ScriptedRepository.Create(nameof(IItemRepository.QueryWhereInFilteredAsync), [new RestrictRef()]);
        var pipeline = new ItemPurgePipeline(repo, _provider, _registry, _graph, _graph, null!);

        var act = () => pipeline.CheckRestrictAsync("fxCategory", Guid.NewGuid().ToString(), CancellationToken.None);

        await act.Should().ThrowAsync<RelationConflictException>();
        ScriptedRepository.MaxRowsRequested(repo).Should().Be(1);
    }

    // ── chunking ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Chunked_reads_return_every_row_across_chunks()
    {
        var ids = await InsertTagsAsync(12);
        _statements.Clear();

        var rows = await NewQueries(5).QueryEntityWhereInAsync(typeof(FxTag), nameof(FxTag.Id), ids);

        rows.Should().HaveCount(12);
        _statements.Should().HaveCount(3);
    }

    [Fact]
    public async Task The_row_cap_is_global_across_chunks()
    {
        var ids = await InsertTagsAsync(12);
        _statements.Clear();

        var rows = await NewQueries(5).QueryEntityWhereInAsync(typeof(FxTag), nameof(FxTag.Id), ids, maxRows: 7);

        rows.Should().HaveCount(7);
        _statements.Should().HaveCount(2);
    }

    [Fact]
    public async Task No_further_chunk_is_read_once_the_cap_is_reached()
    {
        var ids = await InsertTagsAsync(12);
        _statements.Clear();

        var rows = await NewQueries(5).QueryEntityWhereInAsync(typeof(FxTag), nameof(FxTag.Id), ids, maxRows: 5);

        rows.Should().HaveCount(5);
        _statements.Should().HaveCount(1);
    }

    [Fact]
    public async Task A_cap_of_one_more_than_the_limit_still_detects_overflow_across_chunks()
    {
        var ids = await InsertTagsAsync(12);

        var rows = await NewQueries(5).QueryWhereInFilteredAsync("fxTag", "id", ids, null, null, maxRows: 7 + 1);

        rows.Should().HaveCount(8);
    }

    [Fact]
    public async Task A_list_longer_than_the_default_chunk_returns_the_matching_rows()
    {
        var ids = await InsertTagsAsync(3);
        var values = Enumerable.Range(0, 2500).Select(_ => (object)Guid.NewGuid()).Concat(ids).ToList();

        var rows = await NewQueries(WhereInQueries.DefaultChunkSize).QueryWhereInAsync("fxTag", "id", values);

        rows.Cast<FxTag>().Select(t => t.Id).Should().BeEquivalentTo(ids.Cast<Guid>());
    }

    [Fact]
    public async Task Chunked_reads_do_not_count_a_repeated_value_twice()
    {
        var ids = await InsertTagsAsync(4);
        var values = ids.Concat(ids).Concat(ids).ToList();

        var rows = await NewQueries(3).QueryEntityWhereInAsync(typeof(FxTag), nameof(FxTag.Id), values);

        rows.Should().HaveCount(4);
    }

    // On a case-insensitive collation two values that differ only by case match one row, and when they fall in
    // different chunks both chunks return it. The fetch below plays that backend.
    [Fact]
    public async Task A_row_returned_by_two_chunks_is_returned_once()
    {
        var shared = new FxTag { Id = Guid.NewGuid(), Name = "shared" };
        var other = new FxTag { Id = Guid.NewGuid(), Name = "other" };
        object[] values = ["a", "A", "b"];

        var rows = await NewQueries(1).ChunkedAsync(
            values, null,
            (chunk, _) => Task.FromResult<IReadOnlyList<object>>(chunk[0] is "b" ? [other] : [shared]),
            row => ((FxTag)row).Id);

        rows.Should().Equal(shared, other);
    }

    // The second chunk returns rows the first already returned and, behind them, enough new ones. A chunk
    // asked only for what is left of the cap would return duplicates alone and leave the result short.
    [Fact]
    public async Task Duplicates_from_a_later_chunk_do_not_leave_the_capped_result_short()
    {
        var rows = Enumerable.Range(1, 4).Select(i => new FxTag { Id = Guid.NewGuid(), Name = $"t{i}" }).ToArray();
        object[] values = ["a", "b", "A", "c"];

        var result = await NewQueries(2).ChunkedAsync(
            values, 3,
            (chunk, take) => Task.FromResult<IReadOnlyList<object>>(
                (chunk[0] is "a" ? new[] { rows[0], rows[1] } : rows).Take(take!.Value).Cast<object>().ToList()),
            row => ((FxTag)row).Id);

        result.Should().Equal(rows[0], rows[1], rows[2]);
    }

    [Fact]
    public async Task A_value_returned_from_two_chunks_of_a_column_read_is_returned_once()
    {
        var id = Guid.NewGuid();
        object[] values = ["a", "A", "b"];

        var result = await NewQueries(1).ChunkedAsync(
            values, null, (_, _) => Task.FromResult<IReadOnlyList<object>>([id]), value => value);

        result.Should().Equal(id);
    }

    [Fact]
    public async Task Chunked_trashed_counts_add_up()
    {
        var categories = Enumerable.Range(0, 12)
            .Select(i => new FxCategory { Id = Guid.CreateVersion7(), Name = $"c{i}", DeletedAt = DateTime.UtcNow }).ToList();
        await _db.Insertable(categories).ExecuteCommandAsync();

        var count = await NewQueries(5).CountTrashedWhereInAsync(
            "fxCategory", "id", categories.Select(c => (object)c.Id).ToList());

        count.Should().Be(12);
    }

    // ── id-only projection ──────────────────────────────────────────────────

    [Fact]
    public async Task The_column_read_returns_the_selected_values_and_selects_one_column()
    {
        var tagId = Guid.NewGuid();
        var articles = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        await _db.Insertable(articles.Select(a => new FxArticleTag { Id = Guid.NewGuid(), ArticleId = a, TagId = tagId, Note = "n" }).ToList())
            .ExecuteCommandAsync();
        await _db.Insertable(new FxArticleTag { Id = Guid.NewGuid(), ArticleId = Guid.NewGuid(), TagId = Guid.NewGuid() })
            .ExecuteCommandAsync();
        _statements.Clear();

        var values = await NewQueries(2).QueryColumnWhereInAsync(
            typeof(FxArticleTag), nameof(FxArticleTag.TagId), [tagId], nameof(FxArticleTag.ArticleId), DeletedFilter.Exclude, default);

        values.Cast<Guid>().Should().BeEquivalentTo(articles);
        _statements.Should().OnlyContain(s => !s.Contains("note", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_column_read_skips_trashed_rows_unless_asked_for_them()
    {
        var live = new FxCategory { Id = Guid.CreateVersion7(), Name = "live", ParentId = Guid.Empty };
        var trashed = new FxCategory { Id = Guid.CreateVersion7(), Name = "trashed", ParentId = Guid.Empty, DeletedAt = DateTime.UtcNow };
        await _db.Insertable(new List<FxCategory> { live, trashed }).ExecuteCommandAsync();
        var queries = NewQueries(5);

        var liveOnly = await queries.QueryColumnWhereInAsync(
            typeof(FxCategory), nameof(FxCategory.ParentId), [Guid.Empty], nameof(FxCategory.Id), DeletedFilter.Exclude, default);
        var both = await queries.QueryColumnWhereInWithDeletedAsync(
            "fxCategory", "parentId", [Guid.Empty], nameof(FxCategory.Id));

        liveOnly.Should().Equal(live.Id);
        both.Cast<Guid>().Should().BeEquivalentTo([live.Id, trashed.Id]);
    }

    // ── a purge with more than one chunk of inbound junction rows ───────────

    [Fact]
    public async Task Purging_a_tag_with_more_than_a_thousand_junction_rows_removes_them_all()
    {
        using var h = PurgeIntegrityHarness.Create();
        var tagId = Guid.Parse(await h.CreateTagAsync("Many"));
        var otherTag = Guid.Parse(await h.CreateTagAsync("Other"));
        var liveArticle = await h.CreateArticleAsync(tags: [tagId]);
        var otherArticle = await h.CreateArticleAsync(tags: [otherTag]);
        var client = SqlSugarClientFactory.Create(h.Database.Options(), new TestCurrentUserAccessor(Guid.Empty));
        await client.Insertable(Enumerable.Range(0, 1200)
            .Select(i => new FxArticleTag { Id = Guid.CreateVersion7(), ArticleId = Guid.NewGuid(), TagId = tagId, Sort = i }).ToList())
            .ExecuteCommandAsync();

        (await h.Service.DeleteAsync("fxTag", tagId.ToString(), purge: true)).Should().BeTrue();

        (await client.Queryable<FxArticleTag>().Where(l => l.TagId == tagId).CountAsync()).Should().Be(0);
        (await client.Queryable<FxArticleTag>().Where(l => l.TagId == otherTag).CountAsync()).Should().Be(1);
        (await h.Repository.GetByIdAsync("fxArticle", liveArticle)).Should().NotBeNull();
        (await h.Repository.GetByIdAsync("fxArticle", otherArticle)).Should().NotBeNull();
    }

    /// <summary>An <see cref="IItemRepository"/> that answers one method with fixed rows and records the
    /// row cap it was asked for.</summary>
    private class ScriptedRepository : DispatchProxy
    {
        private string _method = "";
        private IReadOnlyList<object> _rows = [];
        private int? _maxRows;

        public static IItemRepository Create(string method, IReadOnlyList<object> rows)
        {
            var proxy = Create<IItemRepository, ScriptedRepository>();
            var self = (ScriptedRepository)(object)proxy;
            self._method = method;
            self._rows = rows;
            return proxy;
        }

        public static int? MaxRowsRequested(IItemRepository repo) => ((ScriptedRepository)(object)repo)._maxRows;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name != _method)
                throw new InvalidOperationException($"Unexpected call to {targetMethod.Name}.");
            _maxRows = args!.OfType<int?>().FirstOrDefault();
            return Task.FromResult(_rows);
        }
    }
}
