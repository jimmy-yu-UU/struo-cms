using AwesomeAssertions;
using SqlSugar;
using Struo.Domain.Metadata;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Infrastructure.Metadata;
using Xunit;

namespace Struo.Tests.Metadata;

// A Required top-level field of a value type is declared nullable: a key left out of a request binds a
// non-nullable property to the default of its type, which the Required check cannot tell from a value.
// Guid is exempt because the check treats Guid.Empty as missing.
public sealed class RequiredValueTypeFieldTests
{
    [CmsCollection("Int owner", Name = "rvtIntOwner")]
    public sealed class IntOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Weight", Interface = FieldInterface.Number, Required = true)] public int Weight { get; set; }
    }

    [CmsCollection("Long owner", Name = "rvtLongOwner")]
    public sealed class LongOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Weight", Interface = FieldInterface.Number, Required = true)] public long Weight { get; set; }
    }

    [CmsCollection("Decimal owner", Name = "rvtDecimalOwner")]
    public sealed class DecimalOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Price", Interface = FieldInterface.Number, Required = true)] public decimal Price { get; set; }
    }

    [CmsCollection("Double owner", Name = "rvtDoubleOwner")]
    public sealed class DoubleOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Ratio", Interface = FieldInterface.Number, Required = true)] public double Ratio { get; set; }
    }

    [CmsCollection("Bool owner", Name = "rvtBoolOwner")]
    public sealed class BoolOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Accepted", Interface = FieldInterface.Boolean, Required = true)] public bool Accepted { get; set; }
    }

    [CmsCollection("Date owner", Name = "rvtDateOwner")]
    public sealed class DateOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Due", Interface = FieldInterface.DateTime, Required = true)] public DateTime Due { get; set; }
    }

    [CmsCollection("Two offenders owner", Name = "rvtTwoOwner")]
    public sealed class TwoOffendersOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Weight", Interface = FieldInterface.Number, Required = true)] public int Weight { get; set; }
        [CmsField(Label = "Accepted", Interface = FieldInterface.Boolean, Required = true)] public bool Accepted { get; set; }
    }

    [CmsCollection("Nullable owner", Name = "rvtNullableOwner")]
    public sealed class NullableOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Weight", Interface = FieldInterface.Number, Required = true)] public int? Weight { get; set; }
        [CmsField(Label = "Total", Interface = FieldInterface.Number, Required = true)] public long? Total { get; set; }
        [CmsField(Label = "Price", Interface = FieldInterface.Number, Required = true)] public decimal? Price { get; set; }
        [CmsField(Label = "Ratio", Interface = FieldInterface.Number, Required = true)] public double? Ratio { get; set; }
        [CmsField(Label = "Accepted", Interface = FieldInterface.Boolean, Required = true)] public bool? Accepted { get; set; }
        [CmsField(Label = "Due", Interface = FieldInterface.DateTime, Required = true)] public DateTime? Due { get; set; }
    }

    [CmsCollection("Guid owner", Name = "rvtGuidOwner")]
    public sealed class GuidOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Parent", Interface = FieldInterface.Text, Required = true)] public Guid ParentId { get; set; }
        [CmsField(Label = "Name", Interface = FieldInterface.Text, Required = true)] public string Name { get; set; } = "";
    }

    [CmsCollection("Optional owner", Name = "rvtOptionalOwner")]
    public sealed class OptionalOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Active", Interface = FieldInterface.Boolean)] public bool IsActive { get; set; }
        [CmsField(Label = "Weight", Interface = FieldInterface.Number)] public int Weight { get; set; }
        public int Hits { get; set; }
    }

    [CmsCollection("Computed owner", Name = "rvtComputedOwner")]
    public sealed class ComputedOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Name", Interface = FieldInterface.Text)] public string Name { get; set; } = "";
        [SugarColumn(IsIgnore = true)]
        [CmsField(Label = "Length", Interface = FieldInterface.Number, Required = true, ReadOnly = true)] public int Length => Name.Length;
        [SugarColumn(IsIgnore = true)]
        [CmsField(Label = "Created", Interface = FieldInterface.DateTime, Required = true, ReadOnly = true)] public DateTime Created { get; private set; }
    }

    [CmsCollection("Read-only owner", Name = "rvtReadOnlyOwner")]
    public sealed class ReadOnlyOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Weight", Interface = FieldInterface.Number, Required = true, ReadOnly = true)] public int Weight { get; set; }
    }

    [CmsCollection("Ignored owner", Name = "rvtIgnoredOwner")]
    public sealed class IgnoredOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [SugarColumn(IsIgnore = true)]
        [CmsField(Label = "Weight", Interface = FieldInterface.Number, Required = true)] public int Weight { get; set; }
    }

    public sealed class TranslatedTexts
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        public Guid TranslatedOwnerId { get; set; }
        public string Locale { get; set; } = "";
        [CmsField(Label = "Rank", Interface = FieldInterface.Number, Required = true)] public int Rank { get; set; }
    }

    [CmsCollection("Translated owner", Name = "rvtTranslatedOwner")]
    public sealed class TranslatedOwner
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsTranslations(typeof(TranslatedTexts))]
        [SugarColumn(IsIgnore = true)]
        public List<TranslatedTexts> Translations { get; set; } = [];
    }

    private static string Message(string owner, string property, string type) =>
        $"Field '{owner}.{property}' is {(type is "int" ? "an" : "a")} {type} property with Required = true. " +
        $"Declare it as {type}?: a value left out of a request is stored as the default of {type}, " +
        "so Required can never fail.";

    public static TheoryData<Type, string> Offenders() => new()
    {
        { typeof(IntOwner), Message("IntOwner", "Weight", "int") },
        { typeof(LongOwner), Message("LongOwner", "Weight", "long") },
        { typeof(DecimalOwner), Message("DecimalOwner", "Price", "decimal") },
        { typeof(DoubleOwner), Message("DoubleOwner", "Ratio", "double") },
        { typeof(BoolOwner), Message("BoolOwner", "Accepted", "bool") },
        { typeof(DateOwner), Message("DateOwner", "Due", "DateTime") },
    };

    [Theory]
    [MemberData(nameof(Offenders))]
    public void A_required_non_nullable_value_type_field_is_rejected_with_the_nullable_form_to_declare(Type owner, string expected)
    {
        var act = () => MetadataScanner.ScanTypes([owner]);

        act.Should().Throw<MetadataException>().Which.Message.Should().Be(expected);
    }

    [Fact]
    public void Several_offending_fields_report_the_first_in_declaration_order()
    {
        var act = () => MetadataScanner.ScanTypes([typeof(TwoOffendersOwner)]);

        act.Should().Throw<MetadataException>().Which.Message.Should().Be(Message("TwoOffendersOwner", "Weight", "int"));
    }

    [Fact]
    public void An_ignored_column_is_still_bound_by_a_request_so_it_is_rejected()
    {
        var act = () => MetadataScanner.ScanTypes([typeof(IgnoredOwner)]);

        act.Should().Throw<MetadataException>().Which.Message.Should().Be(Message("IgnoredOwner", "Weight", "int"));
    }

    [Fact]
    public void A_read_only_field_with_a_setter_is_rejected_because_the_check_runs_on_the_bound_value()
    {
        var act = () => MetadataScanner.ScanTypes([typeof(ReadOnlyOwner)]);

        act.Should().Throw<MetadataException>().Which.Message.Should().Be(Message("ReadOnlyOwner", "Weight", "int"));
    }

    [Theory]
    [InlineData(typeof(NullableOwner))]
    [InlineData(typeof(GuidOwner))]
    [InlineData(typeof(OptionalOwner))]
    [InlineData(typeof(ComputedOwner))]
    [InlineData(typeof(TranslatedOwner))]
    public void Nullable_guid_string_optional_computed_and_translated_fields_pass(Type owner)
    {
        var act = () => MetadataScanner.ScanTypes([owner]);

        act.Should().NotThrow();
    }
}
