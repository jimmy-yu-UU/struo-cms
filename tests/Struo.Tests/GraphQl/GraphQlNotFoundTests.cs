using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;
using Struo.Api.Http;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.GraphQl;

/// <summary>
/// A request to <c>/graphql</c> that no GraphQL handler takes is answered 404 in the GraphQL error shape with the
/// code <c>NOT_FOUND</c> and no <c>data</c> key, under every <c>Accept</c> value, and the answer writes no log
/// entry of its own. A 404 elsewhere, and a request the endpoint serves, are not touched.
/// </summary>
[Collection("ApiIntegration")]
public class GraphQlNotFoundTests(ApiFactory factory)
{
    private const string MixedBody = "--xyz\r\nContent-Type: application/json\r\n\r\n{}\r\n--xyz--\r\n";

    private static readonly string?[] AcceptValues =
        [null, "*/*", "application/json", "application/graphql-response+json"];

    private readonly CapturingLogSink _sink = new();

    private WebApplicationFactory<Program> Host(bool production, bool? exposeSchema = null) =>
        factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(s => s.AddSingleton<ILogEventSink>(_sink));
            if (production) b.UseEnvironment("Production");
            if (exposeSchema is { } expose)
                b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["GraphQl:ExposeSchema"] = expose ? "true" : "false" }));
        });

    private static HttpRequestMessage Raw(HttpMethod method, string uri, string? contentType, string? body)
    {
        var request = new HttpRequestMessage(method, uri);
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, MediaTypeHeaderValue.Parse(contentType!));
        return request;
    }

    public static TheoryData<string, string, string?, string?, bool> Refused() => new()
    {
        { "POST", "/graphql", "text/plain", "{ __typename }", false },
        { "GET", "/graphql", null, null, false },
        { "GET", "/graphql?sdl", null, null, true },
        { "POST", "/graphql", "multipart/mixed; boundary=xyz", MixedBody, false },
        { "POST", "/graphql", "multipart/related; boundary=xyz", MixedBody, false },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task A_request_no_handler_takes_is_404_with_the_NOT_FOUND_error_and_no_log_entry(
        string method, string uri, string? contentType, string? body, bool production)
    {
        using var host = Host(production);
        using var client = host.CreateClient();
        foreach (var accept in AcceptValues)
        {
            var request = Raw(new HttpMethod(method), uri, contentType, body);
            if (accept is not null) request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse(accept));
            var before = _sink.Events.Count;

            using var response = await client.SendAsync(request);

            var text = await response.Content.ReadAsStringAsync();
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, text);
            response.Content.Headers.ContentType?.MediaType.Should().Be("application/json");
            var root = JsonDocument.Parse(text).RootElement;
            root.TryGetProperty("data", out _).Should().BeFalse(text);
            var error = root.GetProperty("errors").EnumerateArray().Should().ContainSingle().Subject;
            error.GetProperty("message").GetString().Should().Be(GraphQlNotFoundMiddleware.NotFoundMessage);
            error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("NOT_FOUND");
            error.GetProperty("extensions").GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
            _sink.Events.Skip(before)
                .Where(e => e.Level >= LogEventLevel.Warning)
                .Select(e => e.RenderMessage()).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task The_schema_route_that_is_open_still_answers_200_with_the_schema()
    {
        using var host = Host(production: true, exposeSchema: true);
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/graphql?sdl");

        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, text);
        text.Should().Contain("type Query");
    }

    [Fact]
    public async Task A_query_the_endpoint_serves_is_untouched()
    {
        using var host = Host(production: true);
        using var client = host.CreateClient();
        var request = Raw(HttpMethod.Post, "/graphql", "application/json", "{\"query\":\"{ __typename }\"}");

        using var response = await client.SendAsync(request);

        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, text);
        text.Should().Contain("\"__typename\"");
    }

    [Fact]
    public async Task The_tool_page_of_the_Development_host_is_not_a_404()
    {
        using var host = Host(production: false);
        using var client = host.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/graphql");
        request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("text/html"));

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().NotBe(HttpStatusCode.NotFound, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_404_outside_the_graphql_path_keeps_its_answer()
    {
        using var host = Host(production: true);
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/nosuch-route");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("errors");
    }
}
