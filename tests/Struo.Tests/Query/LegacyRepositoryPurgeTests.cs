// tests/Struo.Tests/Query/LegacyRepositoryPurgeTests.cs
using AwesomeAssertions;
using Struo.Application.Changes;
using Struo.Application.Query;
using Struo.Application.Query.Write;
using Struo.Domain.Query;
using Struo.Tests.Fixtures;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// A repository written before <c>QueryColumnWhereInAsync</c> existed implements none of the column reads. A
/// purge through it still removes and notifies exactly what it does through the SQL repository, because the
/// default bodies read whole rows through the older members and project the column from them.
/// </summary>
public sealed class LegacyRepositoryPurgeTests
{
    private static (PurgeIntegrityHarness Harness, RecordingItemChangeListener Listener) Create()
    {
        var listener = new RecordingItemChangeListener();
        var harness = PurgeIntegrityHarness.Create(
            notifier: new Struo.Infrastructure.Changes.ItemChangeNotifier(
                [listener], new ListLogger<Struo.Infrastructure.Changes.ItemChangeNotifier>()),
            wrapRepository: inner => new LegacyRepository(inner));
        return (harness, listener);
    }

    [Fact]
    public async Task The_column_reads_default_to_whole_row_reads_projected_to_the_column()
    {
        using var h = PurgeIntegrityHarness.Create();
        var tagId = Guid.Parse(await h.CreateTagAsync("T"));
        var articleId = Guid.Parse(await h.CreateArticleAsync(tags: [tagId]));
        var categoryId = Guid.Parse(await h.CreateCategoryAsync("Cat"));
        var categorized = Guid.Parse(await h.CreateArticleAsync(categoryId));
        await h.Service.DeleteAsync("fxArticle", categorized.ToString());
        IItemRepository legacy = new LegacyRepository(h.Repository);

        var parents = await legacy.QueryColumnWhereInAsync(
            typeof(FxArticleTag), nameof(FxArticleTag.TagId), [tagId], nameof(FxArticleTag.ArticleId));
        var live = await legacy.QueryColumnWhereInAsync(
            typeof(FxArticle), nameof(FxArticle.CategoryId), [categoryId], nameof(FxArticle.Id));
        var withTrashed = await legacy.QueryColumnWhereInWithDeletedAsync(
            "fxArticle", "categoryId", [categoryId], nameof(FxArticle.Id));

        parents.Should().Equal(articleId);
        live.Should().BeEmpty("the only referencing article is trashed");
        withTrashed.Should().Equal(categorized);
    }

    [Fact]
    public async Task A_column_read_of_a_property_the_rows_lack_is_an_error_not_an_empty_result()
    {
        using var h = PurgeIntegrityHarness.Create();
        var tagId = Guid.Parse(await h.CreateTagAsync("T"));
        await h.CreateArticleAsync(tags: [tagId]);
        IItemRepository legacy = new LegacyRepository(h.Repository);

        var act = () => legacy.QueryColumnWhereInAsync(
            typeof(FxArticleTag), nameof(FxArticleTag.TagId), [tagId], "NoSuchProperty");

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*FxArticleTag*NoSuchProperty*");
    }

    [Fact]
    public async Task Purging_a_tag_through_a_legacy_repository_notifies_the_linked_article_and_removes_the_links()
    {
        var (h, listener) = Create();
        using var _ = h;
        var tagId = Guid.Parse(await h.CreateTagAsync("T"));
        var articleId = Guid.Parse(await h.CreateArticleAsync(tags: [tagId]));
        listener.Calls.Clear();

        await h.Service.DeleteAsync("fxTag", tagId.ToString(), purge: true);

        (await h.ArticleTagsByTagAsync(tagId)).Should().BeEmpty();
        listener.All.Select(c => (c.Collection, c.Id, c.Kind)).Should().BeEquivalentTo(
        [
            ("fxTag", tagId.ToString(), ItemChangeKind.Purged),
            ("fxArticle", articleId.ToString(), ItemChangeKind.Updated),
        ]);
    }

    [Fact]
    public async Task Purging_a_category_through_a_legacy_repository_clears_the_key_of_the_referencing_article()
    {
        var (h, listener) = Create();
        using var _ = h;
        var categoryId = Guid.Parse(await h.CreateCategoryAsync("Cat"));
        var articleId = await h.CreateArticleAsync(categoryId);
        listener.Calls.Clear();

        await h.Service.DeleteAsync("fxCategory", categoryId.ToString(), purge: true);

        ((FxArticle)(await h.Repository.GetByIdAsync("fxArticle", articleId))!).CategoryId.Should().BeNull();
        listener.All.Select(c => (c.Collection, c.Id, c.Kind)).Should().BeEquivalentTo(
        [
            ("fxCategory", categoryId.ToString(), ItemChangeKind.Purged),
            ("fxArticle", articleId, ItemChangeKind.Updated),
        ]);
    }

    [Fact]
    public async Task Purging_a_node_through_a_legacy_repository_cascades_into_a_trashed_child()
    {
        var (h, _) = Create();
        using var _ = h;
        var parentId = Guid.Parse(await h.CreateCascadeNodeAsync("Parent"));
        var childId = await h.CreateCascadeNodeAsync("Child", parentId);
        await h.Service.DeleteAsync("cascadeNode", childId);

        await h.Service.DeleteAsync("cascadeNode", parentId.ToString(), purge: true);

        (await h.Repository.GetByIdAsync("cascadeNode", childId, DeletedFilter.With)).Should().BeNull();
        (await h.Repository.GetByIdAsync("cascadeNode", parentId.ToString(), DeletedFilter.With)).Should().BeNull();
    }

