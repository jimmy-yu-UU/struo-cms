using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Serilog.Core;
using Serilog.Events;
using Struo.Api.Http;
using Struo.Application.Search;
using Struo.Application.Security;
using Struo.Domain.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>
/// The request summary line is a Warning when the response is the 503 of a database or a search provider that
/// cannot serve the request, and keeps the default level for every other response: an Error for a 500, for any
/// other status above 499 such as the failing readiness probe, and for a request with an unhandled exception;
/// Information for the rest.
/// </summary>
[Collection("ApiIntegration")]
public class RequestLogLevelTests(ApiFactory factory)
{
    private const string UnavailableTemplate = "The database is unavailable";
    private const string SearchTemplate = "Search provider unavailable";

    private readonly CapturingLogSink _sink = new();

    private sealed class UnavailableCredentialStore : IUserCredentialStore
    {
        private static DatabaseUnavailableException Down() => new("down", new InvalidOperationException("driver detail"));

        public Task<UserCredential?> FindByEmailAsync(string email, CancellationToken ct = default) => throw Down();

        public Task<UserCredential?> FindByAccessTokenAsync(string tokenHash, CancellationToken ct = default) => throw Down();

        public Task<UserCredential?> FindByIdAsync(Guid id, CancellationToken ct = default) => throw Down();

        public Task TouchAccessTokenLastUsedAsync(Guid userId, DateTime nowUtc, CancellationToken ct = default) => throw Down();
    }

