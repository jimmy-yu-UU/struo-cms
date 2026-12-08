using Struo.Domain.Metadata.Enums;

namespace Struo.Domain.Metadata.Models;

public sealed record FieldMetadata
{
    public required string Name { get; init; }
    public required string Label { get; init; }
    public required FieldInterface Interface { get; init; }
    public bool Required { get; init; }
    public bool Searchable { get; init; }
    public bool Sortable { get; init; }
    public bool ReadOnly { get; init; }
    public bool Hidden { get; init; }
    public bool Translatable { get; init; }

    /// <summary>The property is marked <c>[SugarColumn(IsIgnore = true)]</c>, so the collection has no column for it. It can be selected but not filtered, sorted, faceted, aggregated or searched.</summary>
    public bool Ignored { get; init; }
    public int Sort { get; init; }
    public string? HelpText { get; init; }
    public string? Group { get; init; }

    /// <summary>Effective CMS-layer max length resolved by the scanner; null = unlimited.</summary>
    public int? MaxLength { get; init; }
    public IReadOnlyList<FieldOption>? Options { get; init; }

    /// <summary>Repeater child-object sub-field schema; null = not a Repeater.</summary>
    public IReadOnlyList<FieldMetadata>? Fields { get; init; }
    public bool IsSystem { get; init; }

    /// <summary>
    /// True when the server never sends the field's value or lets a query probe it: the field is <see cref="Hidden"/>,
    /// or it has the <see cref="FieldInterface.Password"/> interface, which is write-only. Every read and query
    /// path asks this one question. The schema and the write allow-list do not: a Password field stays in the schema
    /// so the admin can render its input, and both kinds of field stay writable.
    /// </summary>
    public bool IsNeverSent() => Hidden || Interface == FieldInterface.Password;
}
