using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// POST /api/users enforces the declared maximum lengths of the user fields, with the message the items
// API gives.
[Collection("ApiIntegration")]
public class UsersControllerLengthTests(ApiFactory factory)
{
    private const int Max = 255;

    private static string EmailOfLength(int length)
    {
        const string domain = "@struo.test";
        return $"u{Guid.NewGuid():N}".PadRight(length - domain.Length, 'x') + domain;
    }

    private static async Task AssertFieldTooLong(HttpResponseMessage resp, string field)
    {
        var body = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest, body);
        var error = JsonDocument.Parse(body).RootElement.GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("BAD_USER_INPUT");
        error.GetProperty("message").GetString().Should().Be($"Field '{field}' exceeds maximum length {Max}.");
    }

    [Fact]
    public async Task Create_with_an_email_over_the_column_width_is_400()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();

        var resp = await admin.PostAsJsonAsync("/api/users",
            new { email = EmailOfLength(Max + 1), password = "password-123" });

        await AssertFieldTooLong(resp, "email");
    }

    [Fact]
    public async Task Create_with_a_name_over_the_column_width_is_400()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();

        var resp = await admin.PostAsJsonAsync("/api/users",
            new { email = EmailOfLength(40), password = "password-123", name = new string('n', Max + 1) });

        await AssertFieldTooLong(resp, "name");
    }

    [Fact]
    public async Task Create_with_an_email_and_a_name_at_the_column_width_succeeds()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();

        var resp = await admin.PostAsJsonAsync("/api/users",
            new { email = EmailOfLength(Max), password = "password-123", name = new string('n', Max) });

        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
    }
}
