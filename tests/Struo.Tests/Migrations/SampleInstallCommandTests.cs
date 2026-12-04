using System.Reflection;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SqlSugar;
using Struo.Application.Metadata;
using Struo.Domain.Metadata.Models;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Migrations.Commands;
using Xunit;

namespace Struo.Tests.Migrations;

public sealed class SampleInstallCommandTests : IDisposable
{
    private const string RootNamespace = "Acme.Host";
    private const string WidgetTemplate =
        "namespace {{RootNamespace}}.Content.Blog;\n\n[CmsCollection(\"Widget\")]\npublic sealed class Widget { }\n";
    private const string MigrationTemplate =
        "namespace {{RootNamespace}}.Migrations;\n\n[Migration({{MigrationVersion}}, \"CreateBlogSchema\")]\npublic sealed class CreateBlogSchema { }\n";

    private static readonly FakeClock Clock = new(new DateTimeOffset(2026, 10, 7, 3, 4, 0, TimeSpan.Zero));

    private readonly string _root = Path.Combine(Path.GetTempPath(), "sample-install-" + Guid.NewGuid().ToString("N"));
    private string Host => Path.Combine(_root, "src", "Acme.Host");

    public SampleInstallCommandTests()
    {
        Directory.CreateDirectory(Host);
        File.WriteAllText(Path.Combine(Host, "Acme.Host.csproj"), "<Project />");
        WriteTemplate("blog", "Content/Blog/Widget.cs.template", WidgetTemplate);
        WriteTemplate("blog", "Migrations/CreateBlogSchema.cs.template", MigrationTemplate);
    }

    public void Dispose() => Directory.Delete(_root, true);

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Widget;

    private sealed class Bolt;

    [SugarTable("widgets")]
    private sealed class Gadget;

    private sealed class StubCollector(params Type[] types) : IEntityTypeCollector
    {
        public IReadOnlyList<Type> CollectForInitTables() => types;
    }

