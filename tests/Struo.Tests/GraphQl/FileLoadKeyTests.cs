using AwesomeAssertions;
using Struo.Domain.Query;
using Xunit;
using static Struo.Api.GraphQl.FileFieldResolvers;

namespace Struo.Tests.GraphQl;

// Two loads of one file share a batch only when their locale and nested selection are the same.
public class FileLoadKeyTests
{
    private static readonly Guid Id = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static FileLoadKey Key(string? locale, FilterNode? filter, string relation = "folder") =>
        new(Id, locale, new DeepSpec(new Dictionary<string, DeepRelationSpec>
        {
            [relation] = new(null, null) { Filter = filter },
        }));

    private static LogicalFilter Group(params FilterNode[] children) => new(LogicalOperator.And, children);

    private static readonly string[] ListAB = ["a", "b"];
    private static readonly string[] OtherListAB = ["a", "b"];
    private static readonly string[] ListAC = ["a", "c"];

    private static ComparisonFilter Name(object value) => new("name", QueryOperator.Eq, value);

    [Fact]
    public void Specs_that_differ_only_inside_a_logical_filter_get_different_keys()
    {
        var first = Key("en", Group(Name("a"), Name("b")));
        var second = Key("en", Group(Name("a"), Name("c")));

        first.Should().NotBe(second);
        first.Shape.Should().NotBe(second.Shape);
    }

    [Fact]
    public void Filter_values_that_are_lists_are_compared_by_content()
    {
        Key("en", Name(ListAB)).Should().NotBe(Key("en", Name(ListAC)));
        Key("en", Name(ListAB)).Should().Be(Key("en", Name(OtherListAB)));
    }

    [Fact]
    public void Equal_specs_get_equal_keys()
    {
        var first = Key("en", Group(Name("a"), Name("b")));
        var second = Key("en", Group(Name("a"), Name("b")));

        first.Should().Be(second);
        first.GetHashCode().Should().Be(second.GetHashCode());
    }

    [Fact]
    public void The_locale_and_the_spec_cannot_run_together_into_the_same_text()
    {
        Key("en", null, "x").Should().NotBe(Key("enx", null, ""));
        Key("a", null, "b").Should().NotBe(Key("ab", null, ""));
    }

    [Fact]
    public void Date_times_that_differ_in_fractional_seconds_get_different_keys()
    {
        var instant = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        Key("en", Name(instant.AddMilliseconds(1))).Should().NotBe(Key("en", Name(instant.AddMilliseconds(2))));
        Key("en", Name(new DateTimeOffset(instant).AddTicks(1))).Should().NotBe(Key("en", Name(new DateTimeOffset(instant).AddTicks(2))));
        Key("en", Name(instant)).Should().Be(Key("en", Name(instant)));
    }

    [Fact]
    public void Relation_names_that_differ_only_in_case_get_different_keys()
    {
        Key("en", null, "folder").Should().NotBe(Key("en", null, "Folder"));
    }

    [Fact]
    public void A_text_that_looks_like_a_typed_value_does_not_collide_with_the_value()
    {
        Key("en", Name("System.Int32:1")).Should().NotBe(Key("en", Name(1)));
        Key("en", Name("1")).Should().NotBe(Key("en", Name(1)));
        Key("en", Name(1)).Should().NotBe(Key("en", Name(1L)));
    }
}
