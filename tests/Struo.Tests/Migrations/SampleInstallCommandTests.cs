using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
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
        WriteTemplate("blog", "Content/Blog/Widget.cs.template", WidgetTemplate);
        WriteTemplate("blog", "Migrations/CreateBlogSchema.cs.template", MigrationTemplate);
    }

    public void Dispose() => Directory.Delete(_root, true);

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Widget;

    private sealed class StubCollector(params Type[] types) : IEntityTypeCollector
    {
        public IReadOnlyList<Type> CollectForInitTables() => types;
    }

    private void WriteTemplate(string sample, string relative, string content)
    {
        var path = Path.Combine(_root, "templates", "samples", sample, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static ServiceProvider Services(Type[]? entities = null, params string[] collections) =>
        new ServiceCollection()
            .AddSingleton<IEntityTypeCollector>(new StubCollector(entities ?? []))
            .AddSingleton<IMetadataProvider>(new CachedMetadataProvider(
                [.. collections.Select(n => new CollectionMetadata { Name = n, Label = n, Fields = [], FieldGroups = [] })]))
            .BuildServiceProvider();

    private async Task<(int Code, string Out, string Err)> Run(ServiceProvider sp, params string[] args)
    {
        using (sp)
        {
            var (o, e) = (new StringWriter(), new StringWriter());
            var code = await SampleInstallCommand.RunAsync(args, sp, o, e, Clock, Host, RootNamespace);
            return (code, o.ToString(), e.ToString());
        }
    }

    private string[] InstalledFiles() =>
        Directory.EnumerateFiles(Host, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(Host, p).Replace('\\', '/')).Order().ToArray();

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
        InstalledFiles().Should().Equal("Content/Blog/Widget.cs", "Migrations/202610070304_CreateBlogSchema.cs");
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
        InstalledFiles().Should().HaveCount(2);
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
    public async Task It_finds_the_template_directory_from_a_host_directory_below_it()
    {
        var deeper = Directory.CreateDirectory(Path.Combine(Host, "bin", "x")).FullName;
        using var sp = Services();
        var (o, e) = (new StringWriter(), new StringWriter());

        var code = await SampleInstallCommand.RunAsync([], sp, o, e, Clock, deeper, RootNamespace);

        code.Should().Be(MigrationCli.Success);
        File.Exists(Path.Combine(deeper, "Content", "Blog", "Widget.cs")).Should().BeTrue();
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
        InstalledFiles().Should().Equal("Content/Blog/Widget.cs");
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
        InstalledFiles().Should().Equal("Migrations/202001010000_CreateBlogSchema.cs");
    }

    [Fact]
    public async Task A_registered_collection_with_a_sample_collection_name_stops_the_install()
    {
        var (code, stdout, stderr) = await Run(Services(null, "widget"));

        code.Should().Be(MigrationCli.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("Widget");
        InstalledFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task A_registered_entity_type_with_a_sample_type_name_stops_the_install()
    {
        var (code, _, stderr) = await Run(Services([typeof(Widget)]));

        code.Should().Be(MigrationCli.Usage);
        stderr.Should().Contain("Widget");
        InstalledFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task An_unknown_sample_name_is_a_usage_error_listing_the_available_names()
    {
        WriteTemplate("shop", "Content/Shop/Item.cs.template", "x");

        var (code, stdout, stderr) = await Run(Services(), "nope");

        code.Should().Be(MigrationCli.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("'nope'").And.Contain("blog, shop").And.Contain("Usage: sample:install");
        InstalledFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task More_than_one_argument_or_an_option_is_a_usage_error()
    {
        (await Run(Services(), "blog", "extra")).Code.Should().Be(MigrationCli.Usage);
        (await Run(Services(), "--force")).Code.Should().Be(MigrationCli.Usage);
        InstalledFiles().Should().BeEmpty();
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
        InstalledFiles().Should().BeEmpty();
    }
}
