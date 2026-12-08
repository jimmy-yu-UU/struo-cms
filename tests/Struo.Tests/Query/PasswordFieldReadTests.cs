// tests/Struo.Tests/Query/PasswordFieldReadTests.cs
using AwesomeAssertions;
using Struo.Domain.Query;
using Xunit;
using static Struo.Tests.Query.PasswordFieldHarness;

namespace Struo.Tests.Query;

/// <summary>A Password-interface field is never in a response, wherever a row is read, and a write still stores it.</summary>
public sealed class PasswordFieldReadTests
{
    private static readonly string[] PasswordKeys = ["pin", "apiKey"];
    private static readonly string[] OwnHiddenKeys = ["note"];

    private static DeepSpec Deep(string relation, DeepSpec? nested = null) =>
        new(new Dictionary<string, DeepRelationSpec>(StringComparer.OrdinalIgnoreCase)
        {
            [relation] = new DeepRelationSpec(null, null, nested),
        });

    private static IReadOnlyDictionary<string, object?> Row(object? value) => (IReadOnlyDictionary<string, object?>)value!;

    private static IEnumerable<IReadOnlyDictionary<string, object?>> Rows(object? value) =>
        ((IReadOnlyList<object?>)value!).Select(Row);

    private static System.Collections.IDictionary Map(object? value) => (System.Collections.IDictionary)value!;

    private static IEnumerable<string> KeysOf(System.Collections.IDictionary map) => map.Keys.Cast<string>();

    private static void AssertOwnFieldsAbsent(IReadOnlyDictionary<string, object?> row)
    {
        row.Should().ContainKey("name");
        row.Keys.Should().NotContain(PasswordKeys);
        row.Keys.Should().NotContain(OwnHiddenKeys);
    }

    [Fact]
    public async Task A_single_read_omits_the_field()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync());

        var row = await h.Service.GetAsync(Vault, id.ToString());

        AssertOwnFieldsAbsent(row!);
    }

    [Fact]
    public async Task A_list_read_omits_the_field()
    {
        using var h = new PasswordFieldHarness();
        await h.CreateVaultAsync(await h.CreatePeerAsync());

        var page = await h.Service.QueryAsync(Vault, new QueryModel(null, null, [], 10, 0, null));

        AssertOwnFieldsAbsent(page.Data.Single());
    }

    [Fact]
    public async Task The_response_of_a_create_and_of_an_update_omits_the_field()
    {
        using var h = new PasswordFieldHarness();
        var peer = await h.CreatePeerAsync();

        var created = await h.Service.CreateAsync(Vault, Body(new
        {
            name = "v",
            pin = "1",
            apiKey = "k",
            peerId = peer,
            translations = new { en = new { title = "T", phrase = "p" } },
        }));
        AssertOwnFieldsAbsent(created);

        var updated = await h.Service.UpdateAsync(Vault, IdOf(created), Body(new { apiKey = "k2" }));
        AssertOwnFieldsAbsent(updated!);
    }

    [Fact]
    public async Task A_translated_field_is_left_out_of_every_locale_map()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync());

        var row = await h.Service.GetAsync(Vault, id.ToString());

        var en = Map(Map(row!["translations"])["en"]);
        en["title"].Should().Be("T");
        KeysOf(en).Should().NotContain(["phrase", "aside"]);
    }

    [Fact]
    public async Task A_translated_field_is_left_out_of_a_locale_read_and_of_a_list()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync());

        var single = await h.Service.GetAsync(Vault, id.ToString(), locale: "en");
        var page = await h.Service.QueryAsync(Vault, new QueryModel(null, null, [], 10, 0, null), locale: "en");

        foreach (var row in new[] { single!, page.Data.Single() })
        {
            KeysOf(Map(Map(row["translations"])["en"])).Should().NotContain(["phrase", "aside"]);
            row.Keys.Should().NotContain(["phrase", "aside"]);
        }
    }

    [Fact]
    public async Task A_many_to_one_expansion_omits_the_field_of_the_target()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync());

        var row = await h.Service.GetAsync(Vault, id.ToString(), Deep("peer"));

        var peer = Row(row!["peer"]);
        peer["name"].Should().Be("peer");
        peer.Keys.Should().NotContain(["token", "internal"]);
    }

    [Fact]
    public async Task A_to_many_expansion_omits_the_field_of_the_target_and_of_the_junction_payload()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync());

        var row = await h.Service.GetAsync(Vault, id.ToString(), Deep("peers"));

        var peer = Rows(row!["peers"]).Single();
        peer["name"].Should().Be("peer");
        peer.Keys.Should().NotContain(["token", "internal"]);
        var junction = Row(peer["_junction"]);
        junction["label"].Should().Be("L");
        junction.Keys.Should().NotContain(["secret", "memo"]);
    }

    [Fact]
    public async Task A_field_whitelist_on_an_expansion_does_not_bring_the_field_back()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync());
        var deep = new DeepSpec(new Dictionary<string, DeepRelationSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["peer"] = new DeepRelationSpec(["name", "token"], null),
        });

        var row = await h.Service.GetAsync(Vault, id.ToString(), deep);

        Row(row!["peer"]).Keys.Should().NotContain("token");
    }

    [Fact]
    public async Task A_create_stores_the_value_in_every_place_a_field_can_sit()
    {
        using var h = new PasswordFieldHarness();
        var peer = await h.CreatePeerAsync("peer-token");
        var id = await h.CreateVaultAsync(peer, pin: "1234", apiKey: "key-1");

        var vault = h.StoredVault(id);
        vault.Pin.Should().Be("1234");
        vault.ApiKey.Should().Be("key-1");
        vault.Note.Should().Be("hidden-note");
        h.StoredTranslation(id).Phrase.Should().Be("en-phrase");
        h.StoredPeer(peer).Token.Should().Be("peer-token");
        h.StoredLink(id).Secret.Should().Be("link-secret");
    }

    [Fact]
    public async Task An_update_stores_the_value_it_sends()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync());

        await h.Service.UpdateAsync(Vault, id.ToString(), Body(new
        {
            pin = "9999",
            apiKey = "key-2",
            translations = new { en = new { phrase = "en-phrase-2" } },
        }));

        h.StoredVault(id).Pin.Should().Be("9999");
        h.StoredVault(id).ApiKey.Should().Be("key-2");
        h.StoredTranslation(id).Phrase.Should().Be("en-phrase-2");
    }
}
