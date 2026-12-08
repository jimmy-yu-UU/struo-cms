using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>
/// A request string that contains U+0000 is a client error on every backend: 400 BAD_USER_INPUT naming the
/// field, never the value. One test per place a client string is bound for storage.
/// </summary>
[Collection("ApiIntegration")]
public sealed class NulCharacterRefusalApiTests(ApiFactory factory)
{
    private const string Articles = "/api/items/fxArticle";
    private const string Nul = "a\u0000b";

    private static JsonElement Root(string body) => JsonDocument.Parse(body).RootElement;

    private static Dictionary<string, object?> ValidArticle() => new()
    {
        ["status"] = "draft",
        ["translations"] = new Dictionary<string, object> { ["en"] = new { title = "T" } },
    };

    private static async Task<JsonElement> AssertRefusedAsync(
        HttpResponseMessage response, string field, string? locale = null)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, text);
        var error = Root(text).GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Contain($"'{field}'").And.Contain("U+0000");
        var detail = error.GetProperty("details").EnumerateArray().Single();
        detail.GetProperty("field").GetString().Should().Be(field);
        if (locale is not null) detail.GetProperty("locale").GetString().Should().Be(locale);
        text.Should().NotContain(Nul).And.NotContain("a\\u0000b");
        return error;
    }

    public static TheoryData<string, string, string, string?> ItemBodies => new()
    {
        { "own field", """{"internalNote":"a\u0000b"}""", "internalNote", null },
        { "translation", """{"translations":{"en":{"title":"a\u0000b"}}}""", "title", "en" },
        { "repeater row", """{"faqs":[{"question":"a\u0000b","answer":"x"}]}""", "faqs", null },
        { "key-value value", """{"meta":{"k":"a\u0000b"}}""", "meta", null },
        { "key-value key", """{"meta":{"a\u0000b":"v"}}""", "meta", null },
        { "tags", """{"keywords":[{"value":"a\u0000b"}]}""", "keywords", null },
        { "multi-select", """{"regions":["a\u0000b"]}""", "regions", null },
        { "junction payload", """{"tags":[{"id":"0b6c1f5e-3c0a-4d0e-9d57-0f6f7b5f2a11","note":"a\u0000b"}]}""", "tags", null },
    };

    [Theory]
    [MemberData(nameof(ItemBodies))]
    public async Task Item_create_refuses_a_nul_in_a_field(string _, string patch, string field, string? locale)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var body = ValidArticle();
        foreach (var p in Root(patch).EnumerateObject()) body[p.Name] = p.Value.Clone();

        await AssertRefusedAsync(await client.PostAsJsonAsync(Articles, body), field, locale);
    }

    [Fact]
    public async Task Item_update_refuses_a_nul_in_a_field()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var created = await client.PostAsJsonAsync(Articles, ValidArticle());
        var id = Root(await created.Content.ReadAsStringAsync()).GetProperty("data").GetProperty("id").GetString();

        await AssertRefusedAsync(
            await client.PutAsJsonAsync($"{Articles}/{id}", new { internalNote = Nul }), "internalNote");
    }

    [Fact]
    public async Task Item_create_accepts_the_escape_inside_a_Json_field()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var body = ValidArticle();
        body["attributes"] = Root("""{"k":"a\u0000b"}""").Clone();

        var response = await client.PostAsJsonAsync(Articles, body);

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Graphql_create_refuses_a_nul_in_a_field()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var response = await client.PostAsJsonAsync("/graphql", new
        {
            query = "mutation($v: String) { createFxArticle(input: { faqs: [ { question: $v } ], "
                    + "translations: [ { locale: \"en\", fields: { title: \"T\" } } ] }) { id } }",
            variables = new { v = Nul },
        });

        var text = await response.Content.ReadAsStringAsync();
        var error = Root(text).GetProperty("errors")[0];
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("extensions").GetProperty("details").EnumerateArray().Single()
            .GetProperty("field").GetString().Should().Be("faqs");
        text.Should().NotContain("a\\u0000b");
    }

    [Fact]
    public async Task Upload_refuses_a_nul_in_the_file_name()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var content = new ByteArrayContent("nul-name-probe"u8.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
        {
            Name = "file", FileNameStar = "a\u0000b.txt",
        };
        var form = new MultipartFormDataContent { content };

        await AssertRefusedAsync(await client.PostAsync("/api/files", form), "fileName");
    }

    [Fact]
    public async Task Branding_refuses_a_nul_in_the_brand_name()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        await AssertRefusedAsync(
            await client.PutAsJsonAsync("/api/settings/branding", new { brandName = Nul }), "brandName");
    }

    [Theory]
    [InlineData("name")]
    [InlineData("email")]
    public async Task User_create_refuses_a_nul_in_a_text_field(string field)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var body = new Dictionary<string, string?>
        {
            ["email"] = $"nul-{Guid.NewGuid():N}@example.com",
            ["password"] = "CorrectHorse-Battery-9",
            ["name"] = "Nul probe",
        };
        body[field] = field == "email" ? "a\u0000b@example.com" : Nul;

        await AssertRefusedAsync(await client.PostAsJsonAsync("/api/users", body), field);
    }
}