    private WebApplicationFactory<Program> HostWithSearchThrowing(Exception exception) =>
        factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<ILogEventSink>(_sink);
            s.AddSingleton<ISearchProvider>(new ScriptedSearchProvider(_ => throw exception));
        }));

    private WebApplicationFactory<Program> HostWithUnavailableAuthentication() =>
        factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<ILogEventSink>(_sink);
            s.AddScoped<IUserCredentialStore, UnavailableCredentialStore>();
        }));

    private WebApplicationFactory<Program> HostWithFailingReadiness() =>
        factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<ILogEventSink>(_sink);
            s.AddHealthChecks().AddCheck("failing", () => HealthCheckResult.Unhealthy("down"), tags: ["ready"]);
        }));

    private static DatabaseUnavailableException Down() => new("down", new InvalidOperationException("driver detail"));

    private async Task<string> SearchUrlAsync()
    {
        var (_, category, _) = await FacetSeed.SeedAsync(factory);
        return $"/api/items/fxArticle?filter[categoryId][_eq]={category}&search=zzz";
    }

    private async Task<string> SearchQueryAsync()
    {
        var (_, category, _) = await FacetSeed.SeedAsync(factory);
        return $$"""{ fxArticles(filter: { categoryId: { eq: "{{category}}" } }, search: "zzz") { total } }""";
    }

    private static string RestTraceId(string body) =>
        JsonDocument.Parse(body).RootElement.GetProperty("error").GetProperty("traceId").GetString()!;

    private static string GraphQlTraceId(string body) =>
        JsonDocument.Parse(body).RootElement.GetProperty("errors")[0]
            .GetProperty("extensions").GetProperty("traceId").GetString()!;

    private async Task<LogEvent> SummaryAsync(string traceId)
    {
        var summary = await _sink.WaitForRequestLogAsync(traceId);
        summary.Should().NotBeNull("the request summary reaches the sink");
        return summary!;
    }

    private IEnumerable<LogEvent> EventsOf(string traceId) =>
        _sink.Events.Where(e => e.TraceId?.ToHexString() == traceId);

    private async Task AssertSummaryWarningWithoutErrorsAsync(string traceId, string handlerTemplate)
    {
        (await SummaryAsync(traceId)).Level.Should().Be(LogEventLevel.Warning);
        EventsOf(traceId).Where(e => e.Level >= LogEventLevel.Error).Select(e => e.RenderMessage()).Should().BeEmpty();
        EventsOf(traceId).Should().ContainSingle(
            e => e.Level == LogEventLevel.Warning && e.MessageTemplate.Text == handlerTemplate);
    }

    [Fact]
    public async Task Rest_database_unavailable_summary_is_a_warning_and_the_request_has_no_error_event()
    {
        var url = await SearchUrlAsync();
        using var host = HostWithSearchThrowing(Down());
        using var client = host.CreateClient();

        var response = await client.GetAsync(url);

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
        await AssertSummaryWarningWithoutErrorsAsync(RestTraceId(body), UnavailableTemplate);
    }

    [Fact]
    public async Task Rest_search_unavailable_summary_is_a_warning_and_the_request_has_no_error_event()
    {
        var url = await SearchUrlAsync();
        using var host = HostWithSearchThrowing(new SearchUnavailableException("meili down"));
        using var client = host.CreateClient();

        var response = await client.GetAsync(url);

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
        await AssertSummaryWarningWithoutErrorsAsync(RestTraceId(body), SearchTemplate);
    }

    [Fact]
    public async Task Rest_failure_during_authentication_is_a_warning_summary()
    {
        using var host = HostWithUnavailableAuthentication();
        using var client = host.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/ping");
        request.Headers.Add("Authorization", "Bearer any-token-value");

        var response = await client.SendAsync(request);

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
        await AssertSummaryWarningWithoutErrorsAsync(RestTraceId(body), UnavailableTemplate);
    }

    [Fact]
    public async Task Graphql_resolver_database_unavailable_summary_is_a_warning_and_the_request_has_no_error_event()
    {
        var query = await SearchQueryAsync();
        using var host = HostWithSearchThrowing(Down());
        using var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/graphql", new { query });

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
        await AssertSummaryWarningWithoutErrorsAsync(GraphQlTraceId(body), UnavailableTemplate);
    }

    [Fact]
    public async Task Graphql_transport_database_unavailable_summary_is_a_warning_and_the_request_has_no_error_event()
    {
        using var host = HostWithUnavailableAuthentication();
        using var client = host.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/graphql?query=%7B__typename%7D");
        request.Headers.Add("Authorization", "Bearer any-token-value");

        var response = await client.SendAsync(request);

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
        await AssertSummaryWarningWithoutErrorsAsync(GraphQlTraceId(body), UnavailableTemplate);
    }

    // GraphQL answers a search provider failure with the status HotChocolate proposes (200), which is not a 503.
    [Fact]
    public async Task Graphql_search_unavailable_answered_200_keeps_the_information_summary()
    {
        var query = await SearchQueryAsync();
        using var host = HostWithSearchThrowing(new SearchUnavailableException("meili down"));
        using var client = host.CreateClient();

        var response = await client.PostAsJsonAsync("/graphql", new { query });

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        var traceId = GraphQlTraceId(body);
        (await SummaryAsync(traceId)).Level.Should().Be(LogEventLevel.Information);
        EventsOf(traceId).Should().ContainSingle(e => e.Level == LogEventLevel.Warning && e.MessageTemplate.Text == SearchTemplate);
    }

    [Fact]
    public async Task Rest_internal_error_summary_stays_an_error()
    {
        var url = await SearchUrlAsync();
        using var host = HostWithSearchThrowing(new InvalidOperationException("boom"));
        using var client = host.CreateClient();

        var response = await client.GetAsync(url);

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError, body);
        (await SummaryAsync(RestTraceId(body))).Level.Should().Be(LogEventLevel.Error);
    }

    [Fact]
    public async Task Graphql_transport_internal_error_summary_stays_an_error()
    {
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<ILogEventSink>(_sink);
            s.AddScoped<IUserCredentialStore, BrokenCredentialStore>();
        }));
        using var client = host.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/graphql?query=%7B__typename%7D");
        request.Headers.Add("Authorization", "Bearer any-token-value");

        var response = await client.SendAsync(request);

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError, body);
        (await SummaryAsync(GraphQlTraceId(body))).Level.Should().Be(LogEventLevel.Error);
    }

    private sealed class BrokenCredentialStore : IUserCredentialStore
    {
        public Task<UserCredential?> FindByEmailAsync(string email, CancellationToken ct = default) =>
            throw new InvalidOperationException("boom");

        public Task<UserCredential?> FindByAccessTokenAsync(string tokenHash, CancellationToken ct = default) =>
            throw new InvalidOperationException("boom");

        public Task<UserCredential?> FindByIdAsync(Guid id, CancellationToken ct = default) =>
            throw new InvalidOperationException("boom");

        public Task TouchAccessTokenLastUsedAsync(Guid userId, DateTime nowUtc, CancellationToken ct = default) =>
            throw new InvalidOperationException("boom");
    }

    [Fact]
    public async Task Failing_readiness_probe_503_stays_an_error_summary()
    {
        using var host = HostWithFailingReadiness();
        using var client = host.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var summary = _sink.Events.SingleOrDefault(e =>
            e.MessageTemplate.Text.Contains("responded", StringComparison.Ordinal)
            && e.Properties.TryGetValue("RequestPath", out var path) && path.ToString() == "\"/health/ready\"");
        summary.Should().NotBeNull();
        summary!.Level.Should().Be(LogEventLevel.Error);
    }

    [Theory]
    [InlineData("/health/live", HttpStatusCode.OK)]
    [InlineData("/nosuch-route", HttpStatusCode.NotFound)]
    public async Task Success_and_client_error_summaries_stay_information(string path, HttpStatusCode expected)
    {
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILogEventSink>(_sink)));
        using var client = host.CreateClient();

        var response = await client.GetAsync(path);

        response.StatusCode.Should().Be(expected);
        var summary = _sink.Events.Single(e => e.MessageTemplate.Text.Contains("responded", StringComparison.Ordinal));
        summary.Level.Should().Be(LogEventLevel.Information);
    }

    public static TheoryData<int, bool, bool, LogEventLevel> Levels() => new()
    {
        { 200, false, false, LogEventLevel.Information },
        { 404, false, false, LogEventLevel.Information },
        { 499, false, false, LogEventLevel.Information },
        { 500, false, false, LogEventLevel.Error },
        { 503, false, false, LogEventLevel.Error },
        { 503, true, false, LogEventLevel.Warning },
        { 500, true, false, LogEventLevel.Error },
        { 504, true, false, LogEventLevel.Error },
        { 200, true, false, LogEventLevel.Information },
        { 503, true, true, LogEventLevel.Error },
        { 200, false, true, LogEventLevel.Error },
    };

    [Theory]
    [MemberData(nameof(Levels))]
    public void The_level_is_the_default_rule_except_for_a_marked_503(
        int status, bool marked, bool unhandled, LogEventLevel expected)
    {
        var context = new DefaultHttpContext();
        context.Response.StatusCode = status;
        if (marked) RequestLogLevel.MarkUnavailable(context);

        var level = RequestLogLevel.For(context, 1.0, unhandled ? new InvalidOperationException("x") : null);

        level.Should().Be(expected);
    }
}