    private sealed class StubHostEnvironment(string applicationName, string contentRoot) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = applicationName;
        public string ContentRootPath { get; set; } = contentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private void WriteTemplate(string sample, string relative, string content)
    {
        var path = Path.Combine(_root, "templates", "samples", sample, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static ServiceProvider Services(
        Type[]? entities = null, string[]? collections = null, Assembly[]? scanned = null, IHostEnvironment? environment = null)
    {
        var services = new ServiceCollection()
            .AddSingleton<IEntityTypeCollector>(new StubCollector(entities ?? []))
            .AddSingleton<IMetadataProvider>(new CachedMetadataProvider(
                [.. (collections ?? []).Select(n => new CollectionMetadata { Name = n, Label = n, Fields = [], FieldGroups = [] })]));
        if (scanned is not null) services.AddSingleton(new ScannedAssemblies(scanned));
        if (environment is not null) services.AddSingleton(environment);
        return services.BuildServiceProvider();
    }

    private async Task<(int Code, string Out, string Err)> Run(
        ServiceProvider sp, string[] args, string? host = null, SampleInstallCommand.Seams? seams = null)
    {
        using (sp)
        {
            var (o, e) = (new StringWriter(), new StringWriter());
            var code = await SampleInstallCommand.RunAsync(args, sp, o, e, Clock, new SampleInstallCommand.Target(host ?? Host, RootNamespace), seams);
            return (code, o.ToString(), e.ToString());
        }
    }

    private Task<(int Code, string Out, string Err)> Run(ServiceProvider sp, params string[] args) => Run(sp, args, null, null);

    private string[] InstalledFiles(string? directory = null) =>
        Directory.EnumerateFiles(directory ?? Host, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(directory ?? Host, p).Replace('\\', '/')).Order().ToArray();

    [Fact]
    public void The_command_is_known_and_listed_among_the_available_commands()
    {
        MigrationCli.IsKnownCommand("sample:install").Should().BeTrue();
        MigrationCli.UnknownCommandMessage("nope").Should().Contain("sample:install");
    }

    [Fact]
    public async Task It_copies_the_template_with_the_host_namespace_and_prints_each_file_and_the_next_step()
    {
        var (code, stdout, stderr) = await Run(Services());

        code.Should().Be(MigrationCli.Success);
        stderr.Should().BeEmpty();
        InstalledFiles().Should().Equal("Acme.Host.csproj", "Content/Blog/Widget.cs", "Migrations/202610070304_CreateBlogSchema.cs");
        var widget = await File.ReadAllTextAsync(Path.Combine(Host, "Content", "Blog", "Widget.cs"));
        widget.Should().Contain("namespace Acme.Host.Content.Blog;").And.NotContain("{{");
        var migration = await File.ReadAllTextAsync(Path.Combine(Host, "Migrations", "202610070304_CreateBlogSchema.cs"));
        migration.Should().Contain("namespace Acme.Host.Migrations;").And.Contain("[Migration(202610070304, \"CreateBlogSchema\")]")
            .And.NotContain("{{").And.NotContain("\r");
        stdout.Should().Contain($"Created {Path.Combine(Host, "Content", "Blog", "Widget.cs")}")
            .And.Contain("202610070304_CreateBlogSchema.cs").And.Contain("./struo migrate");
    }

    [Fact]
    public async Task The_name_blog_is_accepted_and_is_the_default()
    {
        var (code, _, _) = await Run(Services(), "blog");

        code.Should().Be(MigrationCli.Success);
        InstalledFiles().Should().HaveCount(3);
    }

    [Fact]
    public async Task The_migration_version_moves_forward_past_a_taken_minute()
    {
        var migrations = Directory.CreateDirectory(Path.Combine(Host, "Migrations")).FullName;
        await File.WriteAllTextAsync(Path.Combine(migrations, "202610070304_Other.cs"), "");

        var (code, _, _) = await Run(Services());

        code.Should().Be(MigrationCli.Success);
        File.Exists(Path.Combine(migrations, "202610070305_CreateBlogSchema.cs")).Should().BeTrue();
    }

    [Fact]
    public async Task It_finds_the_template_directory_at_the_repository_root_above_the_host_project()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, ".git"), "gitdir: elsewhere");

        var (code, _, stderr) = await Run(Services());

