using AwesomeAssertions;
using SqlSugar;
using Struo.Domain.Metadata;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Infrastructure.Metadata;
using Xunit;

namespace Struo.Tests.Metadata;

// A Repeater sub-field of a value type is declared nullable: a key left out of a row binds to the type's
// default, which Required and the blank-row rule cannot tell from a value.
public sealed class RepeaterSubFieldNullabilityTests
{
    public enum Colour { Red, Green }

    public sealed class IntRow { [CmsField(Label = "Qty", Interface = FieldInterface.Number)] public int Qty { get; set; } }
    public sealed class BoolRow { [CmsField(Label = "On", Interface = FieldInterface.Boolean)] public bool On { get; set; } }
    public sealed class DateRow { [CmsField(Label = "When", Interface = FieldInterface.DateTime)] public DateTime When { get; set; } }
    public sealed class DecimalRow { [CmsField(Label = "Price", Interface = FieldInterface.Number)] public decimal Price { get; set; } }
    public sealed class GuidRow { [CmsField(Label = "Ref", Interface = FieldInterface.Text)] public Guid Ref { get; set; } }
    public sealed class EnumRow { [CmsField(Label = "Tone", Interface = FieldInterface.Select)] public Colour Tone { get; set; } }

    public sealed class NullableRow
    {
        [CmsField(Label = "Qty", Interface = FieldInterface.Number)] public int? Qty { get; set; }
        [CmsField(Label = "On", Interface = FieldInterface.Boolean)] public bool? On { get; set; }
        [CmsField(Label = "When", Interface = FieldInterface.DateTime)] public DateTime? When { get; set; }
        [CmsField(Label = "Price", Interface = FieldInterface.Number)] public decimal? Price { get; set; }
        [CmsField(Label = "Ref", Interface = FieldInterface.Text)] public Guid? Ref { get; set; }
        [CmsField(Label = "Name", Interface = FieldInterface.Text)] public string Name { get; set; } = "";
    }

    public sealed class ComputedRow
    {
        [CmsField(Label = "Name", Interface = FieldInterface.Text)] public string Name { get; set; } = "";
        [CmsField(Label = "Length", Interface = FieldInterface.Number, ReadOnly = true)] public int Length => Name.Length;
        [CmsField(Label = "Created", Interface = FieldInterface.DateTime, ReadOnly = true)] public DateTime Created { get; private set; }
    }

    public sealed class SettableReadOnlyRow
    {
        [CmsField(Label = "Qty", Interface = FieldInterface.Number, ReadOnly = true)] public int Qty { get; set; }
    }

    public sealed class PlainValueRow
    {
        [CmsField(Label = "Name", Interface = FieldInterface.Text)] public string Name { get; set; } = "";
        public int Hits { get; set; }
    }

    public sealed class TwoOffendersRow
    {
        [CmsField(Label = "Qty", Interface = FieldInterface.Number)] public int Qty { get; set; }
        [CmsField(Label = "On", Interface = FieldInterface.Boolean)] public bool On { get; set; }
    }

