using AwesomeAssertions;
using Struo.Application.Configuration;
using Struo.Application.Metadata;
using Struo.Application.Query;
using Struo.Application.Security;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;
using Struo.Domain.Query;
using Xunit;

namespace Struo.Tests.Query;

// A many-to-one foreign key that is not a declared field is filterable, sortable and aggregatable, so it
// needs a read grant on its relation's target; a declared field is returned by a read and needs none.
public sealed class QueryValidatorForeignKeyReadTests
{
    private static readonly string[] OnlyOwner = ["owner"];
    private static readonly string[] OwnerAndPartner = ["owner", "partner"];

    private static RelationMetadata ManyToOne(string name, string foreignKey, string target) => new()
    {
        Name = name, Label = name, Kind = RelationKind.ManyToOne, TargetCollection = target,
        Interface = RelationInterface.Dropdown, ForeignKey = foreignKey,
    };

    private static readonly CollectionMetadata Owner = new()
    {
        Name = "owner", Label = "Owner", FieldGroups = [],
        Fields =
        [
            new FieldMetadata { Name = "name", Label = "Name", Interface = FieldInterface.Text },
            new FieldMetadata { Name = "declaredKey", Label = "Declared", Interface = FieldInterface.Uuid },
        ],
        Relations =
        [
            ManyToOne("declaredPartner", "declaredKey", "partner"),
            ManyToOne("boss", "bossId", "partner"),
            ManyToOne("parent", "parentId", "owner"),
        ],
    };

    private sealed class Grants(params string[] readable) : IPermissionService
    {
        public bool CanRead(string collection) => readable.Contains(collection);
        public bool CanWrite(string collection) => true;
        public bool CanDelete(string collection) => true;
        public IReadOnlyCollection<string> ReadableFields(string collection, IEnumerable<string> allFieldNames) => allFieldNames.ToList();
    }

    private sealed class NoGraph : IRelationshipGraph
    {
        public IReadOnlyList<RelationMetadata> Relations(string collection) => [];
        public RelationMetadata? Resolve(string collection, string relationName) => null;
        public IReadOnlyList<(string SourceCollection, string ForeignKey)> InboundRestrict(string targetCollection) => [];
    }

    private sealed class NoMetadata : IMetadataProvider
    {
        public IReadOnlyList<CollectionMetadata> GetCollections() => [];
        public CollectionMetadata? GetCollection(string name) => null;
    }

    private static void Validate(QueryModel query, params string[] readable) =>
        QueryValidator.Validate(query, Owner, new StruoQueryOptions(), new NoGraph(), new NoMetadata(), new Grants(readable));

    private static QueryModel Filtered(string field) =>
        new(null, new ComparisonFilter(field, QueryOperator.Eq, "x"), [], 0, 0, null);

    private static QueryModel Sorted(string field) => new(null, null, [new SortField(field, false)], 0, 0, null);

    private static QueryModel Aggregated(string field) =>
        new(null, null, [], 0, 0, null)
        {
            Aggregate = new AggregateSpec(new Dictionary<AggregateOp, IReadOnlyList<string>> { [AggregateOp.Count] = [field] }),
        };

    private static QueryModel Build(string shape, string field) => shape switch
    {
        "filter" => Filtered(field),
        "sort" => Sorted(field),
        "aggregate" => Aggregated(field),
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
    };

    public static TheoryData<string> Shapes => new() { "filter", "sort", "aggregate" };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void An_undeclared_key_needs_read_on_its_target(string shape)
    {
        var act = () => Validate(Build(shape, "bossId"), OnlyOwner);

        act.Should().Throw<PermissionDeniedException>($"the {shape} reaches the target's ids")
            .WithMessage("Read not permitted on 'partner'.");
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void An_undeclared_key_is_allowed_with_read_on_its_target(string shape)
    {
        var act = () => Validate(Build(shape, "bossId"), OwnerAndPartner);

        act.Should().NotThrow($"the {shape} is permitted");
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_declared_key_is_allowed_because_a_read_returns_it(string shape)
    {
        var act = () => Validate(Build(shape, "declaredKey"), OnlyOwner);

        act.Should().NotThrow($"the {shape} reveals nothing a read does not");
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_key_to_the_collection_itself_is_allowed(string shape)
    {
        var act = () => Validate(Build(shape, "parentId"), OnlyOwner);

        act.Should().NotThrow($"the {shape} targets the collection the caller reads");
    }
}
