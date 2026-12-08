// tests/Struo.Tests/Query/PasswordFieldUpdateTests.cs
using AwesomeAssertions;
using Struo.Domain.Query;
using Xunit;
using static Struo.Tests.Query.PasswordFieldHarness;

namespace Struo.Tests.Query;

/// <summary>An update is a merge: a Password-interface field the body leaves out keeps its stored value, since no client
/// ever receives that value to send it back.</summary>
public sealed class PasswordFieldUpdateTests
{
    [Fact]
    public async Task An_update_that_leaves_the_field_out_keeps_the_stored_value_everywhere_it_sits()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync(), pin: "1234", apiKey: "key-1");

        await h.Service.UpdateAsync(Vault, id.ToString(), Body(new
        {
            name = "renamed",
            translations = new { en = new { title = "T2" } },
        }));

        var vault = h.StoredVault(id);
        vault.Name.Should().Be("renamed");
        vault.Pin.Should().Be("1234");
        vault.ApiKey.Should().Be("key-1");
        h.StoredTranslation(id).Title.Should().Be("T2");
        h.StoredTranslation(id).Phrase.Should().Be("en-phrase");
    }

    [Fact]
    public async Task An_update_that_sends_null_clears_a_nullable_field()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync(), apiKey: "key-1");

        await h.Service.UpdateAsync(Vault, id.ToString(), Body(new { apiKey = (string?)null }));

        h.StoredVault(id).ApiKey.Should().BeNull();
    }

    [Fact]
    public async Task An_update_that_sends_an_empty_string_stores_it_in_a_nullable_field()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync(), apiKey: "key-1");

        await h.Service.UpdateAsync(Vault, id.ToString(), Body(new { apiKey = "" }));

        h.StoredVault(id).ApiKey.Should().BeEmpty();
    }

    [Fact]
    public async Task A_required_field_the_update_leaves_out_does_not_fail_the_update()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync(), pin: "1234");

        var act = () => h.Service.UpdateAsync(Vault, id.ToString(), Body(new { name = "renamed" }));

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task A_required_field_the_update_sends_empty_is_refused_and_keeps_the_stored_value()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync(), pin: "1234");

        var act = () => h.Service.UpdateAsync(Vault, id.ToString(), Body(new { pin = "" }));

        await act.Should().ThrowAsync<QueryException>();
        h.StoredVault(id).Pin.Should().Be("1234");
    }
}
