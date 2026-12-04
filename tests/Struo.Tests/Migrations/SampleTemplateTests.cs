using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Struo.Application.Metadata;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Migrations.Commands;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Migrations;

/// <summary>
/// Keeps the uncompiled blog template honest without compiling it: its files carry the placeholders the
/// install command fills in, and the entities it declares match the tables its migration creates. The CI
/// job that runs <c>sample:install</c>, builds the host and applies the migration is the compile check.
/// </summary>
public sealed partial class SampleTemplateTests
{
    private static readonly string BlogDirectory = Path.Combine(RepoRoot.Find(), "templates", "samples", "blog");

    [GeneratedRegex("""\[SugarTable\("([^"]+)"\)\]""")]
    private static partial Regex EntityTable();

    [GeneratedRegex(@"\[SugarIndex\(""([^""]+)""")]
    private static partial Regex EntityIndex();

    [GeneratedRegex("""Create\.Table\((?:"([^"]+)"|(\w+))\)""")]
    private static partial Regex MigrationTable();

    [GeneratedRegex("""Create\.Index\("([^"]+)"\)""")]
    private static partial Regex MigrationIndex();

    [GeneratedRegex("""\{\{(\w+)\}\}""")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"^Migrations/\d{12}_CreateBlogSchema\.cs$")]
    private static partial Regex InstalledMigrationPath();

    [GeneratedRegex(@"(?<![\w.:])Struo\.[A-Za-z]")]
    private static partial Regex StruoQualifiedName();

    // With a root namespace such as MyCompany.Struo.Api, `Struo` inside the namespace block binds to
    // MyCompany.Struo, so a name written `Struo.Domain.X` there fails to resolve. Usings above the
    // namespace declaration bind from the global namespace, and `global::Struo.` is explicit.
    [Fact]
    public void No_template_body_names_a_Struo_type_through_a_name_that_starts_with_Struo()
    {
        var offenders = Directory.EnumerateFiles(BlogDirectory, "*.cs.template", SearchOption.AllDirectories)
            .SelectMany(file =>
            {
                var text = Text(file);
                var body = text[Math.Max(text.IndexOf("\nnamespace ", StringComparison.Ordinal), 0)..];
                return body.Split('\n').Select((line, index) => (file, line, number: index + 1))
                    .Where(x => StruoQualifiedName().IsMatch(x.line));
            })
            .Select(x => $"{Path.GetFileName(x.file)}: {x.line.Trim()}")
            .ToList();

        offenders.Should().BeEmpty("a using directive above the namespace or a global:: prefix binds whatever the root namespace is");
    }

    private static IEnumerable<string> TemplateFiles(string subdirectory) =>
        Directory.EnumerateFiles(Path.Combine(BlogDirectory, subdirectory), "*.cs.template", SearchOption.AllDirectories);

    private static string Text(string path) => File.ReadAllText(path);

    [Fact]
    public void The_template_directory_holds_only_template_files()
    {
        var files = Directory.EnumerateFiles(Path.Combine(RepoRoot.Find(), "templates"), "*", SearchOption.AllDirectories);

        files.Should().OnlyContain(f => f.EndsWith(".cs.template", StringComparison.Ordinal),
            "a .cs or project file under templates/ would be compiled or analysed as part of the solution");
    }

    [Fact]
    public void Every_template_file_uses_only_the_two_known_placeholders()
    {
        var names = Directory.EnumerateFiles(BlogDirectory, "*", SearchOption.AllDirectories)
            .SelectMany(f => Placeholder().Matches(Text(f)).Select(m => m.Groups[1].Value)).Distinct();

        names.Should().BeSubsetOf(["RootNamespace", "MigrationVersion"]);
    }

    [Fact]
    public void Entities_and_migration_declare_namespaces_under_the_placeholder_root()
    {
        TemplateFiles("Content").Should().HaveCount(6).And.OnlyContain(f => Text(f).Contains("namespace {{RootNamespace}}.Content.Blog;"));
        Text(Path.Combine(BlogDirectory, "Migrations", "CreateBlogSchema.cs.template"))
            .Should().Contain("namespace {{RootNamespace}}.Migrations;").And.Contain("[Migration({{MigrationVersion}}, \"CreateBlogSchema\")]");
    }

    [Fact]
    public void No_template_file_names_the_removed_sample_project()
    {
        Directory.EnumerateFiles(BlogDirectory, "*", SearchOption.AllDirectories)
            .Should().OnlyContain(f => !Text(f).Contains("Struo.Sample", StringComparison.Ordinal));
    }

    [Fact]
    public void The_migration_creates_exactly_the_tables_and_indexes_the_entities_declare()
    {
        var entities = TemplateFiles("Content").Select(Text).ToList();
        var migration = Text(Path.Combine(BlogDirectory, "Migrations", "CreateBlogSchema.cs.template"));

        var entityTables = entities.SelectMany(e => EntityTable().Matches(e)).Select(m => m.Groups[1].Value);
        var migrationTables = MigrationTable().Matches(migration)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : ConstantFor(migration, m.Groups[2].Value));

        migrationTables.Should().BeEquivalentTo(entityTables);
        MigrationIndex().Matches(migration).Select(m => m.Groups[1].Value)
            .Should().BeEquivalentTo(entities.SelectMany(e => EntityIndex().Matches(e)).Select(m => m.Groups[1].Value));
    }

    private static string ConstantFor(string migration, string name) =>
        Regex.Match(migration, $"""const string {name} = "([^"]+)";""").Groups[1].Value;

    [Fact]
    public async Task Installing_the_real_template_writes_the_entities_and_the_migration_under_the_host_namespace()
    {
        using var sp = new ServiceCollection()
            .AddSingleton<IEntityTypeCollector>(new NoEntities())
            .AddSingleton<IMetadataProvider>(new CachedMetadataProvider([]))
            .BuildServiceProvider();
        var (o, e) = (new StringWriter(), new StringWriter());
        // The command finds the template directory by walking up from the host directory, so the host
        // directory sits inside the repository.
        var host = Directory.CreateDirectory(Path.Combine(RepoRoot.Find(), "tests", "Struo.Tests", "obj", "sample-template-" + Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Path.Combine(host, "Acme.Host.csproj"), "<Project />");
        try
        {
            var code = await SampleInstallCommand.RunAsync([], sp, o, e, TimeProvider.System, new SampleInstallCommand.Target(host, "Acme.Host"));

            code.Should().Be(MigrationCli.Success, e.ToString());
            var files = Directory.EnumerateFiles(host, "*.cs", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(host, p).Replace('\\', '/')).Order().ToList();
            files.Should().HaveCount(7).And.Contain(["Content/Blog/Article.cs", "Content/Blog/FaqItem.cs"])
                .And.ContainSingle(f => InstalledMigrationPath().IsMatch(f));
            Directory.EnumerateFiles(host, "*.cs", SearchOption.AllDirectories)
                .Select(Text).Should().OnlyContain(t => !t.Contains("{{") && t.Contains("namespace Acme.Host."));
        }
        finally { Directory.Delete(host, true); }
    }

    private sealed class NoEntities : IEntityTypeCollector
    {
        public IReadOnlyList<Type> CollectForInitTables() => [];
    }
}
