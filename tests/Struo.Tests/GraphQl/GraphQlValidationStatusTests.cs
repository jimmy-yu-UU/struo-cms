using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.GraphQl;

/// <summary>
/// A document that fails validation before any resolver runs, here one that selects a field the schema does not
/// have, is answered with a status that follows the <c>Accept</c> header, as GraphQL over HTTP prescribes; the
/// body has no <c>data</c> key under every value.
/// </summary>
[Collection("ApiIntegration")]
public class GraphQlValidationStatusTests(ApiFactory factory)
{
    private const string UnknownFieldQuery = "query { bogusThing { id } }";

    public static TheoryData<string?, HttpStatusCode> StatusByAccept() => new()
    {
        { null, HttpStatusCode.BadRequest },
        { "*/*", HttpStatusCode.BadRequest },
        { "application/json", HttpStatusCode.OK },
        { "application/graphql-response+json", HttpStatusCode.BadRequest },
    };

    [Theory]
    [MemberData(nameof(StatusByAccept))]
    public async Task An_unknown_field_is_answered_with_the_status_the_Accept_header_selects(
        string? accept, HttpStatusCode expected)
    {
        using var client = factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/graphql")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { query = UnknownFieldQuery }), Encoding.UTF8, "application/json"),
        };
        if (accept is not null) request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse(accept));

        using var response = await client.SendAsync(request);

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, body);
        var root = JsonDocument.Parse(body).RootElement;
        root.TryGetProperty("data", out _).Should().BeFalse(body);
        root.GetProperty("errors")[0].GetProperty("message").GetString().Should().Contain("bogusThing");
    }
}