    // Forwards the members that existed before the column reads and deliberately implements none of those.
    private sealed class LegacyRepository(IItemRepository inner) : IItemRepository
    {
        public Task<QueryResult> QueryAsync(
            string collection, QueryModel query, IReadOnlyList<string> searchableFields, string? queryLocale = null,
            DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default) =>
            inner.QueryAsync(collection, query, searchableFields, queryLocale, deleted, ct);

        public Task<object?> GetByIdAsync(
            string collection, string id, DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default) =>
            inner.GetByIdAsync(collection, id, deleted, ct);

        public Task<object?> GetByIdLockedAsync(
            string collection, string id, DeletedFilter deleted = DeletedFilter.Exclude, CancellationToken ct = default) =>
            inner.GetByIdLockedAsync(collection, id, deleted, ct);

        public Task<object> CreateAsync(string collection, object entity, CancellationToken ct = default) =>
            inner.CreateAsync(collection, entity, ct);

        public Task<object?> UpdateAsync(string collection, string id, object entity, CancellationToken ct = default) =>
            inner.UpdateAsync(collection, id, entity, ct);

        public Task<bool> DeleteAsync(string collection, string id, CancellationToken ct = default) =>
            inner.DeleteAsync(collection, id, ct);

        public Task<bool> SoftDeleteAsync(
            string collection, string id, DateTime deletedAt, Guid? deletedBy, CancellationToken ct = default) =>
            inner.SoftDeleteAsync(collection, id, deletedAt, deletedBy, ct);

        public Task<bool> RestoreAsync(string collection, string id, CancellationToken ct = default) =>
            inner.RestoreAsync(collection, id, ct);

        public Task InTransactionAsync(Func<Task> body, CancellationToken ct = default) =>
            inner.InTransactionAsync(body, ct);

        public Task<T> InTransactionAsync<T>(Func<Task<T>> body, CancellationToken ct = default) =>
            inner.InTransactionAsync(body, ct);

        public Task<IReadOnlyList<object>> QueryWhereInAsync(
            string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default) =>
            inner.QueryWhereInAsync(collection, property, values, ct);

        public Task<IReadOnlyList<object>> QueryWhereInFilteredAsync(
            string collection, string property, IReadOnlyList<object> values, FilterNode? extraFilter,
            string? queryLocale, int? maxRows = null, CancellationToken ct = default) =>
            inner.QueryWhereInFilteredAsync(collection, property, values, extraFilter, queryLocale, maxRows, ct);

        public Task<IReadOnlyList<object>?> QueryWhereInWindowAsync(
            WhereInWindowRequest request, CancellationToken ct = default) =>
            inner.QueryWhereInWindowAsync(request, ct);

        public Task<IReadOnlyList<object>> QueryEntityWhereInAsync(
            Type entityType, string propertyName, IReadOnlyList<object> values, int? maxRows = null,
            CancellationToken ct = default) =>
            inner.QueryEntityWhereInAsync(entityType, propertyName, values, maxRows, ct);

        public Task SyncManyToManyAsync(
            Type junctionType, string parentFkProperty, string targetFkProperty, string? sortProperty,
            object parentId, IReadOnlyList<JunctionLink> links, CancellationToken ct = default) =>
            inner.SyncManyToManyAsync(junctionType, parentFkProperty, targetFkProperty, sortProperty, parentId, links, ct);

        public Task<IReadOnlyList<object>> LoadTranslationsAsync(
            Type translationType, string fkProperty, string localeProperty, IReadOnlyList<object> parentIds,
            string? locale, CancellationToken ct = default) =>
            inner.LoadTranslationsAsync(translationType, fkProperty, localeProperty, parentIds, locale, ct);

        public Task InsertTranslationsAsync(
            Type translationType, string fkProperty, string localeProperty, IReadOnlyList<string> fieldProperties,
            object parentId, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> perLocale,
            CancellationToken ct = default) =>
            inner.InsertTranslationsAsync(
                translationType, fkProperty, localeProperty, fieldProperties, parentId, perLocale, ct);

        public Task SyncTranslationsAsync(TranslationSyncRequest request, CancellationToken ct = default) =>
            inner.SyncTranslationsAsync(request, ct);

        public Task SetForeignKeyNullAsync(
            string sourceCollection, string foreignKeyProperty, object typedId, CancellationToken ct = default) =>
            inner.SetForeignKeyNullAsync(sourceCollection, foreignKeyProperty, typedId, ct);

        public Task DeleteByPropertyAsync(
            Type entityType, string property, object value, CancellationToken ct = default) =>
            inner.DeleteByPropertyAsync(entityType, property, value, ct);

        public Task<int> CountTrashedWhereInAsync(
            string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default) =>
            inner.CountTrashedWhereInAsync(collection, property, values, ct);

        public Task SetForeignKeyNullForTrashedAsync(
            string sourceCollection, string foreignKeyProperty, object typedId, CancellationToken ct = default) =>
            inner.SetForeignKeyNullForTrashedAsync(sourceCollection, foreignKeyProperty, typedId, ct);

        public bool IsForeignKeyNullable(string collection, string property) =>
            inner.IsForeignKeyNullable(collection, property);

        public Task<IReadOnlyList<object>> QueryWhereInWithDeletedAsync(
            string collection, string property, IReadOnlyList<object> values, CancellationToken ct = default) =>
            inner.QueryWhereInWithDeletedAsync(collection, property, values, ct);
    }
}
