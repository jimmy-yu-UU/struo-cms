using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Query;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Query;
using Struo.Infrastructure.Metadata;
using Struo.Tests.Metadata;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// A repeater row is blank when every sub-field a request body can set is missing. A computed or read-only
/// value-type sub-field never reads as missing, so it takes no part in the decision.
/// </summary>
public sealed class RepeaterBlankRowTests
{
    private static readonly RepeaterFieldValidator Validator = new();

    [CmsCollection("Blank row owner", Name = "brOwner")]
    public sealed class Owner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)]
        public List<RepeaterSubFieldNullabilityTests.ComputedRow> Rows { get; set; } = [];
    }

    [CmsCollection("Required blank row owner", Name = "brRequiredOwner")]
    public sealed class RequiredOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater, Required = true)]
        public List<RepeaterSubFieldNullabilityTests.ComputedRow> Rows { get; set; } = [];
    }

    private static List<RepeaterSubFieldNullabilityTests.ComputedRow> Run<T>(params string[] names) where T : new()
    {
        var meta = MetadataScanner.ScanTypes([typeof(T)]).Single();
        var field = meta.Fields.Single(f => f.Name == "rows");
        var pi = typeof(T).GetProperty("Rows")!;
        var entity = new T();
        pi.SetValue(entity, names.Select(n => new RepeaterSubFieldNullabilityTests.ComputedRow { Name = n }).ToList());

        Validator.ValidateAndNormalize(field, pi, entity);

        return (List<RepeaterSubFieldNullabilityTests.ComputedRow>)pi.GetValue(entity)!;
    }

    [Fact]
    public void A_row_whose_settable_fields_are_blank_is_dropped_despite_its_computed_values()
    {
        var kept = Run<Owner>("", "  ", "kept");

        kept.Select(r => r.Name).Should().Equal("kept");
    }

    [Fact]
    public void A_required_repeater_given_only_blank_rows_fails_as_required()
    {
        var act = () => Run<RequiredOwner>("", " ");

        act.Should().Throw<QueryException>().Which.Message.Should().Be("Field 'rows' is required.");
    }

    [Fact]
    public void A_row_with_one_settable_value_is_kept()
    {
        var kept = Run<RequiredOwner>("x");

        kept.Should().ContainSingle().Which.Name.Should().Be("x");
    }
}
