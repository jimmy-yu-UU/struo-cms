// tests/Struo.Tests/Metadata/FieldNeverSentTests.cs
using AwesomeAssertions;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;
using Xunit;

namespace Struo.Tests.Metadata;

public sealed class FieldNeverSentTests
{
    private static FieldMetadata Field(FieldInterface fieldInterface, bool hidden = false) =>
        new() { Name = "f", Label = "F", Interface = fieldInterface, Hidden = hidden };

    [Theory]
    [InlineData(FieldInterface.Text, false, false)]
    [InlineData(FieldInterface.Text, true, true)]
    [InlineData(FieldInterface.Password, false, true)]
    [InlineData(FieldInterface.Password, true, true)]
    [InlineData(FieldInterface.Hidden, false, false)]
    public void A_field_is_never_sent_when_it_is_Hidden_or_has_the_Password_interface(
        FieldInterface fieldInterface, bool hidden, bool expected) =>
        Field(fieldInterface, hidden).IsNeverSent().Should().Be(expected);
}
