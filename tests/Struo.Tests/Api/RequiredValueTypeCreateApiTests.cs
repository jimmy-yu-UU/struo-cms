using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Struo.Application.Query;
using Struo.Tests.Fixtures;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>
/// A create that omits the key of a Required field with a non-nullable value type is refused with the Required
/// message, on REST and on the GraphQL create mutation; a supplied <c>0</c>, <c>false</c> or date is a value. An
/// update keeps the stored value of an omitted key. Server code can fill a Required value-type field.
/// </summary>
[Collection("ApiIntegration")]
public sealed class RequiredValueTypeCreateApiTests(ApiFactory factory)
{
    private const string Gauges = "/api/items/fxGauge";
    private const string Stamps = "/api/items/fxGaugeStamp";
    private const string TokenValue = "\"token\":\"0b6c1f5e-3c0a-4d0e-9d57-0f6f7b5f2a11\"";
    private const string Full =
        "\"name\":\"g\",\"weight\":0,\"active\":false,\"measured\":\"2026-01-02T03:04:05Z\",\"price\":0," + TokenValue;

    private static JsonElement Root(string body) => JsonDocument.Parse(body).RootElement;

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static Dictionary<string, object> FullWithout(string key) =>
        Root("{" + Full + "}").EnumerateObject()
            .Where(p => p.Name != key).ToDictionary(p => p.Name, p => (object)p.Value.Clone());

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string message)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, text);
        var error = Root(text).GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Be(message);
    }

    private static async Task<JsonElement> CreatedAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Created, text);
        return Root(text).GetProperty("data").Clone();
    }

    private static async Task<JsonElement> ReadAsync(HttpClient client, string url) =>
        Root(await client.GetStringAsync(url)).GetProperty("data").Clone();

    [Theory]
    [InlineData("weight")]
    [InlineData("active")]
    [InlineData("measured")]
    [InlineData("price")]
    public async Task Create_omitting_a_required_value_type_key_is_refused(string key)
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        await AssertRefusedAsync(await client.PostAsJsonAsync(Gauges, FullWithout(key)), $"Field '{key}' is required.");
    }

    [Fact]
    public async Task Create_supplying_zero_false_a_date_and_zero_stores_them()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var created = await CreatedAsync(await client.PostAsync(Gauges, Json("{" + Full + "}")));

        var stored = await ReadAsync(client, $"{Gauges}/{created.GetProperty("id").GetString()}");
        stored.GetProperty("weight").GetInt32().Should().Be(0);
        stored.GetProperty("active").GetBoolean().Should().BeFalse();
        stored.GetProperty("price").GetDecimal().Should().Be(0m);
        stored.GetProperty("measured").GetDateTime().Year.Should().Be(2026);
    }

    [Fact]
    public async Task Create_matches_the_key_without_regard_to_case()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var body = Full.Replace("\"weight\"", "\"WEIGHT\"").Replace("\"active\"", "\"Active\"");

        await CreatedAsync(await client.PostAsync(Gauges, Json("{" + body + "}")));
    }

    [Fact]
    public async Task Create_with_an_explicit_null_keeps_the_invalid_value_error()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        await AssertRefusedAsync(
            await client.PostAsync(Gauges, Json("{" + Full.Replace("\"weight\":0", "\"weight\":null") + "}")),
            "Field 'weight' has an invalid value.");
    }

    [Fact]
    public async Task Create_omitting_the_optional_int_stores_zero()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var created = await CreatedAsync(await client.PostAsync(Gauges, Json("{" + Full + "}")));

        created.GetProperty("spare").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Create_omitting_the_required_guid_keeps_the_required_error()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        await AssertRefusedAsync(
            await client.PostAsync(Gauges, Json("{" + Full.Replace("," + TokenValue, "") + "}")),
            "Field 'token' is required.");
    }

    [Fact]
    public async Task Update_omitting_the_keys_keeps_the_stored_zero_and_false()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var id = (await CreatedAsync(await client.PostAsync(Gauges, Json("{" + Full + "}")))).GetProperty("id").GetString();

        var update = await client.PutAsync($"{Gauges}/{id}", Json("{\"name\":\"renamed\"}"));
        update.StatusCode.Should().Be(HttpStatusCode.OK, await update.Content.ReadAsStringAsync());

        var stored = await ReadAsync(client, $"{Gauges}/{id}");
        stored.GetProperty("name").GetString().Should().Be("renamed");
        stored.GetProperty("weight").GetInt32().Should().Be(0);
        stored.GetProperty("active").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Update_setting_zero_and_false_succeeds()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var body = Full.Replace("\"weight\":0", "\"weight\":5").Replace("\"active\":false", "\"active\":true");
        var id = (await CreatedAsync(await client.PostAsync(Gauges, Json("{" + body + "}")))).GetProperty("id").GetString();

        var update = await client.PutAsync($"{Gauges}/{id}", Json("{\"weight\":0,\"active\":false}"));

        update.StatusCode.Should().Be(HttpStatusCode.OK, await update.Content.ReadAsStringAsync());
        var stored = await ReadAsync(client, $"{Gauges}/{id}");
        stored.GetProperty("weight").GetInt32().Should().Be(0);
        stored.GetProperty("active").GetBoolean().Should().BeFalse();
    }

    private sealed class FillingInterceptor : IItemWriteInterceptor
    {
        public bool AppliesTo(string collection) => collection is "fxGauge" or "fxGaugeStamp";

        public Task BeforeWriteAsync(ItemWriteContext context, CancellationToken ct)
        {
            if (context.Operation != ItemWriteOperation.Create) return Task.CompletedTask;
            if (context.Entity is FxGauge gauge) gauge.Weight = 9;
            if (context.Entity is FxGaugeStamp stamp) stamp.Serial = 4;
            return Task.CompletedTask;
        }
    }

    private async Task<(WebApplicationFactory<Program> Host, HttpClient Client)> FillingHostAsync()
    {
        var host = factory.WithWebHostBuilder(h => h.ConfigureServices(
            s => s.AddScoped<IItemWriteInterceptor>(_ => new FillingInterceptor())));
        var client = host.CreateClient();
        await factory.EnsureAdminSeededAsync();
        client.DefaultRequestHeaders.Add("X-Struo-CSRF", "1");
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword });
        login.StatusCode.Should().Be(HttpStatusCode.OK, await login.Content.ReadAsStringAsync());
        return (host, client);
    }

    [Fact]
    public async Task An_interceptor_that_fills_an_omitted_required_value_satisfies_it()
    {
        var (host, client) = await FillingHostAsync();
        using var hostScope = host;

        var created = await CreatedAsync(await client.PostAsJsonAsync(Gauges, FullWithout("weight")));

        created.GetProperty("weight").GetInt32().Should().Be(9);
    }

    [Fact]
    public async Task An_interceptor_can_fill_a_ReadOnly_required_value()
    {
        var (host, client) = await FillingHostAsync();
        using var hostScope = host;

        var created = await CreatedAsync(await client.PostAsync(Stamps, Json("{\"name\":\"s\"}")));

        created.GetProperty("serial").GetInt32().Should().Be(4);
    }

    [Fact]
    public async Task A_ReadOnly_required_value_at_its_default_is_stored_as_the_default()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var created = await CreatedAsync(await client.PostAsync(Stamps, Json("{\"name\":\"s\"}")));

        created.GetProperty("serial").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task A_supplied_value_for_a_ReadOnly_required_field_is_ignored()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var created = await CreatedAsync(await client.PostAsync(Stamps, Json("{\"name\":\"s\",\"serial\":5}")));

        created.GetProperty("serial").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task A_ReadOnly_required_value_with_a_non_default_initial_value_is_satisfied()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var created = await CreatedAsync(await client.PostAsync(Gauges, Json("{" + Full + "}")));

        created.GetProperty("edition").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task GraphQl_create_with_a_null_value_type_variable_keeps_the_invalid_value_error()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        const string Mutation = "mutation($input: FxGaugeCreateInput!) { createFxGauge(input: $input) { id } }";
        var input = new Dictionary<string, object?>
        {
            ["name"] = "g", ["weight"] = null, ["active"] = false, ["measured"] = "2026-01-02T03:04:05Z",
            ["price"] = 0, ["token"] = "0b6c1f5e-3c0a-4d0e-9d57-0f6f7b5f2a11",
        };

        var result = await GraphQlAsync(client, Mutation, new { input });

        var error = result.GetProperty("errors")[0];
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Be("Field 'weight' has an invalid value.");
    }

    private static async Task<JsonElement> GraphQlAsync(HttpClient client, string query, object? variables = null)
    {
        var response = await client.PostAsJsonAsync("/graphql", new { query, variables });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return Root(await response.Content.ReadAsStringAsync()).Clone();
    }

    private const string GqlFull =
        "name: \"g\", weight: 0, active: false, measured: \"2026-01-02T03:04:05Z\", price: 0, token: \"0b6c1f5e-3c0a-4d0e-9d57-0f6f7b5f2a11\"";

    [Theory]
    [InlineData("weight")]
    [InlineData("active")]
    [InlineData("measured")]
    [InlineData("price")]
    public async Task GraphQl_create_omitting_a_required_value_type_field_is_BAD_USER_INPUT(string key)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var fields = GqlFull.Split(", ").Where(f => !f.StartsWith(key + ":"));

        var result = await GraphQlAsync(client,
            $"mutation {{ createFxGauge(input: {{ {string.Join(", ", fields)} }}) {{ id }} }}");

        var error = result.GetProperty("errors")[0];
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Be($"Field '{key}' is required.");
    }

    [Fact]
    public async Task GraphQl_create_supplying_zero_and_false_succeeds()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var result = await GraphQlAsync(client,
            $"mutation {{ createFxGauge(input: {{ {GqlFull} }}) {{ id weight active }} }}");

        result.TryGetProperty("errors", out var errors).Should().BeFalse($"{errors}");
        result.GetProperty("data").GetProperty("createFxGauge").GetProperty("active").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task GraphQl_create_through_variables_follows_the_same_rule()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        const string Mutation = "mutation($input: FxGaugeCreateInput!) { createFxGauge(input: $input) { id weight } }";
        var supplied = new Dictionary<string, object>
        {
            ["name"] = "g", ["weight"] = 0, ["active"] = false, ["measured"] = "2026-01-02T03:04:05Z",
            ["price"] = 0, ["token"] = "0b6c1f5e-3c0a-4d0e-9d57-0f6f7b5f2a11",
        };

        var ok = await GraphQlAsync(client, Mutation, new { input = supplied });
        ok.TryGetProperty("errors", out var okErrors).Should().BeFalse($"{okErrors}");

        supplied.Remove("weight");
        var refused = await GraphQlAsync(client, Mutation, new { input = supplied });
        var error = refused.GetProperty("errors")[0];
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Be("Field 'weight' is required.");
    }
}