    [CmsCollection("Int owner", Name = "rsnIntOwner")]
    public sealed class IntOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<IntRow> Rows { get; set; } = [];
    }

    [CmsCollection("Bool owner", Name = "rsnBoolOwner")]
    public sealed class BoolOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<BoolRow> Rows { get; set; } = [];
    }

    [CmsCollection("Date owner", Name = "rsnDateOwner")]
    public sealed class DateOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<DateRow> Rows { get; set; } = [];
    }

    [CmsCollection("Decimal owner", Name = "rsnDecimalOwner")]
    public sealed class DecimalOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<DecimalRow> Rows { get; set; } = [];
    }

    [CmsCollection("Guid owner", Name = "rsnGuidOwner")]
    public sealed class GuidOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<GuidRow> Rows { get; set; } = [];
    }

    [CmsCollection("Enum owner", Name = "rsnEnumOwner")]
    public sealed class EnumOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<EnumRow> Rows { get; set; } = [];
    }

    [CmsCollection("Nullable owner", Name = "rsnNullableOwner")]
    public sealed class NullableOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<NullableRow> Rows { get; set; } = [];
    }

    [CmsCollection("Computed owner", Name = "rsnComputedOwner")]
    public sealed class ComputedOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<ComputedRow> Rows { get; set; } = [];
    }

    [CmsCollection("Settable read-only owner", Name = "rsnSettableOwner")]
    public sealed class SettableReadOnlyOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<SettableReadOnlyRow> Rows { get; set; } = [];
    }

    [CmsCollection("Plain owner", Name = "rsnPlainOwner")]
    public sealed class PlainValueOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<PlainValueRow> Rows { get; set; } = [];
    }

    [CmsCollection("Two offenders owner", Name = "rsnTwoOwner")]
    public sealed class TwoOffendersOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<TwoOffendersRow> Rows { get; set; } = [];
    }

    [CmsCollection("Top level owner", Name = "rsnTopLevelOwner")]
    public sealed class TopLevelOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Qty", Interface = FieldInterface.Number)] public int Qty { get; set; }
        [CmsField(Label = "On", Interface = FieldInterface.Boolean)] public bool On { get; set; }
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<NullableRow> Rows { get; set; } = [];
    }

    [CmsCollection("Ignored owner", Name = "rsnIgnoredOwner")]
    public sealed class IgnoredOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [SugarColumn(IsIgnore = true)]
        [CmsField(Label = "Rows", Interface = FieldInterface.Repeater)] public List<IntRow> Rows { get; set; } = [];
    }

    private static string Message(string owner, string row, string property, string type) =>
        $"Sub-field '{row}.{property}' of Repeater '{owner}.Rows' is {(type is "int" ? "an" : "a")} {type} property. " +
        $"Declare it as {type}?: a value left out of a row is stored as the default of {type}, " +
        "so Required can never fail and a blank row is never dropped.";

    public static TheoryData<Type, string> Offenders() => new()
    {
        { typeof(IntOwner), Message("IntOwner", "IntRow", "Qty", "int") },
        { typeof(BoolOwner), Message("BoolOwner", "BoolRow", "On", "bool") },
        { typeof(DateOwner), Message("DateOwner", "DateRow", "When", "DateTime") },
        { typeof(DecimalOwner), Message("DecimalOwner", "DecimalRow", "Price", "decimal") },
        { typeof(GuidOwner), Message("GuidOwner", "GuidRow", "Ref", "Guid") },
    };

    [Theory]
    [MemberData(nameof(Offenders))]
    public void A_non_nullable_value_type_sub_field_is_rejected_with_the_nullable_form_to_declare(Type owner, string expected)
    {
        var act = () => MetadataScanner.ScanTypes([owner]);

        act.Should().Throw<MetadataException>().Which.Message.Should().Be(expected);
    }

    [Fact]
    public void An_enum_sub_field_is_rejected_by_the_type_check_that_runs_first()
    {
        var act = () => MetadataScanner.ScanTypes([typeof(EnumOwner)]);

        act.Should().Throw<MetadataException>().Which.Message
            .Should().Contain("Sub-field 'EnumRow.Tone' of Repeater 'EnumOwner.Rows'").And.Contain("no field interface accepts Colour");
    }

    [Fact]
    public void Several_offending_sub_fields_report_the_first_in_declaration_order()
    {
        var act = () => MetadataScanner.ScanTypes([typeof(TwoOffendersOwner)]);

        act.Should().Throw<MetadataException>().Which.Message.Should().Be(Message("TwoOffendersOwner", "TwoOffendersRow", "Qty", "int"));
    }

    [Theory]
    [InlineData(typeof(NullableOwner))]
    [InlineData(typeof(ComputedOwner))]
    [InlineData(typeof(PlainValueOwner))]
    [InlineData(typeof(IgnoredOwner))]
    public void Nullable_string_computed_and_non_field_properties_pass(Type owner)
    {
        var act = () => MetadataScanner.ScanTypes([owner]);

        act.Should().NotThrow();
    }

    [Fact]
    public void A_top_level_value_type_field_is_not_rejected()
    {
        var fields = MetadataScanner.ScanTypes([typeof(TopLevelOwner)]).Single().Fields.Select(f => f.Name);

        fields.Should().Contain(["qty", "on"]);
    }

    [Fact]
    public void A_settable_read_only_value_type_sub_field_is_refused_by_the_read_only_check_first()
    {
        var act = () => MetadataScanner.ScanTypes([typeof(SettableReadOnlyOwner)]);

        act.Should().Throw<MetadataException>().Which.Message.Should().Contain("declares ReadOnly = true");
    }
}
