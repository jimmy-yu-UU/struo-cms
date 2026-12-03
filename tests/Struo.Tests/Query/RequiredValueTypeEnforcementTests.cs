using AwesomeAssertions;
using Struo.Application.Query;
using Struo.Domain.Query;
using Struo.Infrastructure.Metadata;
using Struo.Tests.Fixtures;
using Xunit;

namespace Struo.Tests.Query;

/// <summary>
/// <see cref="ItemDeserializer.EnforceRequiredFields"/> on a create: a Required non-nullable value-type field
/// is missing when its key was not sent and the value is still the type's default.
/// </summary>
public sealed class RequiredValueTypeEnforcementTests
{
    private static readonly Type[] Types = [typeof(FxGauge), typeof(FxGaugeStamp)];
    private static readonly IReadOnlyList<Struo.Domain.Metadata.Models.CollectionMetadata> Collections = MetadataScanner.ScanTypes(Types);
    private static readonly EntityRegistry Registry = new(MetadataScanner.ScanDescriptors(Types));

    private static readonly string[] AllKeys = ["name", "weight", "active", "measured", "price", "spare", "token"];

    private static FxGauge Filled() => new()
    {
        Name = "g", Weight = 3, Active = true, Measured = new DateTime(2026, 1, 1), Price = 1m, Token = Guid.NewGuid(),
    };

    private static void Enforce(object entity, IReadOnlySet<string>? sent, string collection = "fxGauge")
    {
        var meta = Collections.Single(c => string.Equals(c.Name, collection, StringComparison.OrdinalIgnoreCase));
        ItemDeserializer.EnforceRequiredFields(meta, Registry.Get(collection)!, entity, sent);
    }

    [Fact]
    public void A_default_value_whose_key_was_not_sent_is_missing()
    {
        var entity = Filled();
        entity.Weight = 0;

        var act = () => Enforce(entity, AllKeys.Where(k => k != "weight").ToHashSet());

        act.Should().Throw<QueryException>().WithMessage("Field 'weight' is required.");
    }

    [Fact]
    public void A_default_value_whose_key_was_sent_is_a_value()
    {
        var entity = new FxGauge { Name = "g", Token = Guid.NewGuid() };

        var act = () => Enforce(entity, AllKeys.ToHashSet(StringComparer.OrdinalIgnoreCase));

        act.Should().NotThrow();
    }

    [Fact]
    public void The_sent_keys_compare_without_regard_to_case()
    {
        var entity = new FxGauge { Name = "g", Token = Guid.NewGuid() };

        var act = () => Enforce(entity, AllKeys.Select(k => k.ToUpperInvariant()).ToHashSet(StringComparer.OrdinalIgnoreCase));

        act.Should().NotThrow();
    }

    [Fact]
    public void A_non_default_value_satisfies_the_field_even_when_the_key_was_not_sent()
    {
        var act = () => Enforce(Filled(), new HashSet<string>(["name", "token"]));

        act.Should().NotThrow();
    }

    [Fact]
    public void Without_a_sent_key_set_the_value_type_rule_does_not_run()
    {
        var entity = new FxGauge { Name = "g", Token = Guid.NewGuid() };

        var act = () => Enforce(entity, null);

        act.Should().NotThrow();
    }

    [Fact]
    public void An_optional_value_type_is_never_missing()
    {
        var entity = Filled();
        entity.Spare = 0;

        var act = () => Enforce(entity, new HashSet<string>(["name", "token"]));

        act.Should().NotThrow();
    }

    [Fact]
    public void A_required_guid_is_missing_by_its_value_alone()
    {
        var entity = Filled();
        entity.Token = Guid.Empty;

        var act = () => Enforce(entity, AllKeys.ToHashSet());

        act.Should().Throw<QueryException>().WithMessage("Field 'token' is required.");
    }

    [Fact]
    public void A_ReadOnly_field_counts_as_supplied_never()
    {
        var act = () => Enforce(new FxGaugeStamp { Name = "s" }, new HashSet<string>(["name", "serial"]), "fxGaugeStamp");

        act.Should().Throw<QueryException>().WithMessage("Field 'serial' is required.");
    }

    [Fact]
    public void A_ReadOnly_field_with_a_value_is_satisfied()
    {
        var act = () => Enforce(new FxGaugeStamp { Name = "s", Serial = 2 }, new HashSet<string>(["name"]), "fxGaugeStamp");

        act.Should().NotThrow();
    }
}
