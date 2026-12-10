using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Application.Metadata;
using Struo.Application.Query;
using Struo.Application.Query.Write;
using Struo.Domain.Query;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Infrastructure.Security;
using Struo.Tests.Fixtures;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// The repository-level live suite, run on every configured live backend (PostgreSQL, SQL Server, MySQL,
/// MariaDB) in one run. Each backend gets one fresh database for this class, created on first use and
/// dropped at class teardown; a backend without a configured connection (env var or the Struo.Api
/// <c>Testing:*Connection</c> keys, see <see cref="LiveDatabases"/>) is reported as skipped for that case. The point is to catch the
/// "SQLite-green != backend-correct" class of bug (uuid vs text casts, bigint, the optimistic-concurrency
/// compare-and-swap) before it reaches a live deploy.
///
/// Run: dotnet test --filter FullyQualifiedName~LiveRepositoryTests
/// </summary>
[CollectionDefinition("LiveRepository", DisableParallelization = true)]
public sealed class LiveRepositoryCollectionDefinition { }

[Collection("LiveRepository")]
public sealed partial class LiveRepositoryTests : IClassFixture<RepositoryDatabases>, IDisposable
{
    // Source-generated regexes (SYSLIB1045): the "sqN_" nesting-prefix SubQueryConditional
    // allocates per Wrap() call (see Two_nesting_levels_compose_through_Wrap below).
    [GeneratedRegex(@"sq(\d+)_")]
    private static partial Regex SqPrefixWithGroupRegex();

    [GeneratedRegex(@"sq\d+_")]
    private static partial Regex SqPrefixRegex();

    public static TheoryData<string> Backends => LiveBackend.Names();

    private readonly RepositoryDatabases _databases;
    private LiveBackend _backend = LiveBackend.All[0];
    private string _conn = "";
    private ISqlSugarClient? _db;

    public LiveRepositoryTests(RepositoryDatabases databases) => _databases = databases;

    // LiveBackendTheory skips a backend without a configured connection, so a running case has one.
    private void Use(string backend)
    {
        _backend = LiveBackend.Get(backend);
        _conn = _databases.ConnectionFor(_backend);
    }

    private bool IsPostgres => _backend.Name == "PostgreSQL";

    private ISqlSugarClient CreateClient(Guid actor, TranslationSidecarIndexPolicy? policy = null) =>
        SqlSugarClientFactory.Create(
            new DatabaseOptions { DbType = _backend.Db, ConnectionString = _conn },
            new TestCurrentUserAccessor(actor), policy);

    private IItemRepository BuildRepo() => BuildRepoWithGraph().Repo;

    // Same wiring as BuildRepo(), but also returns the RelationshipGraph/options needed to drive
    // RelationExpander directly (self-relation N+1 check on the live backend).
    private (IItemRepository Repo, RelationshipGraph Graph, StruoQueryOptions Options)
        BuildRepoWithGraph()
    {
        _db = CreateClient(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));
        _db.CodeFirst.InitTables<FxCategory>();
        _db.Deleteable<FxCategory>().Where(x => true).ExecuteCommand(); // deterministic start

