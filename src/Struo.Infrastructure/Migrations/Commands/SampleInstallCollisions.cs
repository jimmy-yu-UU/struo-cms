using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentMigrator;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Struo.Application.Metadata;
using Struo.Infrastructure.Metadata;

namespace Struo.Infrastructure.Migrations.Commands;

/// <summary>
/// What a sample's template files would add to the host project, compared with what the host already
/// registers: collection names, entity type names, table names and migration names.
/// </summary>
internal static partial class SampleInstallCollisions
{
    [GeneratedRegex("""^public\s+(?:sealed\s+)?(?:class|record|struct|enum)\s+(\w+)""", RegexOptions.Multiline)]
    private static partial Regex DeclarationPattern();

    [GeneratedRegex("""\[CmsCollection\(""")]
    private static partial Regex CollectionAttribute();

    [GeneratedRegex(""""\[CmsCollection\([^\]]*?\bName\s*=\s*"([^"]+)"""")]
    private static partial Regex ExplicitCollectionName();

    [GeneratedRegex("""\[SugarTable\("([^"]+)"\)\]""")]
    private static partial Regex TableAttribute();

    /// <summary>The names the template files declare. A table is the lower-cased <c>[SugarTable]</c> name.</summary>
    internal sealed record Declared(
        IReadOnlyList<string> Types, IReadOnlyList<string> Collections, IReadOnlyList<string> Tables);

    internal static Declared Read(IEnumerable<string> templateFiles)
    {
        List<string> types = [], collections = [], tables = [];
        foreach (var text in templateFiles.Select(File.ReadAllText))
        {
            var declared = DeclarationPattern().Matches(text).Select(m => m.Groups[1].Value).ToList();
            types.AddRange(declared);
            if (declared.Count > 0 && CollectionAttribute().IsMatch(text))
                collections.Add(ExplicitCollectionName().Match(text) is { Success: true } named
                    ? named.Groups[1].Value
                    : JsonNamingPolicy.CamelCase.ConvertName(declared[0]));
            tables.AddRange(TableAttribute().Matches(text).Select(m => m.Groups[1].Value.ToLowerInvariant()));
        }
        return new Declared([.. types.Distinct()], [.. collections.Distinct()], [.. tables.Distinct()]);
    }

    /// <summary>One line per name the declared set shares with the host's registered metadata and migrations.</summary>
    internal static List<string> Find(Declared declared, string migrationName, IServiceProvider services)
    {
        var clashes = new List<string>();

        var metadata = services.GetRequiredService<IMetadataProvider>();
        clashes.AddRange(declared.Collections.Where(name => metadata.GetCollection(name) is not null)
            .Select(name => $"collection '{name}'"));

        var registered = services.GetRequiredService<IEntityTypeCollector>().CollectForInitTables()
            .Concat(FrameworkEntityTypes.All).Distinct().ToList();
        var typeNames = registered.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        clashes.AddRange(declared.Types.Where(typeNames.Contains).Select(name => $"type '{name}'"));

        var tableNames = registered.Select(TableOf).ToHashSet(StringComparer.Ordinal);
        clashes.AddRange(declared.Tables.Where(tableNames.Contains).Select(name => $"table '{name}'"));

        if (services.GetService<ScannedAssemblies>() is { } scanned)
            clashes.AddRange(scanned.All
                .Where(assembly => DeclaresMigration(assembly, migrationName))
                .Select(assembly => $"migration '{migrationName}' in assembly {assembly.GetName().Name}"));

        return clashes;
    }

    private static string TableOf(Type entity) =>
        (entity.GetCustomAttribute<SugarTable>()?.TableName is { Length: > 0 } name ? name : entity.Name).ToLowerInvariant();

    private static bool DeclaresMigration(Assembly assembly, string migrationName)
    {
        Type?[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = ex.Types; }
        return types.Any(t => t is not null && t.Name == migrationName && t.GetCustomAttribute<MigrationAttribute>() is not null);
    }
}
