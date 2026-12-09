using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SqlSugar;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Application.Configuration;
using Struo.Application.Metadata;
using Struo.Infrastructure.Migrations.Commands;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Revisions;
using Struo.Tests.Migrations.Schema;
using Struo.Tests.Support;
using Xunit;
using Struo.Domain.Metadata.Models;

namespace Struo.Tests.Migrations
{
    [Collection("MigrationCli")] // MigrationCli.Clock is static; keep these tests serial
    public sealed class MakeMigrationCommandTests : IDisposable
    {
        private static readonly FakeClock Clock = new(new DateTimeOffset(2026, 10, 7, 3, 4, 0, TimeSpan.Zero));
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "make-migration-" + Guid.NewGuid().ToString("N"));

        public MakeMigrationCommandTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            MigrationCli.Clock = TimeProvider.System;
            foreach (var sp in _providers) sp.Dispose();
            Directory.Delete(_dir, true);
        }

        private readonly List<ServiceProvider> _providers = [];

        private sealed class FakeClock(DateTimeOffset now) : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => now;
        }

        private sealed class StubCollector(params Type[] types) : IEntityTypeCollector
        {
            public IReadOnlyList<Type> CollectForInitTables() => types;
        }

        private sealed class StubMetadata(params CollectionMetadata[] collections) : IMetadataProvider
        {
            public IReadOnlyList<CollectionMetadata> GetCollections() => collections;
            public CollectionMetadata? GetCollection(string name) => collections.FirstOrDefault(c => c.Name == name);
        }

        private sealed class StubRegistry(IReadOnlyDictionary<string, Type> types) : IEntityRegistry
        {
            public EntityDescriptor? Get(string collection) => types.TryGetValue(collection, out var t)
                ? new EntityDescriptor(t, new Dictionary<string, string>(), "Id")
                : null;
        }

        private sealed class StubJunctions(IReadOnlyDictionary<string, Type[]> junctions) : IM2MDescriptorSource
        {
            public IReadOnlyList<M2MDescriptor> M2MDescriptors(string collection) =>
                junctions.TryGetValue(collection, out var types)
                    ? types.Select(t => new M2MDescriptor(t.Name, "target", t, "ParentId", "TargetId", null)).ToList()
                    : [];
        }

        private static CollectionMetadata Collection(string name, Type? sidecar = null) => new()
        {
            Name = name,
            Label = name,
            FieldGroups = [],
            Fields = [],
            Translation = sidecar is null
                ? null
                : new TranslationMetadata
                {
                    TranslationEntityType = sidecar,
                    ForeignKeyProperty = sidecar.GetProperties().First(p => p.Name.EndsWith("Id", StringComparison.Ordinal) && p.Name != "Id").Name,
                    LocaleProperty = "Locale",
                    Fields = ["title"]
                }
        };

        private static readonly IReadOnlyDictionary<string, Type> FixtureEntities = new Dictionary<string, Type>
        {
            ["mk_articles"] = typeof(MkArticle),
            ["mk_notes"] = typeof(MkNote),
            ["mk_plain"] = typeof(MkPlain),
        };

        private static readonly IReadOnlyDictionary<string, Type[]> FixtureJunctions = new Dictionary<string, Type[]>
        {
            ["mk_articles"] = [typeof(MkArticleTag), typeof(MkArticleCategory)],
            ["mk_notes"] = [typeof(MkNoteLabel)],
        };

        private static readonly CollectionMetadata[] FixtureCollections =
        [
            Collection("mk_articles", typeof(MkArticleTranslation)),
            Collection("mk_notes"),
            Collection("mk_plain"),
        ];

        private static readonly Type[] FixtureTypes =
        [
            typeof(MkArticle), typeof(MkArticleTranslation), typeof(MkArticleTag), typeof(MkArticleCategory),
            typeof(MkNote), typeof(MkNoteLabel), typeof(MkPlain),
        ];

        // A unique table prefix: SqlSugar caches entity info per prefix for the whole process.
        private ServiceProvider Services(params Type[] types) =>
            Build(types, "mkmig_", [], new Dictionary<string, Type>(), new Dictionary<string, Type[]>());

        private ServiceProvider FixtureServices() =>
            Build(FixtureTypes, "mkmigt_", FixtureCollections, FixtureEntities, FixtureJunctions);

        private ServiceProvider Build(
            Type[] types, string prefix, CollectionMetadata[] collections,
            IReadOnlyDictionary<string, Type> entities, IReadOnlyDictionary<string, Type[]> junctions) => Track(
            new ServiceCollection()
                .AddSingleton<IEntityTypeCollector>(new StubCollector(types))
                .AddSingleton<IMetadataProvider>(new StubMetadata(collections))
                .AddSingleton<IEntityRegistry>(new StubRegistry(entities))
                .AddSingleton<IM2MDescriptorSource>(new StubJunctions(junctions))
                .AddSingleton(Options.Create(new DatabaseOptions
                    { DbType = StruoDbType.Sqlite, ConnectionString = "Data Source=:memory:", TablePrefix = prefix }))
                .AddSingleton<ISqlSugarClient>(sp => SqlSugarClientFactory.Create(
                    sp.GetRequiredService<IOptions<DatabaseOptions>>().Value, new TestCurrentUserAccessor(Guid.Empty),
                    TranslationSidecarIndexPolicy.FromMetadata(collections)))
                .BuildServiceProvider());

        private ServiceProvider Track(ServiceProvider sp)
        {
            _providers.Add(sp);
            return sp;
        }

        private ServiceProvider DefaultServices() =>
            Services(typeof(SchemaProbe), typeof(Revision));

        private static async Task<(int Code, string Out, string Err)> Run(IServiceProvider sp, params string[] args)
        {
            var (o, e) = (new StringWriter(), new StringWriter());
            var code = await MakeMigrationCommand.RunAsync(args, sp, o, e, Clock);
            return (code, o.ToString(), e.ToString());
        }

        private string Path_(string name) => Path.Combine(_dir, name);

        [Fact]
        public async Task Without_an_entity_it_writes_an_empty_skeleton()
        {
            var (code, stdout, _) = await Run(DefaultServices(), "CreateThing", "--output", _dir);

            code.Should().Be(0);
            var path = Path_("202610070304_CreateThing.cs");
            stdout.Trim().Should().Be($"Created {path}");
            var text = await File.ReadAllTextAsync(path);
            text.Should().Contain("[Migration(202610070304, \"CreateThing\")]")
                .And.Contain("public sealed class CreateThing : StruoMigration");
            text.Should().NotContain("Create.Table").And.NotContain("\r");
            (await File.ReadAllBytesAsync(path)).Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF });
        }

        [Fact]
        public async Task Entity_by_simple_name_generates_the_table()
        {
            var (code, _, _) = await Run(DefaultServices(), "CreateRevisions", "--entity", "Revision", "--output", _dir);

            code.Should().Be(0);
            var text = await File.ReadAllTextAsync(Path_("202610070304_CreateRevisions.cs"));
            text.Should().Contain("FrameworkTable(\"revisions\")");
        }

        [Fact]
        public async Task Entity_by_full_name_and_namespace_option()
        {
            var (code, _, _) = await Run(DefaultServices(),
                "CreateProbe", "--entity", typeof(SchemaProbe).FullName!, "--output", _dir, "--namespace", "Acme.Migrations");

            code.Should().Be(0);
            var text = await File.ReadAllTextAsync(Path_("202610070304_CreateProbe.cs"));
            text.Should().Contain("namespace Acme.Migrations;").And.Contain("\"schema_probe\"");
        }

        [Fact]
        public async Task Options_accept_the_equals_form()
        {
            var (code, _, _) = await Run(DefaultServices(), "CreateEq", "--entity=Revision", $"--output={_dir}");

            code.Should().Be(0);
            File.Exists(Path_("202610070304_CreateEq.cs")).Should().BeTrue();
        }

        [Fact]
        public async Task Unknown_entity_is_a_usage_error()
        {
            var (code, stdout, err) = await Run(DefaultServices(), "CreateX", "--entity", "Nope", "--output", _dir);

            code.Should().Be(2);
            stdout.Should().BeEmpty();
            err.Should().Contain("No entity named 'Nope'.").And.Contain("make:migration <Name>");
            Directory.GetFiles(_dir).Should().BeEmpty();
        }

        [Fact]
        public async Task An_entity_the_column_convention_refuses_fails_with_its_message_and_writes_nothing()
        {
            var sp = Services(typeof(ShapedJsonEntity));

            var (code, stdout, err) = await Run(sp, "CreateShaped", "--entity", "ShapedJsonEntity", "--output", _dir);

            code.Should().Be(MigrationCli.Failure);
            stdout.Should().BeEmpty();
            err.Should().StartWith("make:migration failed: ").And.Contain("ShapedJsonEntity.Tags")
                .And.Contain("Remove [ColumnShape]").And.NotContain(" at ");
            Directory.GetFiles(_dir).Should().BeEmpty();
        }

        [Fact]
        public async Task An_unrelated_InvalidOperationException_is_not_swallowed()
        {
            var sp = Track(new ServiceCollection()
                .AddSingleton<IEntityTypeCollector>(new StubCollector(typeof(Unmappable)))
                .AddSingleton<IMetadataProvider>(new StubMetadata())
                .AddSingleton<IEntityRegistry>(new StubRegistry(new Dictionary<string, Type>()))
                .AddSingleton<IM2MDescriptorSource>(new StubJunctions(new Dictionary<string, Type[]>()))
                .AddSingleton<ISqlSugarClient>(_ => throw new InvalidOperationException("boom"))
                .BuildServiceProvider());

            var act = () => Run(sp, "CreateBoom", "--entity", "Unmappable", "--output", _dir);

            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
        }

        [Fact]
        public async Task Ambiguous_simple_name_lists_the_full_names_sorted()
        {
            var sp = Services(typeof(Schema.B.Widget), typeof(Schema.A.Widget));

            var (code, stdout, err) = await Run(sp, "CreateW", "--entity", "Widget", "--output", _dir);

            code.Should().Be(2);
            stdout.Should().BeEmpty();
            err.Should().Contain("make:migration <Name>");
            Directory.GetFiles(_dir).Should().BeEmpty();
            var a = err.IndexOf("Struo.Tests.Migrations.Schema.A.Widget", StringComparison.Ordinal);
            var b = err.IndexOf("Struo.Tests.Migrations.Schema.B.Widget", StringComparison.Ordinal);
            a.Should().BeGreaterThan(-1);
            b.Should().BeGreaterThan(a);
        }

        [Fact]
        public async Task Missing_output_is_a_usage_error()
        {
            var (code, stdout, err) = await Run(DefaultServices(), "CreateX");

            code.Should().Be(2);
            stdout.Should().BeEmpty();
            err.Should().Contain("--output").And.Contain("make:migration <Name>");
        }

        [Fact]
        public async Task A_missing_output_directory_is_created_and_the_file_written()
        {
            var output = Path_("missing");

            var (code, stdout, err) = await Run(DefaultServices(), "CreateX", "--output", output);

            code.Should().Be(0, err);
            var path = Path.Combine(output, "202610070304_CreateX.cs");
            File.Exists(path).Should().BeTrue();
            stdout.Trim().Should().Be($"Created {path}");
        }

        [Fact]
        public async Task Missing_parent_directories_of_the_output_are_created_too()
        {
            var output = Path.Combine(_dir, "src", "Host", "Migrations");

            var (code, _, err) = await Run(DefaultServices(), "CreateX", "--output", output);

            code.Should().Be(0, err);
            File.Exists(Path.Combine(output, "202610070304_CreateX.cs")).Should().BeTrue();
        }

        [Fact]
        public async Task An_output_that_is_an_existing_file_is_refused_and_left_untouched()
        {
            var file = Path_("not-a-directory");
            await File.WriteAllTextAsync(file, "keep");

            var (code, stdout, err) = await Run(DefaultServices(), "CreateX", "--output", file);

            code.Should().Be(2);
            stdout.Should().BeEmpty();
            err.Should().Contain("is a file").And.Contain("make:migration <Name>");
            (await File.ReadAllTextAsync(file)).Should().Be("keep");
        }

        [Fact]
        public async Task An_output_directory_that_cannot_be_created_is_a_one_line_failure()
        {
            var file = Path_("blocker.txt");
            await File.WriteAllTextAsync(file, "keep");
            var output = Path.Combine(file, "under-a-file");

            var (code, stdout, err) = await Run(DefaultServices(), "CreateX", "--output", output);

            code.Should().Be(1);
            stdout.Should().BeEmpty();
            err.Should().Contain("Could not create");
            (await File.ReadAllTextAsync(file)).Should().Be("keep");
        }

        [Fact]
        public async Task A_run_that_fails_before_writing_does_not_create_the_output_directory()
        {
            var output = Path_("missing");

            var (code, _, _) = await Run(DefaultServices(), "CreateX", "--entity", "Nope", "--output", output);

            code.Should().Be(2);
            Directory.Exists(output).Should().BeFalse();
        }

        private async Task<(int Code, string Out, string Err)> RunFrom(string? invocationDirectory, params string[] args)
        {
            var (o, e) = (new StringWriter(), new StringWriter());
            var code = await MakeMigrationCommand.RunAsync(args, DefaultServices(), o, e, Clock, invocationDirectory);
            return (code, o.ToString(), e.ToString());
        }

        [Fact]
        public async Task A_relative_output_resolves_against_the_invocation_directory_when_one_is_given()
        {
            var invocation = Path_("invocation");
            Directory.CreateDirectory(Path.Combine(invocation, "migrations"));

            var (code, stdout, _) = await RunFrom(invocation, "CreateThing", "--output", "migrations");

            code.Should().Be(0);
            var expected = Path.Combine(invocation, "migrations", "202610070304_CreateThing.cs");
            File.Exists(expected).Should().BeTrue();
            stdout.Should().Contain(expected);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task A_relative_output_resolves_against_the_working_directory_when_no_invocation_directory_is_given(string? invocation)
        {
            // Created under the working directory so the path is relative on every drive layout.
            var relative = "make-migration-rel-" + Guid.NewGuid().ToString("N");
            var full = Path.Combine(Directory.GetCurrentDirectory(), relative);
            Directory.CreateDirectory(full);
            try
            {
                var (code, _, _) = await RunFrom(invocation, "CreateThing", "--output", relative);

                code.Should().Be(0);
                File.Exists(Path.Combine(full, "202610070304_CreateThing.cs")).Should().BeTrue();
            }
            finally
            {
                Directory.Delete(full, true);
            }
        }

        [Theory]
        [InlineData(null, "")]
        [InlineData(null, "   ")]
        [InlineData("invocation", "")]
        [InlineData("invocation", "   ")]
        public async Task An_empty_output_is_a_usage_error(string? invocationName, string output)
        {
            var invocation = invocationName is null ? null : Path_(invocationName);
            if (invocation is not null) Directory.CreateDirectory(invocation);

            var (code, _, err) = await RunFrom(invocation, "CreateThing", "--output", output);

            code.Should().Be(2);
            err.Should().Contain("Option '--output' needs a value.");
            Directory.GetFiles(invocation ?? _dir, "*.cs").Should().BeEmpty();
        }

        [Fact]
        public async Task An_absolute_output_ignores_the_invocation_directory()
        {
            var (code, _, _) = await RunFrom(Path_("elsewhere"), "CreateThing", "--output", _dir);

            code.Should().Be(0);
            File.Exists(Path_("202610070304_CreateThing.cs")).Should().BeTrue();
        }

        [Fact]
        public async Task A_missing_relative_output_is_created_under_the_invocation_directory()
        {
            var invocation = Path_("invocation");
            Directory.CreateDirectory(invocation);

            var (code, stdout, err) = await RunFrom(invocation, "CreateThing", "--output", Path.Combine("src", "Migrations"));

            code.Should().Be(0, err);
            var expected = Path.Combine(invocation, "src", "Migrations", "202610070304_CreateThing.cs");
            File.Exists(expected).Should().BeTrue();
            stdout.Should().Contain(expected);
        }

        [Theory]
        [InlineData("1Bad")]
        [InlineData("class")]
        public async Task Invalid_class_name_is_a_usage_error(string name)
        {
            var (code, _, err) = await Run(DefaultServices(), name, "--output", _dir);

            code.Should().Be(2);
            err.Should().Contain(name);
            Directory.GetFiles(_dir).Should().BeEmpty();
        }

        [Fact]
        public async Task Invalid_namespace_is_a_usage_error()
        {
            var (code, _, err) = await Run(DefaultServices(), "CreateX", "--output", _dir, "--namespace", "Bad..Ns");

            code.Should().Be(2);
            err.Should().Contain("namespace");
        }

        [Fact]
        public async Task Malformed_command_lines_are_usage_errors()
        {
            foreach (var args in new[]
            {
                new[] { "--output", _dir },
                ["CreateX", "--output", _dir, "--bogus", "1"],
                ["CreateX", "--output"],
                ["CreateX", "--entity", "--output", _dir],
                ["CreateX", "--output", _dir, "--output", _dir],
                ["CreateX", "Extra", "--output", _dir],
            })
            {
                var (code, stdout, err) = await Run(DefaultServices(), args);
                code.Should().Be(2, string.Join(' ', args));
                stdout.Should().BeEmpty();
                err.Should().Contain("make:migration <Name>");
            }
        }

        [Fact]
        public async Task An_empty_option_value_is_a_missing_value()
        {
            var (code, _, err) = await Run(DefaultServices(), "CreateX", "--output=");

            code.Should().Be(2);
            err.Should().Contain("Option '--output' needs a value.");
        }

        [Fact]
        public async Task Two_migrations_in_the_same_minute_get_consecutive_versions()
        {
            var sp = DefaultServices();

            await Run(sp, "CreateFirst", "--output", _dir);
            var (code, stdout, _) = await Run(sp, "CreateSecond", "--output", _dir);

            code.Should().Be(0);
            stdout.Trim().Should().Be($"Created {Path_("202610070305_CreateSecond.cs")}");
            (await File.ReadAllTextAsync(Path_("202610070305_CreateSecond.cs")))
                .Should().Contain("[Migration(202610070305, \"CreateSecond\")]");
        }

        [Fact]
        public async Task A_version_taken_by_another_file_is_skipped_across_an_hour_boundary()
        {
            var clock = new FakeClock(new DateTimeOffset(2026, 10, 7, 12, 59, 0, TimeSpan.Zero));
            await File.WriteAllTextAsync(Path_("202610071259_Other.cs"), "keep");
            var (o, e) = (new StringWriter(), new StringWriter());

            var code = await MakeMigrationCommand.RunAsync(["CreateNext", "--output", _dir], DefaultServices(), o, e, clock);

            code.Should().Be(0, e.ToString());
            File.Exists(Path_("202610071300_CreateNext.cs")).Should().BeTrue();
            (await File.ReadAllTextAsync(Path_("202610071259_Other.cs"))).Should().Be("keep");
        }

        [Fact]
        public async Task Re_running_the_same_name_creates_a_new_version_and_keeps_the_existing_file()
        {
            var path = Path_("202610070304_CreateThing.cs");
            await File.WriteAllTextAsync(path, "keep me");

            var (code, _, err) = await Run(DefaultServices(), "CreateThing", "--output", _dir);

            code.Should().Be(0, err);
            File.Exists(Path_("202610070305_CreateThing.cs")).Should().BeTrue();
            (await File.ReadAllTextAsync(path)).Should().Be("keep me");
        }

        [Fact]
        public async Task Invalid_database_options_fail_with_one_line()
        {
            var sp = Track(new ServiceCollection()
                .AddSingleton<IEntityTypeCollector>(new StubCollector(typeof(Revision)))
                .AddSingleton<IMetadataProvider>(new StubMetadata())
                .AddSingleton<IEntityRegistry>(new StubRegistry(new Dictionary<string, Type>()))
                .AddSingleton<IM2MDescriptorSource>(new StubJunctions(new Dictionary<string, Type[]>()))
                .AddOptions<DatabaseOptions>().Validate(_ => false, "DbType is not configured").Services
                .AddSingleton<ISqlSugarClient>(s => SqlSugarClientFactory.Create(
                    s.GetRequiredService<IOptions<DatabaseOptions>>().Value, new TestCurrentUserAccessor(Guid.Empty)))
                .BuildServiceProvider());

            var (code, stdout, err) = await Run(sp, "CreateX", "--entity", "Revision", "--output", _dir);

            code.Should().Be(1);
            stdout.Should().BeEmpty();
            err.TrimEnd().Should().StartWith("make:migration failed: ").And.Contain("DbType is not configured");
            err.TrimEnd().Split('\n').Should().HaveCount(1);
            Directory.GetFiles(_dir).Should().BeEmpty();
        }

        [Fact]
        public async Task A_target_that_cannot_be_opened_for_writing_is_one_line()
        {
            var path = Path_("202610070304_CreateThing.cs");
            Directory.CreateDirectory(path);

            var (code, stdout, err) = await Run(DefaultServices(), "CreateThing", "--output", _dir);

            code.Should().Be(1);
            stdout.Should().BeEmpty();
            err.TrimEnd().Should().StartWith($"Could not write {path}: ").And.NotContain("   at ");
            err.TrimEnd().Split('\n').Should().HaveCount(1);
            Directory.Exists(path).Should().BeTrue();
        }

        [Fact]
        public async Task A_column_without_a_portable_mapping_fails_with_the_generator_message()
        {
            var (code, _, err) = await Run(Services(typeof(Unmappable)), "CreateU", "--entity", "Unmappable", "--output", _dir);

            code.Should().Be(1);
            err.Should().Contain("has no portable mapping");
            Directory.GetFiles(_dir).Should().BeEmpty();
        }

        [Fact]
        public async Task A_translatable_entity_creates_its_table_then_the_sidecar_table_and_deletes_them_in_reverse()
        {
            var (code, _, err) = await Run(FixtureServices(), "CreateArticles", "--entity", "MkArticle", "--output", _dir);

            code.Should().Be(0, err);
            var text = await File.ReadAllTextAsync(Path_("202610070304_CreateArticles.cs"));
            var article = text.IndexOf("Create.Table(\"mk_article\")", StringComparison.Ordinal);
            var sidecar = text.IndexOf("Create.Table(\"mk_article_translation\")", StringComparison.Ordinal);
            article.Should().BeGreaterThan(-1);
            sidecar.Should().BeGreaterThan(article);
            text.IndexOf("CreateTranslationUniqueIndex(\"mk_article_translation\", \"mkarticleid\", \"locale\");", StringComparison.Ordinal)
                .Should().BeGreaterThan(sidecar);
            var deleteSidecar = text.IndexOf("Delete.Table(\"mk_article_translation\");", StringComparison.Ordinal);
            var deleteArticle = text.IndexOf("Delete.Table(\"mk_article\");", StringComparison.Ordinal);
            deleteSidecar.Should().BeGreaterThan(-1);
            deleteArticle.Should().BeGreaterThan(deleteSidecar);
        }

        [Fact]
        public async Task Naming_the_sidecar_directly_generates_only_the_sidecar_table()
        {
            var (code, stdout, err) = await Run(FixtureServices(), "CreateSidecar", "--entity", "MkArticleTranslation", "--output", _dir);

            code.Should().Be(0, err);
            var text = await File.ReadAllTextAsync(Path_("202610070304_CreateSidecar.cs"));
            text.Should().Contain("Create.Table(\"mk_article_translation\")").And.NotContain("Create.Table(\"mk_article\")");
            stdout.Trim().Split('\n').Should().HaveCount(1);
        }

        [Fact]
        public async Task Naming_a_junction_directly_generates_only_the_junction_table_without_notes()
        {
            var (code, stdout, err) = await Run(FixtureServices(), "CreateJ", "--entity", "MkArticleTag", "--output", _dir);

            code.Should().Be(0, err);
            (await File.ReadAllTextAsync(Path_("202610070304_CreateJ.cs")))
                .Should().Contain("Create.Table(\"mk_article_tag\")").And.NotContain("mk_article_translation");
            stdout.Trim().Split('\n').Should().HaveCount(1);
        }

        [Fact]
        public async Task A_collection_without_translations_or_junctions_prints_only_the_created_line()
        {
            var (code, stdout, err) = await Run(FixtureServices(), "CreatePlain", "--entity", "MkPlain", "--output", _dir);

            code.Should().Be(0, err);
            stdout.Trim().Should().Be($"Created {Path_("202610070304_CreatePlain.cs")}");
            (await File.ReadAllTextAsync(Path_("202610070304_CreatePlain.cs")))
                .Should().Contain("Create.Table(\"mk_plain\")").And.NotContain("translation");
        }

        [Fact]
        public async Task A_translatable_entity_prints_the_sidecar_line_then_one_sorted_line_per_junction()
        {
            var (code, stdout, err) = await Run(FixtureServices(), "CreateArticles", "--entity", "MkArticle", "--output", _dir);

            code.Should().Be(0, err);
            var lines = stdout.TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
            lines.Should().Equal(
                $"Created {Path_("202610070304_CreateArticles.cs")}",
                "Included the translation table 'mk_article_translation' alongside 'mk_article'; do not generate it again.",
                $"Junction table not in this migration: {typeof(MkArticleCategory).FullName}; run make:migration --entity {typeof(MkArticleCategory).FullName} for it.",
                $"Junction table not in this migration: {typeof(MkArticleTag).FullName}; run make:migration --entity {typeof(MkArticleTag).FullName} for it.");
        }

        [Fact]
        public async Task A_collection_with_junctions_but_no_translations_prints_only_the_junction_lines()
        {
            var (code, stdout, err) = await Run(FixtureServices(), "CreateNotes", "--entity", "MkNote", "--output", _dir);

            code.Should().Be(0, err);
            var lines = stdout.TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
            lines.Should().Equal(
                $"Created {Path_("202610070304_CreateNotes.cs")}",
                $"Junction table not in this migration: {typeof(MkNoteLabel).FullName}; run make:migration --entity {typeof(MkNoteLabel).FullName} for it.");
        }

        [Fact]
        public async Task A_sidecar_the_column_convention_refuses_fails_the_whole_command_and_writes_nothing()
        {
            var collections = new[] { Collection("mk_bad", typeof(MkBadTranslation)) };
            var sp = Track(new ServiceCollection()
                .AddSingleton<IEntityTypeCollector>(new StubCollector(typeof(MkBad), typeof(MkBadTranslation)))
                .AddSingleton<IMetadataProvider>(new StubMetadata(collections))
                .AddSingleton<IEntityRegistry>(new StubRegistry(new Dictionary<string, Type> { ["mk_bad"] = typeof(MkBad) }))
                .AddSingleton<IM2MDescriptorSource>(new StubJunctions(new Dictionary<string, Type[]>()))
                .AddSingleton(Options.Create(new DatabaseOptions
                    { DbType = StruoDbType.Sqlite, ConnectionString = "Data Source=:memory:", TablePrefix = "mkmigb_" }))
                .AddSingleton<ISqlSugarClient>(s => SqlSugarClientFactory.Create(
                    s.GetRequiredService<IOptions<DatabaseOptions>>().Value, new TestCurrentUserAccessor(Guid.Empty),
                    TranslationSidecarIndexPolicy.FromMetadata(collections)))
                .BuildServiceProvider());

            var (code, stdout, err) = await Run(sp, "CreateBad", "--entity", "MkBad", "--output", _dir);

            code.Should().Be(MigrationCli.Failure);
            stdout.Should().BeEmpty();
            err.Should().StartWith("make:migration failed: ").And.Contain("MkBadTranslation.Tags");
            Directory.GetFiles(_dir).Should().BeEmpty();
        }

        [Fact]
        public async Task It_runs_through_MigrationCli_without_a_database_host()
        {
            MigrationCli.Clock = Clock;
            var (o, e) = (new StringWriter(), new StringWriter());

            var code = await MigrationCli.RunAsync(
                MigrationCli.Parse(["make:migration", "CreateCli", "--output", _dir]), DefaultServices(), o, e, default);

            code.Should().Be(0, e.ToString());
            File.Exists(Path_("202610070304_CreateCli.cs")).Should().BeTrue();
        }
    }

    [SugarTable("shaped_json_entity")]
    public sealed class ShapedJsonEntity
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
        [ColumnShape(ColumnShape.LongText)]
        [CmsField(Label = "Tags", Interface = FieldInterface.Tags)] public List<TagItem> Tags { get; set; } = [];
    }

    [SugarTable("mk_article")]
    public sealed class MkArticle
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
        public string Name { get; set; } = "";
    }

    [SugarTable("mk_article_translation")]
    public sealed class MkArticleTranslation
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
        public long MkArticleId { get; set; }
        public string Locale { get; set; } = "";
        public string? Title { get; set; }
    }

    [SugarTable("mk_article_tag")]
    public sealed class MkArticleTag
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
        public long ParentId { get; set; }
        public long TargetId { get; set; }
    }

    [SugarTable("mk_article_category")]
    public sealed class MkArticleCategory
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
        public long ParentId { get; set; }
        public long TargetId { get; set; }
    }

    [SugarTable("mk_note")]
    public sealed class MkNote
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
    }

    [SugarTable("mk_note_label")]
    public sealed class MkNoteLabel
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
        public long ParentId { get; set; }
        public long TargetId { get; set; }
    }

    [SugarTable("mk_plain")]
    public sealed class MkPlain
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
    }

    [SugarTable("mk_bad")]
    public sealed class MkBad
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
    }

    [SugarTable("mk_bad_translation")]
    public sealed class MkBadTranslation
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
        public long MkBadId { get; set; }
        public string Locale { get; set; } = "";
        [ColumnShape(ColumnShape.LongText)]
        [CmsField(Label = "Tags", Interface = FieldInterface.Tags)] public List<TagItem> Tags { get; set; } = [];
    }

    [SugarTable("unmappable")]
    public sealed class Unmappable
    {
        [SugarColumn(IsPrimaryKey = true)] public long Id { get; set; }
        public TimeSpan Span { get; set; }
    }
}

namespace Struo.Tests.Migrations.Schema.A
{
    public sealed class Widget { public long Id { get; set; } }
}

namespace Struo.Tests.Migrations.Schema.B
{
    public sealed class Widget { public long Id { get; set; } }
}
