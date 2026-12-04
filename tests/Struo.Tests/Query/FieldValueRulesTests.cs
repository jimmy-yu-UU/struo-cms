// tests/Struo.Tests/Query/FieldValueRulesTests.cs
using AwesomeAssertions;
using Struo.Application.Query;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// Unit tests for <see cref="FieldValueRules.IsMissing"/> — the single predicate <see
/// cref="ItemDeserializer"/> and the per-locale translation validators share to decide whether a
/// Required field's value counts as present. <see cref="Guid.Empty"/> is the one non-string,
/// non-null value treated as missing (otherwise a non-nullable Guid FK with Required=true has no
/// way to ever be "missing" — omitting it from a JSON body just leaves the CLR default). No other
/// value type gets this treatment: a falsy scalar like <c>0</c> stays legal.
/// </summary>
public class FieldValueRulesTests
{
    [Fact]
    public void Null_is_missing() => FieldValueRules.IsMissing(null).Should().BeTrue();

    [Fact]
    public void Empty_string_is_missing() => FieldValueRules.IsMissing("").Should().BeTrue();

    [Fact]
    public void Whitespace_only_string_is_missing() => FieldValueRules.IsMissing("   ").Should().BeTrue();

    [Fact]
    public void Empty_guid_is_missing() => FieldValueRules.IsMissing(Guid.Empty).Should().BeTrue();

    [Fact]
    public void Non_empty_guid_is_not_missing() =>
        FieldValueRules.IsMissing(Guid.NewGuid()).Should().BeFalse();

    [Fact]
    public void Zero_int_is_not_missing() => FieldValueRules.IsMissing(0).Should().BeFalse();

    [Fact]
    public void Non_blank_string_is_not_missing() => FieldValueRules.IsMissing("x").Should().BeFalse();

    [Fact]
    public void An_unsent_default_long_is_missing() => FieldValueRules.IsUnsentDefault(typeof(long), 0L, sent: false).Should().BeTrue();

    [Fact]
    public void An_unsent_default_float_is_missing() => FieldValueRules.IsUnsentDefault(typeof(float), 0f, sent: false).Should().BeTrue();

    [Fact]
    public void An_unsent_default_double_is_missing() => FieldValueRules.IsUnsentDefault(typeof(double), 0d, sent: false).Should().BeTrue();

    [Fact]
    public void An_unsent_negative_zero_double_is_the_default() => FieldValueRules.IsUnsentDefault(typeof(double), -0.0, sent: false).Should().BeTrue();

    [Fact]
    public void An_unsent_NaN_double_is_not_the_default() => FieldValueRules.IsUnsentDefault(typeof(double), double.NaN, sent: false).Should().BeFalse();

    [Fact]
    public void An_unsent_decimal_with_trailing_zeros_is_the_default() => FieldValueRules.IsUnsentDefault(typeof(decimal), 0.00m, sent: false).Should().BeTrue();

    [Fact]
    public void A_sent_default_is_a_value() => FieldValueRules.IsUnsentDefault(typeof(int), 0, sent: true).Should().BeFalse();

    [Fact]
    public void A_nullable_type_is_never_an_unsent_default() => FieldValueRules.IsUnsentDefault(typeof(int?), 0, sent: false).Should().BeFalse();

    [Fact]
    public void A_guid_is_never_an_unsent_default() => FieldValueRules.IsUnsentDefault(typeof(Guid), Guid.Empty, sent: false).Should().BeFalse();
}
