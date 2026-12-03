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
        Key("en", Name(new[] { "a", "b" })).Should().NotBe(Key("en", Name(new[] { "a", "c" })));
        Key("en", Name(new[] { "a", "b" })).Should().Be(Key("en", Name(new[] { "a", "b" })));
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
}
