// tests/Struo.Tests/Query/PasswordFieldRevisionTests.cs
using System.Text.Json;
using AwesomeAssertions;
using Struo.Application.Metadata;
using Xunit;
using static Struo.Tests.Query.PasswordFieldHarness;

namespace Struo.Tests.Query;

/// <summary>The stored snapshot keeps a Password-interface value so a revert can restore it; the snapshot an external
/// caller reads does not carry it. <see cref="PasswordFieldSchemaTests"/> covers the schema.</summary>
public sealed class PasswordFieldRevisionTests
{
    [Fact]
    public async Task The_snapshot_an_external_caller_reads_omits_the_field_everywhere_it_sits()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync());

        var revision = await h.Service.GetRevisionAsync(Vault, id.ToString(), 1);

        using var doc = JsonDocument.Parse(revision!.Snapshot);
        var root = doc.RootElement;
        root.GetProperty("name").GetString().Should().Be("vault");
        root.TryGetProperty("pin", out _).Should().BeFalse();
        root.TryGetProperty("apiKey", out _).Should().BeFalse();
        root.TryGetProperty("note", out _).Should().BeFalse();
        var en = root.GetProperty("translations").GetProperty("en");
        en.GetProperty("title").GetString().Should().Be("T");
        en.TryGetProperty("phrase", out _).Should().BeFalse();
        en.TryGetProperty("aside", out _).Should().BeFalse();
        var link = root.GetProperty("peers").EnumerateArray().Single();
        link.GetProperty("label").GetString().Should().Be("L");
        link.TryGetProperty("secret", out _).Should().BeFalse();
        link.TryGetProperty("memo", out _).Should().BeFalse();
    }

    [Fact]
    public async Task A_revert_restores_the_stored_value_of_the_field()
    {
        using var h = new PasswordFieldHarness();
        var id = await h.CreateVaultAsync(await h.CreatePeerAsync(), pin: "1234", apiKey: "key-1");
        await h.Service.UpdateAsync(Vault, id.ToString(), Body(new
        {
            pin = "9999",
            apiKey = "key-2",
            translations = new { en = new { phrase = "en-phrase-2" } },
        }));
        h.StoredVault(id).ApiKey.Should().Be("key-2");

        var reverted = await h.Service.RevertAsync(Vault, id.ToString(), 1);

        reverted!.Keys.Should().NotContain(["pin", "apiKey"]);
        h.StoredVault(id).Pin.Should().Be("1234");
        h.StoredVault(id).ApiKey.Should().Be("key-1");
        h.StoredTranslation(id).Phrase.Should().Be("en-phrase");
        h.StoredLink(id).Secret.Should().Be("link-secret");
    }
}

/// <summary>A Password-interface field stays in the schema the admin renders its input from, a Hidden one does not.</summary>
public sealed class PasswordFieldSchemaTests
{
    [Fact]
    public void The_schema_lists_the_field_and_omits_a_hidden_one()
    {
        using var h = new PasswordFieldHarness();

        var vault = new SchemaService(h.Metadata).Get(Vault)!;

        vault.Fields.Select(f => f.Name).Should().Contain(["pin", "apiKey"]).And.NotContain("note");
        vault.Translation!.Fields.Should().Contain("phrase").And.NotContain("aside");
    }
}
