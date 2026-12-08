using Struo.Domain.Metadata.Enums;

namespace Struo.Domain.Metadata.Models;

public sealed record CollectionMetadata
{
    public required string Name { get; init; }
    public required string Label { get; init; }
    public string? Icon { get; init; }
    public string? Group { get; init; }
    public string? DefaultDisplayField { get; init; }

    /// <summary>
    /// When true, generic-CRUD writes (create/update/delete) require a super-admin regardless of
    /// per-collection RBAC grants. Guards a collection whose writes could escalate a caller's
    /// privilege. See <c>CmsCollectionAttribute.AdminOnly</c>.
    /// </summary>
    public bool AdminOnly { get; init; }

    /// <summary>Omit from the admin sidebar/nav (presentation only). See CmsCollectionAttribute.Hidden.</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// False when the generic items API refuses to create rows. See <c>CmsCollectionAttribute.Creatable</c>.
    /// </summary>
    public bool Creatable { get; init; } = true;

    /// <summary>
    /// When true, the collection's entity implements <see cref="Struo.Domain.Auditing.ISoftDeletable"/>:
    /// DELETE marks the row (DeletedAt set) instead of removing it, reads exclude it by default, and a
    /// restore/purge surface applies. Derived by the scanner from the interface — no attribute.
    /// </summary>
    public bool SoftDelete { get; init; }

    /// <summary>
    /// When true, the collection is revisioned: create/update append a snapshot to the `Revision` table
    /// and a revert surface applies. Derived by the scanner from `[CmsCollection(Revisions=true)]`.
    /// </summary>
    public bool Revisions { get; init; }
    public required IReadOnlyList<FieldGroupMetadata> FieldGroups { get; init; }
    public required IReadOnlyList<FieldMetadata> Fields { get; init; }
    public IReadOnlyList<RelationMetadata> Relations { get; init; } = [];

    /// <summary>
    /// True when a reader may name the foreign key of <paramref name="relation"/> as a field of this collection:
    /// the relation is many-to-one with a foreign key, and no field of that name is never sent
    /// (<see cref="FieldMetadata.IsNeverSent"/>). A key whose field is never sent is refused by name like any hidden
    /// field; the relation object keeps its own name.
    /// </summary>
    public bool OffersForeignKey(RelationMetadata relation) =>
        relation is { Kind: RelationKind.ManyToOne, ForeignKey: { } key }
        && !Fields.Any(f => f.IsNeverSent() && string.Equals(f.Name, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Translation sidecar metadata, or null when the collection has no translatable fields.</summary>
    public TranslationMetadata? Translation { get; init; }

    /// <summary>
    /// The names a body never sets, compared ignoring case: the system and <c>ReadOnly</c> fields, and on a
    /// soft-deletable collection <c>deletedAt</c> and <c>deletedBy</c>, which the soft-delete machinery stamps.
    /// </summary>
    public IReadOnlySet<string> ServerOwnedKeyNames() => ServerOwnedKeyNames(Fields, SoftDelete);

    /// <summary>The names <see cref="ServerOwnedKeyNames()"/> returns for <paramref name="fields"/>.</summary>
    public static IReadOnlySet<string> ServerOwnedKeyNames(IEnumerable<FieldMetadata> fields, bool softDelete)
    {
        var names = fields.Where(f => f.IsSystem || f.ReadOnly).Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (softDelete) names.UnionWith(SoftDeleteKeyNames);
        return names;
    }

    private static readonly string[] SoftDeleteKeyNames = ["deletedAt", "deletedBy"];
}
