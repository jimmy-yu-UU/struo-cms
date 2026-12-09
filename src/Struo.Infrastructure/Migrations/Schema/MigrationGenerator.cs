using System.Globalization;
using System.Text;
using Struo.Infrastructure.Persistence;

namespace Struo.Infrastructure.Migrations.Schema;

/// <summary>
/// What to generate: a class, its version, an optional namespace, and the table to create (null for an empty
/// skeleton). <c>AdditionalTables</c> are created after <c>Table</c>, in order, and deleted before it in reverse.
/// </summary>
public sealed record MigrationSpec(string ClassName, long Version, string? Namespace, ExpectedTable? Table)
{
    public IReadOnlyList<ExpectedTable> AdditionalTables { get; init; } = [];

    /// <summary><c>Table</c> followed by <c>AdditionalTables</c>; empty for an empty skeleton.</summary>
    internal IReadOnlyList<ExpectedTable> AllTables() => Table is null ? [] : [Table, .. AdditionalTables];
}

/// <summary>Writes the C# source of a FluentMigrator migration that creates the tables of a <see cref="MigrationSpec"/>.</summary>
public static class MigrationGenerator
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
        "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
        "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
        "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof",
        "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while"
    };

    public static string FileName(MigrationSpec spec) =>
        string.Create(CultureInfo.InvariantCulture, $"{spec.Version}_{spec.ClassName}.cs");

    /// <summary>
    /// True for a C# identifier that is not a keyword, has an upper-case letter (a name without one draws
    /// compiler warning CS8981), and is not the <see cref="StruoMigration"/> base class name.
    /// </summary>
    public static bool IsValidClassName(string name) =>
        IsIdentifier(name) && name.Any(char.IsAsciiLetterUpper) && name != nameof(StruoMigration);

    /// <summary>True for dot-separated segments that are each a C# identifier and not a keyword.</summary>
    public static bool IsValidNamespace(string ns) =>
        !string.IsNullOrEmpty(ns) && ns.Split('.').All(IsIdentifier);

    private static bool IsIdentifier(string name) =>
        !string.IsNullOrEmpty(name)
        && (char.IsAsciiLetter(name[0]) || name[0] == '_')
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
        && !Keywords.Contains(name);

    /// <exception cref="NotSupportedException">A column has no portable FluentMigrator mapping.</exception>
    public static string Generate(MigrationSpec spec)
    {
        var tables = spec.AllTables();
        var up = UpLinesOf(tables);
        var down = tables.Reverse().Select(t => $"Delete.Table({TableExpression(t)});").ToList();

        var sb = new StringBuilder();
        sb.Append("using FluentMigrator;\nusing Struo.Infrastructure.Migrations;\n");
        if (tables.Any(t => t.Columns.Any(c => TypeCall(c).UsesShape)))
            sb.Append("using Struo.Infrastructure.Persistence;\n");
        sb.Append('\n');
        if (spec.Namespace is not null)
            sb.Append("namespace ").Append(spec.Namespace).Append(";\n\n");
        sb.Append(string.Create(CultureInfo.InvariantCulture,
            $"[Migration({spec.Version}, {Lit(spec.ClassName)})]\n"));
        sb.Append("public sealed class ").Append(spec.ClassName).Append(" : StruoMigration\n{\n");
        AppendMethod(sb, "Up", up);
        sb.Append('\n');
        AppendMethod(sb, "Down", down);
        sb.Append("}\n");
        return sb.ToString();
    }

    private static void AppendMethod(StringBuilder sb, string name, IReadOnlyList<string> lines)
    {
        sb.Append("    public override void ").Append(name).Append("()\n    {\n");
        foreach (var line in lines)
            sb.Append(line.Length == 0 ? "" : "        ").Append(line).Append('\n');
        sb.Append("    }\n");
    }

    private static List<string> UpLinesOf(IReadOnlyList<ExpectedTable> tables)
    {
        var lines = new List<string>();
        foreach (var table in tables)
        {
            if (lines.Count > 0) lines.Add("");
            lines.AddRange(UpLines(table));
        }
        return lines;
    }

    private static List<string> UpLines(ExpectedTable table)
    {
        var tableExpr = TableExpression(table);
        var lines = new List<string> { $"Create.Table({tableExpr})" };
        for (var i = 0; i < table.Columns.Count; i++)
        {
            var end = i == table.Columns.Count - 1 ? ";" : "";
            lines.Add($"    {ColumnChain(table.Columns[i])}{end}");
        }
        if (table.Columns.Count == 0)
            lines[0] += ";";

        foreach (var index in table.Indexes)
        {
            lines.Add("");
            lines.AddRange(IndexLines(table, tableExpr, index));
        }
        return lines;
    }

    private static string TableExpression(ExpectedTable table) =>
        table.IsFrameworkTable ? $"FrameworkTable({Lit(table.LogicalName)})" : Lit(table.PhysicalName);

    private static string ColumnChain(ExpectedColumn c)
    {
        var sb = new StringBuilder($".WithColumn({Lit(c.Name)}){TypeCall(c).Call}");
        if (c.IsPrimaryKey) sb.Append(".PrimaryKey()");
        if (c.IsIdentity) sb.Append(".Identity()");
        if (!c.IsPrimaryKey) sb.Append(c.IsNullable ? ".Nullable()" : ".NotNullable()");
        return sb.ToString();
    }

    private static (string Call, bool UsesShape) TypeCall(ExpectedColumn c) => c.Category switch
    {
        ColumnCategory.String => (string.Create(CultureInfo.InvariantCulture, $".AsString({c.Length ?? 255})"), false),
        ColumnCategory.LongText => (c.IsJson ? ".AsJson(Db)" : ".AsLongText(Db)", false),
        ColumnCategory.DateTimeWithTimeZone => (".AsShape(ColumnShape.TimestampWithTimeZone, Db)", true),
        ColumnCategory.Integer => (".AsInt32()", false),
        ColumnCategory.BigInteger => (".AsInt64()", false),
        ColumnCategory.Decimal => (DecimalCall(c), false),
        ColumnCategory.Double => (".AsDouble()", false),
        ColumnCategory.Boolean => (".AsBoolean()", false),
        ColumnCategory.Guid => (".AsGuid()", false),
        ColumnCategory.DateTime => (".AsTimestamp(Db)", false),
        ColumnCategory.Binary => (".AsBinary(int.MaxValue)", false),
        _ => throw new NotSupportedException($"Column '{c.Name}' has no portable mapping")
    };

    private static string DecimalCall(ExpectedColumn c) =>
        c.Length is { } precision && c.Scale is { } scale
            ? string.Create(CultureInfo.InvariantCulture, $".AsDecimal({precision}, {scale})")
            : ".AsDecimal()";

    private static IEnumerable<string> IndexLines(ExpectedTable table, string tableExpr, ExpectedIndex index)
    {
        if (table.TranslationLogicalTable is not null && index.Columns.Count == 2
            && index.Name == TranslationSidecarIndexPolicy.IndexNameFor(table.TranslationLogicalTable))
        {
            yield return $"CreateTranslationUniqueIndex({tableExpr}, " +
                         $"{Lit(index.Columns[0])}, {Lit(index.Columns[1])});";
            yield break;
        }

        yield return $"Create.Index({IndexNameExpression(table, index.Name)}).OnTable({tableExpr})";
        for (var i = 0; i < index.Columns.Count; i++)
        {
            var last = i == index.Columns.Count - 1 && !index.IsUnique;
            yield return $"    .OnColumn({Lit(index.Columns[i])}).Ascending(){(last ? ";" : "")}";
        }
        if (index.IsUnique)
            yield return "    .WithOptions().Unique();";
    }

    private static string IndexNameExpression(ExpectedTable table, string name)
    {
        var at = table.IsFrameworkTable ? name.IndexOf(table.PhysicalName, StringComparison.Ordinal) : -1;
        if (at < 0)
            return Lit(name);
        var head = name[..at];
        var tail = name[(at + table.PhysicalName.Length)..];
        return $"$\"{EscapeBraces(Escape(head))}{{FrameworkTable({Lit(table.LogicalName)})}}{EscapeBraces(Escape(tail))}\"";
    }

    private static string Lit(string s) => $"\"{Escape(s)}\"";

    private static string Escape(string s) => s
        .Replace("\\", "\\\\").Replace("\"", "\\\"")
        .Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");

    private static string EscapeBraces(string s) => s.Replace("{", "{{").Replace("}", "}}");
}
