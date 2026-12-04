using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>
/// A repeater row sent without the key of an untouched optional bool, number or date sub-field is
/// accepted and reads back with those sub-fields null; an empty string for such a sub-field is a 400.
/// </summary>
[Collection("ApiIntegration")]
public class RepeaterTypedSubFieldApiTests(ApiFactory factory)
{
    private readonly ApiFactory _factory = factory;

    private static JsonElement Root(string b) => JsonDocument.Parse(b).RootElement;

    [Fact]
    public async Task A_row_without_the_keys_of_untouched_typed_sub_fields_is_accepted()
    {
        var c = await _factory.CreateAuthenticatedClientAsync();

        var created = await c.PostAsJsonAsync("/api/items/fxArticle", new
        {
            faqs = new[] { new { question = "Q", answer = "" } },
            translations = new { en = new { title = "A" } },
        });

        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = Root(await created.Content.ReadAsStringAsync()).GetProperty("data").GetProperty("id").GetString();
        var row = Root(await c.GetStringAsync($"/api/items/fxArticle/{id}"))
            .GetProperty("data").GetProperty("faqs")[0];
        row.GetProperty("question").GetString().Should().Be("Q");
        row.GetProperty("featured").ValueKind.Should().Be(JsonValueKind.Null);
        row.GetProperty("weight").ValueKind.Should().Be(JsonValueKind.Null);
        row.GetProperty("reviewedOn").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Theory]
    [InlineData("featured")]
    [InlineData("weight")]
    [InlineData("reviewedOn")]
    public async Task An_empty_string_for_a_typed_sub_field_is_a_400(string subField)
    {
        var c = await _factory.CreateAuthenticatedClientAsync();
        var row = new Dictionary<string, object?> { ["question"] = "Q", [subField] = "" };

        var resp = await c.PostAsJsonAsync("/api/items/fxArticle", new
        {
            faqs = new[] { row },
            translations = new { en = new { title = "A" } },
        });

        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