        var types = new[]
        {
            typeof(FxArticle), typeof(FxCategory), typeof(FxTag), typeof(Struo.Infrastructure.Files.File),
            typeof(Struo.Infrastructure.Files.MediaFolder),
        };
        var collections = MetadataScanner.ScanTypes(types);
        var provider = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors([typeof(FxArticle), typeof(FxCategory), typeof(FxTag)]));
        var collectionTypes = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["fxArticle"] = typeof(FxArticle), ["fxCategory"] = typeof(FxCategory),
            ["fxTag"] = typeof(FxTag), ["file"] = typeof(Struo.Infrastructure.Files.File),
            ["mediafolder"] = typeof(Struo.Infrastructure.Files.MediaFolder),
        };
        var graph = new RelationshipGraph(collections, collectionTypes);
        var options = new StruoQueryOptions();
        var repo = new SqlSugarItemRepository(_db, registry, graph, provider, options);
        return (repo, graph, options);
    }

    // Wires an ItemDeserializer against the SAME repo/graph BuildRepoWithGraph() just built, so the
    // create-binding allowlist tests below drive ItemDeserializer.DeserializeForCreate ->
    // SqlSugarItemRepository.CreateAsync, the pair ItemService.CreateAsync calls in production,
    // without the full ItemService.
    private (IItemRepository Repo, ItemDeserializer Deserializer, IMetadataProvider Provider)
        BuildRepoWithDeserializer()
    {
        var (repo, graph, _) = BuildRepoWithGraph();
        var types = new[] { typeof(FxArticle), typeof(FxCategory), typeof(FxTag) };
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var provider = new CachedMetadataProvider(MetadataScanner.ScanTypes(types));
        var deserializer = new ItemDeserializer(registry, graph, new RichTextCleaner(new GanssHtmlSanitizer()));
        return (repo, deserializer, provider);
    }

    // Schema-level probes need no repository/metadata wiring, only a client on this backend's database.
    private ISqlSugarClient BuildRawClient()
    {
        _db = CreateClient(Guid.Empty);
        return _db;
    }

    public void Dispose() => _db?.Dispose();

    // On real Postgres: non-page-aligned offset returns the exact window.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Offset_window_is_exact(string backend)
    {
        Use(backend);
        var repo = BuildRepo();
        for (var i = 0; i < 5; i++)
            await repo.CreateAsync("fxCategory", new FxCategory { Name = $"C{i}" });

        var q = new QueryModel(null, null, [new SortField("name", false)], 2, 1, null);
        var result = await repo.QueryAsync("fxCategory", q, []);
        result.Total.Should().Be(5);
        result.Rows.Select(r => ((FxCategory)r).Name).Should().Equal("C1", "C2");
    }

    // On real Postgres: compare-and-swap (WHERE id AND version=expected) rejects a stale update.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Stale_version_update_conflicts(string backend)
    {
        Use(backend);
        var repo = BuildRepo();
        var created = (FxCategory)await repo.CreateAsync("fxCategory", new FxCategory { Name = "A" });
        var id = created.Id.ToString();

        // First update: version 0 → 1.
        var reload1 = (FxCategory)(await repo.GetByIdAsync("fxCategory", id))!;
        reload1.Name = "B"; reload1.Version = 0;
        await repo.UpdateAsync("fxCategory", id, reload1);

        // Second writer still holds version 0 → conflict.
        var stale = (FxCategory)(await repo.GetByIdAsync("fxCategory", id))!;
        stale.Name = "C"; stale.Version = 0;
        var act = async () => await repo.UpdateAsync("fxCategory", id, stale);
        await act.Should().ThrowAsync<ConcurrencyConflictException>();
    }

    // uuid filter on real Postgres: filtering by the Guid PK must bind as uuid, not text (42883).
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Uuid_id_filter_round_trips(string backend)
    {
        Use(backend);
        var repo = BuildRepo();
        var created = (FxCategory)await repo.CreateAsync("fxCategory", new FxCategory { Name = "Findme" });
        var rows = await repo.QueryWhereInAsync("fxCategory", "id", [created.Id]);
        rows.Cast<FxCategory>().Select(c => c.Name).Should().Contain("Findme");
    }

    private static readonly System.Reflection.BindingFlags ReadPropFlags =
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance |
        System.Reflection.BindingFlags.IgnoreCase;

    private static object? ReadProp(object e, string name) => e.GetType().GetProperty(name, ReadPropFlags)?.GetValue(e);

    // Non-SQLite leg: category.parent (self-relation M2O) 6-level ancestor chain on
    // REAL Postgres — mirrors DeepNestingBatchingTests' SQLite batching invariant (one WhereIn
    // query per level, linear in depth) but drives SqlSugarItemRepository against Postgres, where
    // the Guid FK (uuid column) binding is the PG-specific risk (same concern as
    // Uuid_id_filter_round_trips above). Also asserts the expansion resolves the
    // correct ancestor 6 hops up the chain, not just the query count.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Six_level_selfrelation_parent_chain_is_linear_and_correct(string backend)
    {
        Use(backend);
        var (repo, graph, options) = BuildRepoWithGraph();

        // root -> A1 -> A2 -> A3 -> A4 -> A5 -> leaf: exactly 6 `parent` hops from leaf to root.
        var root = (FxCategory)await repo.CreateAsync("fxCategory", new FxCategory { Name = "PgRoot" });
        var prevId = root.Id;
        for (var lvl = 1; lvl <= 5; lvl++)
        {
            var node = (FxCategory)await repo.CreateAsync(
                "fxCategory", new FxCategory { Name = $"PgA{lvl}", ParentId = prevId });
            prevId = node.Id;
        }
        var leaf = (FxCategory)await repo.CreateAsync(
            "fxCategory", new FxCategory { Name = "PgLeaf", ParentId = prevId });

        var counter = new CountingItemRepository(repo);
        var expander = new RelationExpander(counter, graph, options);
        var parents = await repo.QueryWhereInAsync("fxCategory", "id", new object[] { leaf.Id });

        DeepSpec? deep = null;
        for (var i = 0; i < 6; i++)
            deep = new DeepSpec(new Dictionary<string, DeepRelationSpec>
            {
                ["parent"] = new DeepRelationSpec(null, null, deep)
            });

        counter.ResetCount();
        var result = await expander.ExpandAsync(
            "fxCategory", parents, deep!,
            new EntityAccessors(
                (_, entity, _) => new Dictionary<string, object?>
                {
                    ["id"] = ReadProp(entity, "id"), ["name"] = ReadProp(entity, "name")
                },
                entity => ReadProp(entity, "id")!,
                ReadProp));

        // Linear in depth on real Postgres: exactly 1 WhereIn query per level (6 total), not
        // exponential and not one-query-per-entity.
        counter.WhereInCalls.Should().Be(6);

        var ancestor = result[leaf.Id];
        for (var i = 0; i < 6; i++)
            ancestor = (Dictionary<string, object?>)ancestor["parent"]!;
        ancestor["name"].Should().Be("PgRoot"); // 6 hops up the chain lands exactly on root
    }

    // U3 primitive probe on real Postgres: the wrapped IN (SELECT …) conditional at the top level of a
    // Where list, a typed one-column projection (quoted column, uuid), and an apostrophe literal.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Subquery_conditional_primitive_works(string backend)
    {
        Use(backend);
        var (repo, _, _) = BuildRepoWithGraph();
        _db!.CodeFirst.InitTables<FxArticle>();

        var cat = (FxCategory)await repo.CreateAsync("fxCategory", new FxCategory { Name = "PgProbe O'Brien" });
        var other = (FxCategory)await repo.CreateAsync("fxCategory", new FxCategory { Name = "PgProbe other" });
        await repo.CreateAsync("fxArticle", new FxArticle { Status = "draft", CategoryId = cat.Id });
        await repo.CreateAsync("fxArticle", new FxArticle { Status = "draft", CategoryId = other.Id });

        var sel = (System.Linq.Expressions.Expression<Func<FxCategory, Guid>>)ColumnSelectorFactory.TypedSelector(typeof(FxCategory), "Id");
        var sub = _db.Queryable<FxCategory>()
            .Where(new List<IConditionalModel> { new ConditionalModel { FieldName = "Name", ConditionalType = ConditionalType.Equal, FieldValue = "PgProbe O'Brien" } })
            .Select(sel).ToSql();
        var col = _db.EntityMaintenance.GetDbColumnName<FxArticle>("CategoryId");
        var q = _db.Queryable<FxArticle>().Where(new List<IConditionalModel> { SubQueryConditional.Wrap(SubQueryKind.In, col, sub) });

        q.ToSql().Key.Should().NotContain("N'");
        (await q.ToListAsync()).Should().ContainSingle().Which.CategoryId.Should().Be(cat.Id);
    }

    // U3 primitive probe: reproduces the exact collision the fix targets, on real Postgres. An outer
    // ConditionalModel and an inner (wrapped) subquery both filter FxCategory.Name at conditional-list
    // index 0, in ONE plain top-level list — NOT inside a ConditionalCollections OR group, whose
    // members get a 1000-offset index and so never actually collide with a plain list's own naming.
    // The premise is enforced, not just commented: the outer leaf's own generated parameter name,
    // built standalone exactly as it will be built inside the real combined list below, is asserted
    // equal to the inner subquery's pre-rename parameter name. Categories only — no FxArticle needed.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Subquery_conditional_parameters_do_not_collide(string backend)
    {
        Use(backend);
        BuildRepoWithGraph(); // establishes _db against the disposable test DB (Category only)

        var tech = new FxCategory { Id = Guid.NewGuid(), Name = "PgCollide Tech" };
        var news = new FxCategory { Id = Guid.NewGuid(), Name = "PgCollide News" };
        _db!.Insertable(new[] { tech, news }).ExecuteCommand();

        var idCol = _db.EntityMaintenance.GetDbColumnName<FxCategory>("Id");
        var sel = (System.Linq.Expressions.Expression<Func<FxCategory, Guid>>)ColumnSelectorFactory.TypedSelector(typeof(FxCategory), "Id");

        KeyValuePair<string, List<SugarParameter>> CategoryIdsNamed(string name) =>
            _db.Queryable<FxCategory>()
                .Where(new List<IConditionalModel> { new ConditionalModel { FieldName = "Name", ConditionalType = ConditionalType.Equal, FieldValue = name } })
                .Select(sel).ToSql();
        ConditionalModel OuterNameLeaf(string name) => new() { FieldName = "Name", ConditionalType = ConditionalType.Equal, FieldValue = name };

        // Enforce the premise: the outer leaf and the inner subquery's own filter are each index-0 of
        // their own plain top-level list, so SqlSugar assigns them the SAME generated name pre-rename.
        var outerStandalone = _db.Queryable<FxCategory>().Where(new List<IConditionalModel> { OuterNameLeaf("PgCollide Tech") }).ToSql();
        var innerSubTech = CategoryIdsNamed("PgCollide Tech");
        outerStandalone.Value.Select(p => p.ParameterName).Should().BeEquivalentTo(
            innerSubTech.Value.Select(p => p.ParameterName),
            "the outer leaf and the inner subquery are each index-0 of their own plain top-level list, so SqlSugar assigns them the same generated name before renaming");

        // Positive: FxCategory.Name = 'PgCollide Tech' AND Id IN (SELECT Id FROM fx_categories WHERE Name = 'PgCollide Tech') -> Tech only.
        var condTech = SubQueryConditional.Wrap(SubQueryKind.In, idCol, innerSubTech);
        var qPositive = _db.Queryable<FxCategory>().Where(new List<IConditionalModel> { OuterNameLeaf("PgCollide Tech"), condTech });
        qPositive.ToSql().Key.Should().NotContain("N'");
        (await qPositive.ToListAsync()).Should().ContainSingle().Which.Name.Should().Be("PgCollide Tech");

        // Negative: same outer leaf, but the inner subquery now filters 'PgCollide News'. If the outer
        // value had clobbered the inner one (the actual collision symptom), this would still spuriously
        // match Tech; it must instead return ZERO rows.
        var condNews = SubQueryConditional.Wrap(SubQueryKind.In, idCol, CategoryIdsNamed("PgCollide News"));
        var qNegative = _db.Queryable<FxCategory>().Where(new List<IConditionalModel> { OuterNameLeaf("PgCollide Tech"), condNews });
        (await qNegative.ToListAsync()).Should().BeEmpty();
    }

    // Mirrors Two_nesting_levels_compose_through_Wrap on a live backend, categories only: an outer
    // FxCategory.Name = 'X' leaf sits in the SAME top-level list as a wrapped subquery whose own filter
    // is ALSO FxCategory.Name = 'X' (self-referencing on Id), one level further wrapped again — proving
    // composition through Wrap works at nesting depth 2 with two distinct parameter prefixes, on PG.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Two_nesting_levels_compose_through_Wrap(string backend)
    {
        Use(backend);
        BuildRepoWithGraph(); // establishes _db against the disposable test DB (Category only)

        var x = new FxCategory { Id = Guid.NewGuid(), Name = "PgNest X" };
        var other = new FxCategory { Id = Guid.NewGuid(), Name = "PgNest Other" };
        _db!.Insertable(new[] { x, other }).ExecuteCommand();

        var idCol = _db.EntityMaintenance.GetDbColumnName<FxCategory>("Id");
        var sel = (System.Linq.Expressions.Expression<Func<FxCategory, Guid>>)ColumnSelectorFactory.TypedSelector(typeof(FxCategory), "Id");

        KeyValuePair<string, List<SugarParameter>> CategoryIdsNamed(string name) =>
            _db.Queryable<FxCategory>()
                .Where(new List<IConditionalModel> { new ConditionalModel { FieldName = "Name", ConditionalType = ConditionalType.Equal, FieldValue = name } })
                .Select(sel).ToSql();

        // Level 2 (innermost): SELECT id FROM fx_categories WHERE name = 'PgNest X'
        var level2Wrapped = SubQueryConditional.Wrap(SubQueryKind.In, idCol, CategoryIdsNamed("PgNest X"));

        // Level 1 (middle): SELECT id FROM fx_categories WHERE name = 'PgNest X' AND id IN (level 2)
        var level1 = _db.Queryable<FxCategory>()
            .Where(new List<IConditionalModel>
            {
                new ConditionalModel { FieldName = "Name", ConditionalType = ConditionalType.Equal, FieldValue = "PgNest X" },
                level2Wrapped,
            })
            .Select(sel).ToSql();
        var level1Wrapped = SubQueryConditional.Wrap(SubQueryKind.In, idCol, level1);

        // Outer: FxCategory.Name = 'PgNest X' AND FxCategory.Id IN (level 1) — same top-level list.
        var q = _db.Queryable<FxCategory>().Where(new List<IConditionalModel>
        {
            new ConditionalModel { FieldName = "Name", ConditionalType = ConditionalType.Equal, FieldValue = "PgNest X" },
            level1Wrapped,
        });
        var final = q.ToSql();

        final.Key.Should().NotContain("N'");
        var prefixes = SqPrefixWithGroupRegex().Matches(final.Key).Select(m => m.Groups[1].Value).Distinct().ToList();
        prefixes.Should().HaveCount(2, "two independent Wrap() calls (level2->level1, level1->outer) each allocate their own prefix");
        var doublyPrefixedName = final.Value.Select(p => p.ParameterName).Single(n => SqPrefixRegex().Count(n) == 2);
        final.Key.Should().Contain(doublyPrefixedName);

        (await q.ToListAsync()).Should().ContainSingle().Which.Id.Should().Be(x.Id);
    }

    // Task 4 relation-filter pushdown, on real Postgres: A1's two assertions (dotted each-exists vs
    // _some same-row bind), _none on O2M/M2O, _junction same-row bind, and apostrophe escaping — the
    // SqlSugarItemRepository-level scenarios SubqueryPushdownTests already covers on SQLite, replayed
    // against PostgreSQL (uuid FK typing, lowercase quoted identifiers, no N' national-string prefix).
    // Uses SubqueryPushdownHarness's fixture types directly, InitTables'd here and DropTable'd at the
    // end (GuardDisposableDatabase refuses a non-"test" database first).
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Pushdown_some_none_and_junction(string backend)
    {
        Use(backend);
        _db = CreateClient(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));
        foreach (var t in SubqueryPushdownHarness.Types) _db.CodeFirst.InitTables(t);
        // Deterministic start (FK-safe order), in case a previous run was interrupted before DropTable.
        _db.Deleteable<SqProductLabel>().Where(x => true).ExecuteCommand();
        _db.Deleteable<SqProductSoftLabel>().Where(x => true).ExecuteCommand();
        _db.Deleteable<SqProperty>().Where(x => true).ExecuteCommand();
        _db.Deleteable<SqProduct>().Where(x => true).ExecuteCommand();
        _db.Deleteable<SqLabel>().Where(x => true).ExecuteCommand();
        _db.Deleteable<SqSoftLabel>().Where(x => true).ExecuteCommand();
        _db.Deleteable<SqCategory>().Where(x => true).ExecuteCommand();

        try
        {
            var collections = MetadataScanner.ScanTypes(SubqueryPushdownHarness.Types);
            var metadata = new CachedMetadataProvider(collections);
            var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(SubqueryPushdownHarness.Types));
            var graph = new RelationshipGraph(collections, new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
            {
                ["sqCategory"] = typeof(SqCategory), ["sqProduct"] = typeof(SqProduct), ["sqProperty"] = typeof(SqProperty),
                ["sqLabel"] = typeof(SqLabel), ["sqProductLabel"] = typeof(SqProductLabel),
                ["sqSoftLabel"] = typeof(SqSoftLabel), ["sqProductSoftLabel"] = typeof(SqProductSoftLabel),
            });
            var options = new StruoQueryOptions();
            var repo = new SqlSugarItemRepository(_db, registry, graph, metadata, options);
            var translator = new FilterTranslator(_db, graph, metadata, registry, options);

            var tech = new SqCategory { Id = Guid.NewGuid(), Name = "PgTech" };
            var archive = new SqCategory { Id = Guid.NewGuid(), Name = "PgArchive" };
            _db.Insertable(new[] { tech, archive }).ExecuteCommand();

            var cross = new SqProduct { Id = Guid.NewGuid(), Name = "pgcross", CategoryId = tech.Id };
            var same = new SqProduct { Id = Guid.NewGuid(), Name = "pgsame", CategoryId = archive.Id };
            var noProps = new SqProduct { Id = Guid.NewGuid(), Name = "pgbare", CategoryId = tech.Id };
            var noCat = new SqProduct { Id = Guid.NewGuid(), Name = "pgnocat", CategoryId = null };
            _db.Insertable(new[] { cross, same, noProps, noCat }).ExecuteCommand();
            _db.Insertable(new[]
            {
                new SqProperty { Id = Guid.NewGuid(), ProductId = cross.Id, Code = "vds-v", ValueNum = 20 },
                new SqProperty { Id = Guid.NewGuid(), ProductId = cross.Id, Code = "ptot-w", ValueNum = 100 },
                new SqProperty { Id = Guid.NewGuid(), ProductId = same.Id, Code = "vds-v", ValueNum = 80 },
                new SqProperty { Id = Guid.NewGuid(), ProductId = noCat.Id, Code = "o'neil", ValueNum = 1 },
            }).ExecuteCommand();
            var guide = new SqLabel { Id = Guid.NewGuid(), Name = "PgGuide" };
            var misc = new SqLabel { Id = Guid.NewGuid(), Name = "PgMisc" };
            _db.Insertable(new[] { guide, misc }).ExecuteCommand();
            _db.Insertable(new[]
            {
                new SqProductLabel { Id = Guid.NewGuid(), ProductId = cross.Id, LabelId = guide.Id, Note = "hero" },
                new SqProductLabel { Id = Guid.NewGuid(), ProductId = same.Id, LabelId = guide.Id, Note = "plain" },
                new SqProductLabel { Id = Guid.NewGuid(), ProductId = same.Id, LabelId = misc.Id, Note = "hero" },
            }).ExecuteCommand();

            async Task<List<Guid>> IdsAsync(FilterNode filter)
            {
                var q = new QueryModel(null, filter, [], 100, 0, null);
                var r = await repo.QueryAsync("sqProduct", q, ["name"]);
                return r.Rows.Cast<SqProduct>().Select(p => p.Id).ToList();
            }

            // A1a: dotted path — each-exists, matches across two different rows' own properties.
            (await IdsAsync(new LogicalFilter(LogicalOperator.And,
                [
                    new ComparisonFilter("properties.code", QueryOperator.Eq, "vds-v"),
                    new ComparisonFilter("properties.valueNum", QueryOperator.Gte, 60),
                ])))
                .Should().BeEquivalentTo([cross.Id, same.Id]);

            // A1b: _some — binds both conditions to the SAME related row.
            (await IdsAsync(new RelationPredicateFilter("properties", RelationQuantifier.Some,
                new LogicalFilter(LogicalOperator.And,
                [
                    new ComparisonFilter("code", QueryOperator.Eq, "vds-v"),
                    new ComparisonFilter("valueNum", QueryOperator.Gte, 60),
                ]))))
                .Should().BeEquivalentTo([same.Id]);

            // _none on O2M: parents with no related rows are included.
            (await IdsAsync(new RelationPredicateFilter(
                "properties", RelationQuantifier.None, new ComparisonFilter("code", QueryOperator.Eq, "vds-v"))))
                .Should().BeEquivalentTo([noProps.Id, noCat.Id]);

            // _none on M2O: null foreign keys are included.
            (await IdsAsync(new RelationPredicateFilter(
                "category", RelationQuantifier.None, new ComparisonFilter("name", QueryOperator.Eq, "PgTech"))))
                .Should().BeEquivalentTo([same.Id, noCat.Id]);

            // _junction: target and junction condition bound to the same link.
            (await IdsAsync(new RelationPredicateFilter("labels", RelationQuantifier.Some,
                new LogicalFilter(LogicalOperator.And,
                [
                    new ComparisonFilter("name", QueryOperator.Eq, "PgGuide"),
                    new ComparisonFilter("_junction.note", QueryOperator.Eq, "hero"),
                ]))))
                .Should().BeEquivalentTo([cross.Id]);

            // Apostrophe in the inner value is escaped, not a syntax error.
            (await IdsAsync(new RelationPredicateFilter(
                "properties", RelationQuantifier.Some, new ComparisonFilter("code", QueryOperator.Eq, "o'neil"))))
                .Should().BeEquivalentTo([noCat.Id]);

            // _or over two relation conditions composes (fix round 1: merged into ONE conditional so no
            // ConditionalCollections ever holds two adjacent SqlSugar ICustomConditionalFunc entries).
            (await IdsAsync(new LogicalFilter(LogicalOperator.Or,
                [
                    new RelationPredicateFilter("labels", RelationQuantifier.Some, new ComparisonFilter("name", QueryOperator.Eq, "PgGuide")),
                    new ComparisonFilter("category.name", QueryOperator.Eq, "PgArchive"),
                ])))
                .Should().BeEquivalentTo([cross.Id, same.Id]);
            (await IdsAsync(new LogicalFilter(LogicalOperator.Or,
                [
                    new RelationPredicateFilter("labels", RelationQuantifier.None, new ComparisonFilter("name", QueryOperator.Eq, "PgGuide")),
                    new ComparisonFilter("category.name", QueryOperator.Eq, "PgArchive"),
                ])))
                .Should().BeEquivalentTo([same.Id, noProps.Id, noCat.Id]);

            // _or whose children are ALL subqueries (no scalar sibling) — the ConditionalCollections
            // ends up with exactly one merged entry.
            (await IdsAsync(new LogicalFilter(LogicalOperator.Or,
                [
                    new ComparisonFilter("category.name", QueryOperator.Eq, "PgTech"),
                    new ComparisonFilter("labels.name", QueryOperator.Eq, "PgMisc"),
                ])))
                .Should().BeEquivalentTo([cross.Id, noProps.Id, same.Id]);

            // No SQL Server-style N'...' national-string prefix anywhere in the generated SQL.
            var noneConds = translator.Translate("sqProduct",
                new RelationPredicateFilter("properties", RelationQuantifier.None, new ComparisonFilter("code", QueryOperator.Eq, "x")),
                null, null, [], null);
            _db.Queryable<SqProduct>().Where(noneConds).ToSql().Key.Should().NotContain("N'");

            var m2mConds = translator.Translate(
                "sqProduct", new ComparisonFilter("labels.name", QueryOperator.Eq, "PgGuide"), null, null, [], null);
            _db.Queryable<SqProduct>().Where(m2mConds).ToSql().Key.Should().NotContain("N'");

            var orConds = translator.Translate("sqProduct", new LogicalFilter(LogicalOperator.Or,
                [
                    new ComparisonFilter("category.name", QueryOperator.Eq, "PgTech"),
                    new ComparisonFilter("labels.name", QueryOperator.Eq, "PgMisc"),
                ]), null, null, [], null);
            _db.Queryable<SqProduct>().Where(orConds).ToSql().Key.Should().NotContain("N'");
        }
        finally
        {
            foreach (var name in new[] { "sq_product_soft_labels", "sq_soft_labels", "sq_product_labels", "sq_properties", "sq_products", "sq_labels", "sq_categories" })
                try { if (_db.DbMaintenance.IsAnyTable(name, false)) _db.DbMaintenance.DropTable(name); }
                catch { /* best-effort cleanup */ }
        }
    }

    // Task 8, live PG: a two-hop self-relation dotted filter (category.parent.name) with a
    // deliberately wide sibling set at the walk-back hop is answered as a correlated
    // SQL subquery (IN (SELECT …)) on real Postgres, and querying with those conditionals returns
    // exactly the matching children.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Wide_dotted_filter_is_answered_in_sql(string backend)
    {
        Use(backend);
        var (repo, graph, options) = BuildRepoWithGraph();

        var stamp = "PgCapWide" + Guid.NewGuid().ToString("N")[..8];
        var parent = (FxCategory)await repo.CreateAsync("fxCategory", new FxCategory { Name = $"PgCapWideParent-{stamp}" });
        var children = new List<FxCategory>();
        for (var i = 0; i < 4; i++)
            children.Add((FxCategory)await repo.CreateAsync(
                "fxCategory", new FxCategory { Name = $"PgCapWide-p{i}-{stamp}", ParentId = parent.Id }));

        var types = new[] { typeof(FxArticle), typeof(FxCategory), typeof(FxTag) };
        var collections = MetadataScanner.ScanTypes(types);
        var metadata = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var translator = new FilterTranslator(_db!, graph, metadata, registry, options);

        var conds = translator.Translate(
            "fxCategory", new ComparisonFilter("parent.name", QueryOperator.Contains, stamp), null, null, [], null);
        var sql = _db!.Queryable<FxCategory>().Where(conds).ToSql();
        sql.Key.Should().Contain("IN (SELECT");
        sql.Key.Should().NotContain("N'");

        var rows = await _db.Queryable<FxCategory>().Where(conds).ToListAsync();
        rows.Select(c => c.Id).Should().BeEquivalentTo(children.Select(c => c.Id));
    }

    // Task 6, live PG: the translation-sidecar subquery's own shape — fx_article_translations has a
    // `long` identity PK (Id) and projects a `uuid` FK (FxArticleId) that the outer article query
    // compares its own uuid `id` column against. This is the SQLite-green/Postgres-risky combination
    // AGENTS.md calls out for FK typing (see Uuid_id_filter_round_trips above): a
    // long-keyed sidecar table projecting a uuid column into an outer IN (SELECT …) must still bind
    // that column as uuid, not text, on real Postgres.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Translatable_leaf_subquery_binds_uuid_fk(string backend)
    {
        Use(backend);
        var (repo, _, _) = BuildRepoWithGraph();
        _db!.CodeFirst.InitTables<FxArticle>();
        _db.CodeFirst.InitTables<FxArticleTranslation>();
        _db.Deleteable<FxArticleTranslation>().Where(x => true).ExecuteCommand();
        _db.Deleteable<FxArticle>().Where(x => true).ExecuteCommand();

        var stamp = "PgTr" + Guid.NewGuid().ToString("N")[..6];
        var hit = (FxArticle)await repo.CreateAsync("fxArticle", new FxArticle { Status = "draft" });
        var miss = (FxArticle)await repo.CreateAsync("fxArticle", new FxArticle { Status = "draft" });
        _db.Insertable(new FxArticleTranslation { FxArticleId = hit.Id, Locale = "en", Title = stamp + "-en" }).ExecuteCommand();
        _db.Insertable(new FxArticleTranslation { FxArticleId = miss.Id, Locale = "en", Title = "other-" + stamp }).ExecuteCommand();

        var types = new[] { typeof(FxArticle), typeof(FxCategory), typeof(FxTag) };
        var collections = MetadataScanner.ScanTypes(types);
        var metadata = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var graph = new RelationshipGraph(collections, new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["fxArticle"] = typeof(FxArticle), ["fxCategory"] = typeof(FxCategory), ["fxTag"] = typeof(FxTag),
        });
        var translator = new FilterTranslator(_db, graph, metadata, registry, new StruoQueryOptions());

        var conds = translator.Translate(
            "fxArticle", new ComparisonFilter("title", QueryOperator.Eq, stamp + "-en"), null, null, [], "en");
        var sql = _db.Queryable<FxArticle>().Where(conds).ToSql();
        sql.Key.Should().Contain("fx_article_translations");
        sql.Key.Should().NotContain("N'");

        var rows = await _db.Queryable<FxArticle>().Where(conds).ToListAsync();
        rows.Should().ContainSingle().Which.Id.Should().Be(hit.Id);
    }

    // The create-binding allowlist (bf04229, ItemDeserializer.DeserializeForCreate) on real Postgres. Once a
    // client-supplied "id" is stripped from the body, the entity reaches
    // SqlSugarItemRepository.CreateAsync with Id == Guid.Empty — exactly the condition that makes it
    // mint a Guid.CreateVersion7() id (SqlSugarItemRepository.CreateAsync). Doing this TWICE with the SAME
    // client-supplied id and asserting two DIFFERENT minted ids is the point: a single create can't
    // tell "minted a fresh id" apart from "silently inserted the all-zero uuid", since either way the
    // row's id would just come back as something other than the client's Guid.Empty-adjacent value
    // read alone. If minting silently failed to run on Postgres, the first create would insert the
    // literal zero uuid and the second would collide on the primary key and throw, never reaching the
    // final assertion below.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Create_binding_allowlist_mints_distinct_ids_for_a_repeated_client_supplied_id(string backend)
    {
        Use(backend);
        var (repo, deserializer, provider) = BuildRepoWithDeserializer();
        var meta = provider.GetCollection("fxCategory")!;
        var clientId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var body = JsonDocument.Parse($$"""{"id":"{{clientId}}","name":"PgAllowlistId"}""").RootElement;

        var first = (FxCategory)await repo.CreateAsync("fxCategory", deserializer.DeserializeForCreate("fxCategory", body, meta));
        var second = (FxCategory)await repo.CreateAsync("fxCategory", deserializer.DeserializeForCreate("fxCategory", body, meta));

        first.Id.Should().NotBe(clientId);
        second.Id.Should().NotBe(clientId);
        second.Id.Should().NotBe(first.Id,
            "two mints off the same stripped Guid.Empty must be distinct; if minting silently failed, " +
            "the all-zero uuid would insert once and the second create would throw a PK collision " +
            "instead of reaching this assertion");
    }

    // Companion to the id-minting test above: a declared ManyToOne FK (FxCategory.ParentId, a uuid
    // column on Postgres) must still bind through the create allowlist and persist. Guid/uuid FK
    // binding is this suite's own catalogued PG-specific risk class — see
    // Uuid_id_filter_round_trips and
    // Six_level_selfrelation_parent_chain_is_linear_and_correct above — and the same risk
    // ItemServiceCreateBindingTests.Create_still_sets_a_declared_many_to_one_foreign_key already flags
    // (on SQLite) as the reason that regression guard exists.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Create_binding_allowlist_still_persists_a_declared_manytoone_fk(string backend)
    {
        Use(backend);
        var (repo, deserializer, provider) = BuildRepoWithDeserializer();
        var meta = provider.GetCollection("fxCategory")!;

        var parentBody = JsonDocument.Parse("""{"name":"PgAllowlistFkParent"}""").RootElement;
        var parent = (FxCategory)await repo.CreateAsync(
            "fxCategory", deserializer.DeserializeForCreate("fxCategory", parentBody, meta));

        var childBody = JsonDocument.Parse(
            "{\"name\":\"PgAllowlistFkChild\",\"parentId\":\"" + parent.Id + "\"}").RootElement;
        var child = (FxCategory)await repo.CreateAsync(
            "fxCategory", deserializer.DeserializeForCreate("fxCategory", childBody, meta));

        var reloaded = (FxCategory)(await repo.GetByIdAsync("fxCategory", child.Id.ToString()))!;
        reloaded.ParentId.Should().Be(parent.Id);
    }

    // The credential-write audit path on real Postgres. SqlSugarUserAccountStore's mutators are
    // column-scoped SetColumns updates that chain UpdatedAt/UpdatedBy/Version + 1, and two of the
    // values written are NULL (a system actor's UpdatedBy, and AccessToken on revoke). An untyped null
    // parameter is sent to Npgsql as text, which PG rejects against uuid/varchar columns (42804) —
    // exactly the divergence SQLite hides, since it ignores the distinction. This asserts all three
    // mutators round-trip on PG, including the null cases.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task User_credential_writes_stamp_audit_and_bump_version(string backend)
    {
        Use(backend);
        BuildRepoWithGraph();                       // establishes _db against the disposable test DB
        _db!.CodeFirst.InitTables<Struo.Infrastructure.Identity.User>();

        var store = new Struo.Infrastructure.Identity.SqlSugarUserAccountStore(_db);
        var actor = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var email = $"pg-cred-{Guid.CreateVersion7():N}@struo.test";

        var id = await store.CreateAsync(email, "enc:initial", "PG Cred Target");
        (await store.ExistsAsync(id)).Should().BeTrue();
        (await store.FindProfileAsync(id))!.Email.Should().Be(email);

        Struo.Infrastructure.Identity.User Load() =>
            _db!.Queryable<Struo.Infrastructure.Identity.User>().Where(u => u.Id == id).First();

        var created = Load();

        (await store.SetPasswordAsync(id, "enc:rotated", actor, DateTime.UtcNow)).Should().BeTrue();
        var afterPassword = Load();
        afterPassword.Password.Should().Be("enc:rotated");
        afterPassword.Version.Should().Be(created.Version + 1);
        afterPassword.UpdatedBy.Should().Be(actor);

        (await store.SetAccessTokenAsync(id, "token-hash", actor, DateTime.UtcNow)).Should().BeTrue();
        var afterIssue = Load();
        afterIssue.AccessToken.Should().Be("token-hash");
        afterIssue.AccessTokenCreatedAt.Should().NotBeNull();
        afterIssue.AccessTokenLastUsedAt.Should().BeNull("SetAccessTokenAsync writes a typed NULL here");
        afterIssue.Version.Should().Be(afterPassword.Version + 1);

        var credentials = new Struo.Infrastructure.Identity.SqlSugarUserCredentialStore(_db);
        await credentials.TouchAccessTokenLastUsedAsync(id, DateTime.UtcNow);
        Load().AccessTokenLastUsedAt.Should().NotBeNull("the token has been used before it is revoked");

        // Both null-valued columns in one statement: AccessToken (varchar) and UpdatedBy (uuid).
        (await store.ClearAccessTokenAsync(id, actor: null, DateTime.UtcNow)).Should().BeTrue();
        var afterRevoke = Load();
        afterRevoke.AccessToken.Should().BeNull();
        afterRevoke.AccessTokenCreatedAt.Should().BeNull("revoking the token clears when it was issued");
        afterRevoke.AccessTokenLastUsedAt.Should().BeNull("revoking the token clears when it was last used");
        afterRevoke.UpdatedBy.Should().BeNull("a system actor writes a typed NULL uuid, not PG error 42804");
        afterRevoke.Version.Should().Be(afterIssue.Version + 1);

        // A password change revokes the token in the same UPDATE: Password and a typed NULL AccessToken.
        (await store.SetAccessTokenAsync(id, "token-hash-2", actor, DateTime.UtcNow)).Should().BeTrue();
        await credentials.TouchAccessTokenLastUsedAsync(id, DateTime.UtcNow);
        var beforeRotate = Load();
        beforeRotate.AccessTokenCreatedAt.Should().NotBeNull();
        beforeRotate.AccessTokenLastUsedAt.Should().NotBeNull();
        (await store.SetPasswordAsync(id, "enc:rotated-again", actor, DateTime.UtcNow)).Should().BeTrue();
        var afterRotate = Load();
        afterRotate.Password.Should().Be("enc:rotated-again");
        afterRotate.AccessToken.Should().BeNull("SetPasswordAsync revokes the access token");
        afterRotate.AccessTokenCreatedAt.Should().BeNull("a password change clears when the token was issued");
        afterRotate.AccessTokenLastUsedAt.Should().BeNull("a password change clears when the token was last used");
        afterRotate.Version.Should().Be(beforeRotate.Version + 1, "one UPDATE, one version bump");

        // Unknown id reports false rather than throwing, so the controllers' 404 stays correct.
        (await store.SetPasswordAsync(Guid.CreateVersion7(), "enc:x", actor, DateTime.UtcNow))
            .Should().BeFalse();

        _db.Deleteable<Struo.Infrastructure.Identity.User>().Where(u => u.Id == id).ExecuteCommand();
    }

    // A5: 只標 IsJson、無 [CmsField]/[ColumnShape]/ColumnDataType 的欄位，必須能容納整個清單（PG 上是 text 而非 varchar(1)）。
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public void Bare_IsJson_column_holds_a_list_and_round_trips(string backend)
    {
        Use(backend);
        var db = BuildRawClient();
        try
        {
            if (db.DbMaintenance.IsAnyTable("ddl_closeout_isjson_probe", false))
                db.DbMaintenance.DropTable("ddl_closeout_isjson_probe");
            db.CodeFirst.InitTables<DdlCloseoutIsJsonProbe>();

            // Backend-specific catalog check; the round trip below runs everywhere (varchar(1) cannot hold it).
            if (IsPostgres)
            {
                var dataType = db.Ado.GetString(
                    "SELECT data_type FROM information_schema.columns WHERE table_name = 'ddl_closeout_isjson_probe' AND column_name = 'tags'");
                dataType.Should().Be("text");
            }

            db.Insertable(new DdlCloseoutIsJsonProbe { Tags = ["alpha", "beta", "gamma"] }).ExecuteCommand();
            db.Queryable<DdlCloseoutIsJsonProbe>().First()!.Tags.Should().Equal("alpha", "beta", "gamma");
        }
        finally
        {
            try { if (db.DbMaintenance.IsAnyTable("ddl_closeout_isjson_probe", false)) db.DbMaintenance.DropTable("ddl_closeout_isjson_probe"); }
            catch { /* best-effort cleanup */ }
        }
    }

    // A6: FileTranslation 不再手寫 UniqueGroupNameList；帶 policy 的 client 建表後，必須有覆蓋 (fileid, locale) 的 UNIQUE。
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public void Sidecar_unique_index_is_derived_without_hand_written_attributes(string backend)
    {
        Use(backend);
        var policy = TranslationSidecarIndexPolicy.FromMetadata(
            MetadataScanner.ScanTypes([typeof(Struo.Infrastructure.Files.File), typeof(Struo.Infrastructure.Files.MediaFolder)]));
        _db = CreateClient(Guid.Empty, policy);
        var db = _db;
        try
        {
            var sidecar = db.EntityMaintenance.GetTableName<Struo.Infrastructure.Files.FileTranslation>();
            if (db.DbMaintenance.IsAnyTable(sidecar, false))
                db.DbMaintenance.DropTable(sidecar);
            db.CodeFirst.InitTables<Struo.Infrastructure.Files.FileTranslation>();

            db.DbMaintenance.GetIndexList(sidecar)
                .Should().Contain(n => n.Equals($"Index_{sidecar}_FileId_Locale_Unique", StringComparison.OrdinalIgnoreCase),
                    "SqlSugar names the derived unique index after the table and its key columns");

            if (IsPostgres)
            {
                var indexDefs = db.Ado.SqlQuery<string>($"SELECT indexdef FROM pg_indexes WHERE tablename = '{sidecar}'");
                indexDefs.Should().Contain(d =>
                    d.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)
                    && d.Contains("fileid", StringComparison.OrdinalIgnoreCase)
                    && d.Contains("locale", StringComparison.OrdinalIgnoreCase));
            }

            var fileId = Guid.NewGuid();
            db.Insertable(new Struo.Infrastructure.Files.FileTranslation { FileId = fileId, Locale = "en", Title = "a" }).ExecuteCommand();
            var dup = () => db.Insertable(new Struo.Infrastructure.Files.FileTranslation { FileId = fileId, Locale = "en", Title = "b" }).ExecuteCommand();
            var thrown = dup.Should().Throw<Exception>().Which;
            if (IsPostgres) thrown.Message.Should().Contain("23505");
        }
        finally
        {
            try { db.Deleteable<Struo.Infrastructure.Files.FileTranslation>().Where(x => true).ExecuteCommand(); }
            catch { /* best-effort cleanup */ }
        }
    }

    // Task 2's diff-and-patch M2M sync (SyncManyToManyAsync / ManyToManySync) on real Postgres.
    // SQLite (ManyToManySyncTests) never distinguishes a typed NULL from an untyped one, and never
    // exercises a real uuid PK/FK column — both are PG-specific risks this asserts against rows READ
    // BACK from the database at every step: PK constancy across a payload write and a reorder,
    // Alias round-tripping through its renamed column, a typed NULL succeeding (the 42804 trap this
    // whole suite exists to catch), and the duplicate-row repair keeping the lowest PK without
    // throwing.
    [LiveBackendTheory, MemberData(nameof(Backends))]
    public async Task Junction_payload_sync_preserves_keys_and_patches_columns(string backend)
    {
        Use(backend);
        var db = BuildRawClient();
        try
        {
            if (db.DbMaintenance.IsAnyTable("junction_sync_probe", false))
                db.DbMaintenance.DropTable("junction_sync_probe");
            db.CodeFirst.InitTables<JunctionSyncProbe>();

            var collections = MetadataScanner.ScanTypes([]);
            var repo = new SqlSugarItemRepository(
                db,
                new EntityRegistry(MetadataScanner.ScanDescriptors([])),
                new RelationshipGraph(collections, new Dictionary<string, Type>()),
                new CachedMetadataProvider(collections),
                new StruoQueryOptions());

            var parentId = Guid.NewGuid();
            var c1 = Guid.NewGuid();
            var c2 = Guid.NewGuid();
            var c3 = Guid.NewGuid();

            Task Sync(params JunctionLink[] links) => repo.SyncManyToManyAsync(
                typeof(JunctionSyncProbe), nameof(JunctionSyncProbe.ParentId), nameof(JunctionSyncProbe.ChildId),
                nameof(JunctionSyncProbe.Sort), parentId, links);

            List<JunctionSyncProbe> Rows() => db.Queryable<JunctionSyncProbe>()
                .Where(l => l.ParentId == parentId).OrderBy(l => l.Sort).ToList();

            // Step 1: bare ids -> 2 rows, sorts 0,1; record the minted PKs.
            await Sync(JunctionLink.Bare(c1), JunctionLink.Bare(c2));
            var s1 = Rows();
            s1.Select(r => r.ChildId).Should().Equal(c1, c2);
            s1.Select(r => r.Sort).Should().Equal(0, 1);
            var c1Pk = s1.Single(r => r.ChildId == c1).Id;
            var c2Pk = s1.Single(r => r.ChildId == c2).Id;

            // Step 2: payload on c1 (Note + the renamed Alias column) -> PKs unchanged.
            await Sync(
                new JunctionLink(c1, new Dictionary<string, object?> { ["Note"] = "n", ["Alias"] = "a" }),
                JunctionLink.Bare(c2));
            var s2 = Rows();
            s2.Single(r => r.ChildId == c1).Id.Should().Be(c1Pk, "a payload write must not recreate the row");
            s2.Single(r => r.ChildId == c2).Id.Should().Be(c2Pk);
            var c1Row2 = s2.Single(r => r.ChildId == c1);
            c1Row2.Note.Should().Be("n");
            c1Row2.Alias.Should().Be("a", "the payload key is the CLR name Alias but must reach the note_text column on Postgres");

            // Step 3: reorder (c2, c1) -> PKs unchanged; sorts swap; c1's payload survives untouched.
            await Sync(JunctionLink.Bare(c2), JunctionLink.Bare(c1));
            var s3 = Rows();
            s3.Select(r => r.ChildId).Should().Equal(c2, c1);
            s3.Select(r => r.Sort).Should().Equal(0, 1);
            s3.Single(r => r.ChildId == c1).Id.Should().Be(c1Pk, "a reorder must not recreate the row");
            s3.Single(r => r.ChildId == c2).Id.Should().Be(c2Pk);
            var c1Row3 = s3.Single(r => r.ChildId == c1);
            c1Row3.Note.Should().Be("n");
            c1Row3.Alias.Should().Be("a");

            // Step 4: c1 gets Weight only (Note untouched, merge semantics); c3 is inserted at sort 2.
            await Sync(
                new JunctionLink(c1, new Dictionary<string, object?> { ["Weight"] = 5 }),
                JunctionLink.Bare(c2),
                JunctionLink.Bare(c3));
            var s4 = Rows();
            s4.Select(r => r.ChildId).Should().Equal(c1, c2, c3);
            s4.Select(r => r.Sort).Should().Equal(0, 1, 2);
            var c1Row4 = s4.Single(r => r.ChildId == c1);
            c1Row4.Id.Should().Be(c1Pk);
            c1Row4.Weight.Should().Be(5);
            c1Row4.Note.Should().Be("n", "a Weight-only payload must merge, not overwrite Note");
            var c3Row4 = s4.Single(r => r.ChildId == c3);
            c3Row4.Sort.Should().Be(2);

            // Step 5: c1's Note explicitly set to null (typed-NULL 42804 trap); Weight kept; c3 removed.
            await Sync(
                new JunctionLink(c1, new Dictionary<string, object?> { ["Note"] = null }),
                JunctionLink.Bare(c2));
            var s5 = Rows();
            s5.Select(r => r.ChildId).Should().Equal(c1, c2);
            var c1Row5 = s5.Single(r => r.ChildId == c1);
            c1Row5.Id.Should().Be(c1Pk);
            c1Row5.Note.Should().BeNull("an explicit null payload value must reach Postgres as a typed NULL, not text 'null' (42804)");
            c1Row5.Weight.Should().Be(5, "Note=null must not disturb the previously-set Weight");

            // Step 6: a hand-inserted duplicate (parent, c2) row is repaired down to one, keeping
            // whichever PK Postgres itself orders lowest — matching ManyToManySync's own
            // `ORDER BY {pkColumn} ASC` — without throwing.
            var beforeDup = Rows().Single(r => r.ChildId == c2);
            var duplicateId = Guid.NewGuid();
            db.Insertable(new JunctionSyncProbe { Id = duplicateId, ParentId = parentId, ChildId = c2, Sort = 99 })
                .ExecuteCommand();
            var expectedSurvivorId = db.Queryable<JunctionSyncProbe>()
                .Where(r => r.Id == beforeDup.Id || r.Id == duplicateId)
                .OrderBy(r => r.Id)
                .Select(r => r.Id)
                .First();

            await Sync(JunctionLink.Bare(c1), JunctionLink.Bare(c2));

            var s6 = Rows();
            s6.Select(r => r.ChildId).Should().Equal(c1, c2);
            s6.Where(r => r.ChildId == c2).Should().ContainSingle(
                "the duplicate must be repaired down to exactly one row").Which.Id.Should().Be(expectedSurvivorId);
        }
        finally
        {
            try
            {
                if (db.DbMaintenance.IsAnyTable("junction_sync_probe", false))
                    db.DbMaintenance.DropTable("junction_sync_probe");
            }
            catch { /* best-effort cleanup; don't mask the real failure */ }
        }
    }
}
