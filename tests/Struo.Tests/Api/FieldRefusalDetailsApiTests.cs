using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>
/// A refusal for a required field or an invalid value carries a detail naming the field, on REST
/// (<c>error.details</c>) and on GraphQL (the <c>details</c> extension), next to the unchanged message.
/// </summary>
[Collection("ApiIntegration")]
public sealed class FieldRefusalDetailsApiTests(ApiFactory factory)
{
    private const string Token = "\"token\":\"0b6c1f5e-3c0a-4d0e-9d57-0f6f7b5f2a11\"";
    private const string Gauge =
        "\"name\":\"g\",\"weight\":0,\"active\":false,\"measured\":\"2026-01-02T03:04:05Z\",\"price\":0," + Token;

    private static JsonElement Root(string body) => JsonDocument.Parse(body).RootElement;

    private static StringContent Json(string body) => new(body, System.Text.Encoding.UTF8, "application/json");

    private static async Task AssertDetailAsync(
        HttpResponseMessage response, string message, string field, string? kind = null)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, text);
        var error = Root(text).GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Be(message);
        var detail = error.GetProperty("details").EnumerateArray().Single();
        detail.GetProperty("field").GetString().Should().Be(field);
        detail.GetProperty("message").GetString().Should().Be(message);
        detail.TryGetProperty("locale", out _).Should().BeFalse();
        if (kind is null) detail.TryGetProperty("kind", out _).Should().BeFalse();
        else detail.GetProperty("kind").GetString().Should().Be(kind);
    }

    [Fact]
    public async Task Rest_create_missing_a_required_field_names_it()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        await AssertDetailAsync(
            await client.PostAsync("/api/items/fxGauge", Json("{" + Gauge.Replace("\"weight\":0,", "") + "}")),
            "Field 'weight' is required.", "weight", kind: "required");
    }

    [Fact]
    public async Task Rest_create_with_a_required_text_field_blank_names_it()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        await AssertDetailAsync(
            await client.PostAsync("/api/items/fxGauge", Json("{" + Gauge.Replace("\"name\":\"g\"", "\"name\":\" \"") + "}")),
            "Field 'name' is required.", "name", kind: "required");
    }

    [Fact]
    public async Task Rest_create_with_an_invalid_value_names_the_field()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        await AssertDetailAsync(
            await client.PostAsync("/api/items/fxGauge", Json("{" + Gauge.Replace("\"weight\":0", "\"weight\":\"x\"") + "}")),
            "Field 'weight' has an invalid value.", "weight");
    }

    [Fact]
    public async Task Rest_invalid_value_inside_a_repeater_row_names_the_repeater_field()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var body = """{"faqs":[{"question":"q","weight":"x"}],"translations":{"en":{"title":"T"}}}""";

        var response = await client.PostAsync("/api/items/fxArticle", Json(body));

        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, text);
        var error = Root(text).GetProperty("error");
        error.GetProperty("message").GetString().Should().Be("Field 'faqs[0].weight' has an invalid value.");
        error.GetProperty("details").EnumerateArray().Single().GetProperty("field").GetString().Should().Be("faqs");
    }

    [Fact]
    public async Task Rest_repeater_row_missing_a_required_sub_field_names_the_repeater_field()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var body = """{"faqs":[{"answer":"a"}],"translations":{"en":{"title":"T"}}}""";

        await AssertDetailAsync(
            await client.PostAsync("/api/items/fxArticle", Json(body)),
            "Repeater field 'faqs' row 1: 'question' is required.", "faqs");
    }

    [Fact]
    public async Task Rest_update_wiping_a_required_field_names_it()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var created = await client.PostAsync("/api/items/fxGauge", Json("{" + Gauge + "}"));
        var id = Root(await created.Content.ReadAsStringAsync()).GetProperty("data").GetProperty("id").GetString();

        await AssertDetailAsync(
            await client.PutAsync($"/api/items/fxGauge/{id}", Json("{\"name\":null}")),
            "Field 'name' is required.", "name", kind: "required");
    }

    [Fact]
    public async Task Graphql_create_missing_a_required_field_carries_the_detail()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var response = await client.PostAsJsonAsync("/graphql", new
        {
            query = "mutation { createFxGauge(input: { name: \"g\", active: false, "
                    + "measured: \"2026-01-02T03:04:05Z\", price: 0, token: \"0b6c1f5e-3c0a-4d0e-9d57-0f6f7b5f2a11\" }) { id } }",
        });

        var error = Root(await response.Content.ReadAsStringAsync()).GetProperty("errors")[0];
        error.GetProperty("message").GetString().Should().Be("Field 'weight' is required.");
        var detail = error.GetProperty("extensions").GetProperty("details").EnumerateArray().Single();
        detail.GetProperty("field").GetString().Should().Be("weight");
        detail.GetProperty("message").GetString().Should().Be("Field 'weight' is required.");
        detail.GetProperty("kind").GetString().Should().Be("required");
    }

    [Fact]
    public async Task Graphql_create_with_an_invalid_value_carries_the_detail()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var response = await client.PostAsJsonAsync("/graphql", new
        {
            query = "mutation($w: Int) { createFxGauge(input: { name: \"g\", weight: $w, active: false, "
                    + "measured: \"2026-01-02T03:04:05Z\", price: 0, token: \"0b6c1f5e-3c0a-4d0e-9d57-0f6f7b5f2a11\" }) { id } }",
            variables = new { w = (double?)null },
        });

        var error = Root(await response.Content.ReadAsStringAsync()).GetProperty("errors")[0];
        error.GetProperty("message").GetString().Should().Be("Field 'weight' has an invalid value.");
        var detail = error.GetProperty("extensions").GetProperty("details").EnumerateArray().Single();
        detail.GetProperty("field").GetString().Should().Be("weight");
        detail.TryGetProperty("kind", out _).Should().BeFalse();
    }
}
