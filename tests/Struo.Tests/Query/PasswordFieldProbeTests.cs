// tests/Struo.Tests/Query/PasswordFieldProbeTests.cs
using AwesomeAssertions;
using Struo.Application.Query;
using Struo.Domain.Query;
using Xunit;
using static Struo.Tests.Query.PasswordFieldHarness;

namespace Struo.Tests.Query;

/// <summary>A query that names a Password-interface field is refused with the answer it gives for a Hidden field of the
/// same place, so neither a value nor the field's existence can be probed.</summary>
public sealed class PasswordFieldProbeTests
{
    private static QueryModel Filtering(string path) => new(null, new ComparisonFilter(path, QueryOperator.StartsWith, "k"), [], 0, 0, null);

    private static QueryModel Sorting(string path) => new(null, null, [new SortField(path, false)], 0, 0, null);

    private static QueryModel Selecting(string path) => new([path], null, [], 0, 0, null);

    private static QueryModel Faceting(string path) => new(null, null, [], 0, 0, null) { Facets = [path] };

    private static QueryModel Aggregating(string path) => new(null, null, [], 0, 0, null)
    {
        Aggregate = new AggregateSpec(new Dictionary<AggregateOp, IReadOnlyList<string>> { [AggregateOp.Count] = [path] }),
    };

    private static QueryModel Quantified(string relation, string path) =>
        new(null, new RelationPredicateFilter(relation, RelationQuantifier.Some, new ComparisonFilter(path, QueryOperator.Eq, "k")), [], 0, 0, null);

    // The message of a refusal with the field name replaced, so a Hidden field and a Password field compare equal.
    private static string Refusal(PasswordFieldHarness h, QueryModel query, string field)
    {
        var act = () => QueryValidator.Validate(query, h.VaultMeta, h.Options, h.Graph, h.Metadata, new Struo.Tests.Support.AllowAllPermissionService());
        return act.Should().Throw<QueryException>().Which.Message.Replace(field, "<field>", StringComparison.Ordinal);
    }

    public static TheoryData<string, string, string> Probes => new()
    {
        { "filter", "note", "apiKey" },
        { "sort", "note", "apiKey" },
        { "fields", "note", "apiKey" },
        { "facet", "note", "apiKey" },
        { "aggregate", "note", "apiKey" },
        { "filter through a relation path", "peer.internal", "peer.token" },
        { "sort through a relation path", "peer.internal", "peer.token" },
        { "filter on a junction payload field", "peers._junction.memo", "peers._junction.secret" },
        { "filter inside a relation predicate", "internal", "token" },
    };

    private static QueryModel Build(string probe, string path) => probe switch
    {
        "filter" or "filter through a relation path" or "filter on a junction payload field" => Filtering(path),
        "sort" or "sort through a relation path" => Sorting(path),
        "fields" => Selecting(path),
        "facet" => Faceting(path),
        "aggregate" => Aggregating(path),
        _ => Quantified("peers", path),
    };

    [Theory]
    [MemberData(nameof(Probes))]
    public void Each_probe_is_refused_like_a_hidden_field(string probe, string hidden, string password)
    {
        using var h = new PasswordFieldHarness();

        var hiddenRefusal = Refusal(h, Build(probe, hidden), hidden.Split('.')[^1]);
        var passwordRefusal = Refusal(h, Build(probe, password), password.Split('.')[^1]);

        passwordRefusal.Should().Be(hiddenRefusal);
        passwordRefusal.Should().Contain("Unknown field");
    }

    [Fact]
    public void A_required_field_is_refused_in_a_filter()
    {
        using var h = new PasswordFieldHarness();

        var act = () => QueryValidator.Validate(
            Filtering("pin"), h.VaultMeta, h.Options, h.Graph, h.Metadata, new Struo.Tests.Support.AllowAllPermissionService());

        act.Should().Throw<QueryException>().WithMessage("Unknown field 'pin'*");
    }

    [Fact]
    public void Search_does_not_list_the_field()
    {
        using var h = new PasswordFieldHarness();

        QueryValidator.SearchableFields(h.VaultMeta).Should().Equal("name");
    }

    [Fact]
    public async Task A_sort_on_an_expanded_list_is_refused_like_a_hidden_field()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync());

        async Task<string> RefusalOf(string field)
        {
            var deep = new DeepSpec(new Dictionary<string, DeepRelationSpec>(StringComparer.OrdinalIgnoreCase)
            {
                ["peers"] = new DeepRelationSpec(null, null) { Sort = [new SortField(field, false)] },
            });
            var act = () => h.Service.GetAsync(Vault, id.ToString(), deep);
            return (await act.Should().ThrowAsync<QueryException>()).Which.Message.Replace(field, "<field>", StringComparison.Ordinal);
        }

        (await RefusalOf("token")).Should().Be(await RefusalOf("internal"));
    }

    [Fact]
    public async Task A_filter_on_the_field_through_the_service_is_refused()
    {
        using var h = new PasswordFieldHarness();
        await h.CreateVaultAsync(await h.CreatePeerAsync(), apiKey: "key-1");

        var act = () => h.Service.QueryAsync(Vault, Filtering("apiKey"));

        await act.Should().ThrowAsync<QueryException>();
    }
}