        code.Should().Be(MigrationCli.Success, stderr);
        File.Exists(Path.Combine(Host, "Content", "Blog", "Widget.cs")).Should().BeTrue();
    }

    [Fact]
    public async Task A_host_directory_without_a_project_file_fails_in_one_line_and_writes_nothing()
    {
        var published = Directory.CreateDirectory(Path.Combine(_root, "published")).FullName;

        var (code, stdout, stderr) = await Run(Services(), [], published);

        code.Should().Be(MigrationCli.Failure);
        stdout.Should().BeEmpty();
        stderr.TrimEnd().Split('\n').Should().ContainSingle();
        stderr.Should().StartWith("sample:install failed: ").And.Contain("source tree");
        InstalledFiles(published).Should().BeEmpty();
    }

    [Theory]
    [InlineData(".git", true)]
    [InlineData("Outer.slnx", false)]
    [InlineData("Outer.sln", false)]
    public async Task The_walk_up_stops_at_the_solution_root_and_never_reaches_an_unrelated_templates_directory(
        string marker, bool isDirectory)
    {
        var repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        var path = Path.Combine(repo, marker);
        if (isDirectory) Directory.CreateDirectory(path);
        else await File.WriteAllTextAsync(path, "");
        var host = Directory.CreateDirectory(Path.Combine(repo, "src", "Host")).FullName;
        await File.WriteAllTextAsync(Path.Combine(host, "Host.csproj"), "<Project />");

        var (code, stdout, stderr) = await Run(Services(), [], host);

        code.Should().Be(MigrationCli.Failure);
        stdout.Should().BeEmpty();
        stderr.Should().StartWith("sample:install failed: ").And.Contain("templates/samples");
        InstalledFiles(host).Should().Equal("Host.csproj");
    }

    [Fact]
    public async Task The_solution_root_is_examined_before_the_walk_stops()
    {
        var repo = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        await File.WriteAllTextAsync(Path.Combine(repo, "Outer.slnx"), "");
        var host = Directory.CreateDirectory(Path.Combine(repo, "src", "Host")).FullName;
        await File.WriteAllTextAsync(Path.Combine(host, "Host.csproj"), "<Project />");
        Directory.Move(Path.Combine(_root, "templates"), Path.Combine(repo, "templates"));

        var (code, _, stderr) = await Run(Services(), [], host);

        code.Should().Be(MigrationCli.Success, stderr);
        File.Exists(Path.Combine(host, "Content", "Blog", "Widget.cs")).Should().BeTrue();
    }

    [Fact]
    public async Task An_existing_destination_file_stops_the_install_before_anything_is_written()
    {
        var existing = Path.Combine(Host, "Content", "Blog", "Widget.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        await File.WriteAllTextAsync(existing, "mine");

        var (code, stdout, stderr) = await Run(Services());

        code.Should().Be(MigrationCli.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain(existing);
        (await File.ReadAllTextAsync(existing)).Should().Be("mine");
        InstalledFiles().Should().Equal("Acme.Host.csproj", "Content/Blog/Widget.cs");
    }

    [Fact]
    public async Task An_existing_migration_of_the_same_name_stops_the_install()
    {
        var migrations = Directory.CreateDirectory(Path.Combine(Host, "Migrations")).FullName;
        var existing = Path.Combine(migrations, "202001010000_CreateBlogSchema.cs");
        await File.WriteAllTextAsync(existing, "");

        var (code, _, stderr) = await Run(Services());

        code.Should().Be(MigrationCli.Usage);
        stderr.Should().Contain(existing);
        InstalledFiles().Should().Equal("Acme.Host.csproj", "Migrations/202001010000_CreateBlogSchema.cs");
    }

    [Fact]
    public async Task A_migration_type_of_the_same_name_in_a_scanned_assembly_stops_the_install()
    {
        var (code, stdout, stderr) = await Run(Services(scanned: [typeof(Probes.SampleInstall.CreateBlogSchema).Assembly]));

        code.Should().Be(MigrationCli.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("migration 'CreateBlogSchema'").And.Contain(typeof(Probes.SampleInstall.CreateBlogSchema).Assembly.GetName().Name);
        InstalledFiles().Should().Equal("Acme.Host.csproj");
    }

    [Fact]
    public async Task A_scanned_assembly_without_such_a_migration_does_not_stop_the_install()
    {
        var (code, _, stderr) = await Run(Services(scanned: [typeof(SampleInstallCommand).Assembly]));

        code.Should().Be(MigrationCli.Success, stderr);
    }

    [Fact]
    public async Task A_registered_collection_with_a_sample_collection_name_stops_the_install()
    {
        var (code, stdout, stderr) = await Run(Services(collections: ["widget"]));

        code.Should().Be(MigrationCli.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("widget");
        InstalledFiles().Should().Equal("Acme.Host.csproj");
    }

    [Fact]
    public async Task A_registered_collection_named_after_a_multi_word_type_with_a_different_label_stops_the_install()
    {
        WriteTemplate("blog", "Content/Blog/WidgetThing.cs.template",
            "namespace {{RootNamespace}}.Content.Blog;\n\n[CmsCollection(\"Widget thing\")]\npublic sealed class WidgetThing { }\n");

        var (code, stdout, stderr) = await Run(Services(collections: ["widgetThing"]));

        code.Should().Be(MigrationCli.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("widgetThing");
        InstalledFiles().Should().Equal("Acme.Host.csproj");
    }

    [Fact]
    public async Task A_registered_collection_matching_an_explicit_collection_name_stops_the_install()
    {
        WriteTemplate("blog", "Content/Blog/Sprocket.cs.template",
            "namespace {{RootNamespace}}.Content.Blog;\n\n[CmsCollection(\"Sprocket\", Name = \"cog\")]\npublic sealed class Sprocket { }\n");

        var (code, _, stderr) = await Run(Services(collections: ["cog"]));

        code.Should().Be(MigrationCli.Usage);
        stderr.Should().Contain("cog");
    }

    [Fact]
    public async Task A_template_type_that_is_not_a_collection_is_not_compared_with_registered_collections()
    {
        WriteTemplate("blog", "Content/Blog/Faq.cs.template",
            "namespace {{RootNamespace}}.Content.Blog;\n\npublic sealed class Faq { }\n");

        var (code, _, stderr) = await Run(Services(collections: ["faq"]));

        code.Should().Be(MigrationCli.Success, stderr);
    }

    [Fact]
    public async Task A_registered_entity_type_with_a_sample_type_name_stops_the_install()
    {
        var (code, _, stderr) = await Run(Services([typeof(Widget)]));

        code.Should().Be(MigrationCli.Usage);
        stderr.Should().Contain("Widget");
        InstalledFiles().Should().Equal("Acme.Host.csproj");
    }

    [Fact]
    public async Task A_registered_entity_on_a_table_the_sample_creates_stops_the_install_naming_the_table()
    {
        WriteTemplate("blog", "Content/Blog/Sprocket.cs.template",
            "namespace {{RootNamespace}}.Content.Blog;\n\n[SugarTable(\"widgets\")]\npublic sealed class Sprocket { }\n");

        var (code, stdout, stderr) = await Run(Services([typeof(Gadget)]));

        code.Should().Be(MigrationCli.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("table 'widgets'");
        InstalledFiles().Should().Equal("Acme.Host.csproj");
    }

    [Fact]
    public async Task A_registered_entity_is_compared_by_its_table_attribute_and_not_by_its_type_name()
    {
        WriteTemplate("blog", "Content/Blog/Sprocket.cs.template",
            "namespace {{RootNamespace}}.Content.Blog;\n\n[SugarTable(\"gadget\")]\npublic sealed class Sprocket { }\n");

        var (code, _, stderr) = await Run(Services([typeof(Gadget)]));

        code.Should().Be(MigrationCli.Success, stderr);
    }

    [Fact]
    public async Task A_registered_entity_without_a_table_attribute_takes_its_type_name_as_the_table()
    {
        WriteTemplate("blog", "Content/Blog/Sprocket.cs.template",
            "namespace {{RootNamespace}}.Content.Blog;\n\n[SugarTable(\"bolt\")]\npublic sealed class Sprocket { }\n");

        var (code, _, stderr) = await Run(Services([typeof(Bolt)]));

        code.Should().Be(MigrationCli.Usage);
        stderr.Should().Contain("table 'bolt'");
    }

    [Fact]
    public async Task An_unknown_sample_name_is_a_usage_error_listing_the_available_names()
    {
        WriteTemplate("shop", "Content/Shop/Item.cs.template", "x");

        var (code, stdout, stderr) = await Run(Services(), "nope");

        code.Should().Be(MigrationCli.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("'nope'").And.Contain("blog, shop").And.Contain("Usage: sample:install");
        InstalledFiles().Should().Equal("Acme.Host.csproj");
    }

    [Fact]
    public async Task More_than_one_argument_or_an_option_is_a_usage_error()
    {
        (await Run(Services(), "blog", "extra")).Code.Should().Be(MigrationCli.Usage);
        (await Run(Services(), "--force")).Code.Should().Be(MigrationCli.Usage);
        InstalledFiles().Should().Equal("Acme.Host.csproj");
    }

    [Fact]
    public async Task A_missing_template_directory_fails_with_one_line_and_writes_nothing()
    {
        Directory.Delete(Path.Combine(_root, "templates"), true);

        var (code, stdout, stderr) = await Run(Services());

        code.Should().Be(MigrationCli.Failure);
        stdout.Should().BeEmpty();
        stderr.TrimEnd().Split('\n').Should().ContainSingle();
        stderr.Should().StartWith("sample:install failed: ").And.Contain("templates");
        InstalledFiles().Should().Equal("Acme.Host.csproj");
    }

    [Fact]
    public async Task A_failed_write_removes_the_files_and_the_directories_the_command_created()
    {
        var late = Path.Combine(Host, "Migrations", "202610070304_CreateBlogSchema.cs");
        var seams = new SampleInstallCommand.Seams(BeforeWrite: path =>
        {
            if (path != late) return;
            Directory.CreateDirectory(Path.GetDirectoryName(late)!);
            File.WriteAllText(late, "someone else's");
        });

        var (code, stdout, stderr) = await Run(Services(), [], null, seams);

        code.Should().Be(MigrationCli.Failure);
        stdout.Should().BeEmpty();
        stderr.Should().StartWith("sample:install failed: ").And.Contain(late);
        InstalledFiles().Should().Equal("Acme.Host.csproj", "Migrations/202610070304_CreateBlogSchema.cs");
        File.ReadAllText(late).Should().Be("someone else's");
        Directory.Exists(Path.Combine(Host, "Content")).Should().BeFalse("the command created Content/ and removes it again");
    }

    [Fact]
    public async Task A_created_file_that_cannot_be_removed_after_a_failed_write_is_named_on_stderr()
    {
        var late = Path.Combine(Host, "Migrations", "202610070304_CreateBlogSchema.cs");
        var first = Path.Combine(Host, "Content", "Blog", "Widget.cs");
        var seams = new SampleInstallCommand.Seams(
            BeforeWrite: path =>
            {
                if (path != late) return;
                Directory.CreateDirectory(Path.GetDirectoryName(late)!);
                File.WriteAllText(late, "someone else's");
            },
            DeleteFile: path => throw new IOException("locked: " + path));

        var (code, _, stderr) = await Run(Services(), [], null, seams);

        code.Should().Be(MigrationCli.Failure);
        stderr.Should().Contain($"could not remove {first}");
        File.Exists(first).Should().BeTrue();
        Directory.Exists(Path.GetDirectoryName(first)).Should().BeTrue("a directory that still holds a file is kept");
    }

    [Fact]
    public async Task The_cli_names_the_namespace_from_the_host_application_name()
    {
        var environment = new StubHostEnvironment("Acme.Other", Host);
        var (o, e) = (new StringWriter(), new StringWriter());
        using var sp = Services(environment: environment);

        var code = await MigrationCli.RunAsync(new MigrationCliInvocation("sample:install", [], []), sp, o, e, default);

        code.Should().Be(MigrationCli.Success, e.ToString());
        File.ReadAllText(Path.Combine(Host, "Content", "Blog", "Widget.cs")).Should().Contain("namespace Acme.Other.Content.Blog;");
    }

    [Theory]
    [InlineData("Acme-Host")]
    [InlineData("")]
    public async Task An_application_name_that_is_not_a_namespace_is_one_line_naming_the_value(string applicationName)
    {
        var environment = new StubHostEnvironment(applicationName, Host);
        var (o, e) = (new StringWriter(), new StringWriter());
        using var sp = Services(environment: environment);

        var code = await MigrationCli.RunAsync(new MigrationCliInvocation("sample:install", [], []), sp, o, e, default);

        code.Should().Be(MigrationCli.Failure);
        o.ToString().Should().BeEmpty();
        e.ToString().TrimEnd().Split('\n').Should().ContainSingle();
        e.ToString().Should().Contain($"'{applicationName}'").And.Contain("namespace");
        InstalledFiles().Should().Equal("Acme.Host.csproj");
    }
}
