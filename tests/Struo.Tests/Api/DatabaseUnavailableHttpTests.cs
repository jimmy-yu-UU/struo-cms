using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Struo.Api.GraphQl;
using Struo.Application.Search;
using Struo.Application.Security;
using Struo.Domain.Query;
using Struo.Tests.GraphQl;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>
/// A database that cannot serve a request is 503 DATABASE_UNAVAILABLE with Retry-After on REST and GraphQL,
/// whether the failure surfaces in a resolver or controller or earlier, during authentication.
/// </summary>
[Collection("ApiIntegration")]
public class DatabaseUnavailableHttpTests(ApiFactory factory)
{
    private const string FixedMessage = "The database is temporarily unavailable.";
    private const string Secret = "10.9.8.7:5432 password=hunter2";

    private sealed class UnavailableCredentialStore : IUserCredentialStore
    {
        private static DatabaseUnavailableException Down() => new("down", new InvalidOperationException(Secret));

        public Task<UserCredential?> FindByEmailAsync(string email, CancellationToken ct = default) => throw Down();

        public Task<UserCredential?> FindByAccessTokenAsync(string tokenHash, CancellationToken ct = default) => throw Down();

        public Task<UserCredential?> FindByIdAsync(Guid id, CancellationToken ct = default) => throw Down();

        public Task TouchAccessTokenLastUsedAsync(Guid userId, DateTime nowUtc, CancellationToken ct = default) => throw Down();
    }

    private WebApplicationFactory<Program> HostWithSearchThrowing(Exception exception, int? retryAfterSeconds = null) =>
        Configure(b => b.ConfigureServices(s =>
            s.AddSingleton<ISearchProvider>(new ScriptedSearchProvider(_ => throw exception))), retryAfterSeconds);

    private WebApplicationFactory<Program> HostWithUnavailableAuthentication() =>
        Configure(b => b.ConfigureServices(s => s.AddScoped<IUserCredentialStore, UnavailableCredentialStore>()), null);

    private WebApplicationFactory<Program> Configure(Action<IWebHostBuilder> services, int? retryAfterSeconds) =>
        factory.WithWebHostBuilder(b =>
        {
            services(b);
            if (retryAfterSeconds is { } seconds)
                b.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["Database:UnavailableRetryAfterSeconds"] = seconds.ToString(CultureInfo.InvariantCulture) }));
        });

    private static DatabaseUnavailableException Down() => new("down", new InvalidOperationException(Secret));

    private static string RetryAfter(HttpResponseMessage response) =>
        response.Headers.GetValues("Retry-After").Should().ContainSingle().Subject;

    private async Task<string> SeedCategoryAsync()
    {
        var (_, category, _) = await FacetSeed.SeedAsync(factory);
        return category;
    }

    [Fact]
    public async Task Rest_answers_503_with_the_envelope_the_fixed_message_and_Retry_After_five()
    {
        var category = await SeedCategoryAsync();
        using var host = HostWithSearchThrowing(Down());
        using var client = host.CreateClient();

        var response = await client.GetAsync($"/api/items/fxArticle?filter[categoryId][_eq]={category}&search=zzz");

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
        RetryAfter(response).Should().Be("5");
        body.Should().NotContain("hunter2");
        var error = JsonDocument.Parse(body).RootElement.GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("DATABASE_UNAVAILABLE");
        error.GetProperty("message").GetString().Should().Be(FixedMessage);
    }

    [Fact]
    public async Task Rest_Retry_After_follows_the_configured_seconds()
    {
        var category = await SeedCategoryAsync();
        using var host = HostWithSearchThrowing(Down(), retryAfterSeconds: 17);
        using var client = host.CreateClient();

        var response = await client.GetAsync($"/api/items/fxArticle?filter[categoryId][_eq]={category}&search=zzz");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        RetryAfter(response).Should().Be("17");
    }

    [Fact]
    public async Task Rest_failure_during_authentication_is_503_with_Retry_After()
    {
        using var host = HostWithUnavailableAuthentication();
        using var client = host.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/ping");
        request.Headers.Add("Authorization", "Bearer any-token-value");

        var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        RetryAfter(response).Should().Be("5");
    }

    [Fact]
    public async Task Graphql_transport_path_is_503_with_Retry_After_and_the_errors_shape()
    {
        using var host = HostWithUnavailableAuthentication();
        using var client = host.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/graphql?query=%7B__typename%7D");
        request.Headers.Add("Authorization", "Bearer any-token-value");

        var response = await client.SendAsync(request);

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
        RetryAfter(response).Should().Be("5");
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.TryGetProperty("data", out _).Should().BeFalse(body);
        var error = doc.RootElement.GetProperty("errors").EnumerateArray().Should().ContainSingle().Subject;
        error.GetProperty("message").GetString().Should().Be(FixedMessage);
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("DATABASE_UNAVAILABLE");
        body.Should().NotContain("hunter2");
    }

    private static async Task<(HttpResponseMessage Response, JsonElement Root)> PostAsync(HttpClient client, string query)
    {
        var response = await client.PostAsJsonAsync("/graphql", new { query });
        return (response, JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement);
    }

    [Fact]
    public async Task Graphql_resolver_error_is_503_with_Retry_After_the_code_and_the_fixed_message()
    {
        var category = await SeedCategoryAsync();
        using var host = HostWithSearchThrowing(Down());
        using var client = host.CreateClient();

        var (response, root) = await PostAsync(client,
            $$"""{ fxArticles(filter: { categoryId: { eq: "{{category}}" } }, search: "zzz") { total } }""");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, root.GetRawText());
        RetryAfter(response).Should().Be("5");
        var error = root.GetProperty("errors")[0];
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("DATABASE_UNAVAILABLE");
        error.GetProperty("message").GetString().Should().Be(FixedMessage);
        root.GetRawText().Should().NotContain("hunter2");
    }

    [Fact]
    public async Task Graphql_result_with_partial_data_and_a_DATABASE_UNAVAILABLE_error_is_still_503_with_Retry_After()
    {
        var source = new FakeGraphQlDataSource { OnGet = (_, _, _, _) => throw Down() };
        using var host = Configure(b => b.ConfigureServices(s => s.AddScoped<IGraphQlDataSource>(_ => source)), null);
        using var client = host.CreateClient();

        var (response, root) = await PostAsync(client, "{ ok: fxCategories { total } failing: fxCategory(id: \"1\") { id } }");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, root.GetRawText());
        RetryAfter(response).Should().Be("5");
        root.GetProperty("data").GetProperty("ok").GetProperty("total").GetInt32().Should().Be(0);
        root.GetProperty("data").GetProperty("failing").ValueKind.Should().Be(JsonValueKind.Null);
        root.GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString().Should().Be("DATABASE_UNAVAILABLE");
    }

    [Fact]
    public async Task Graphql_Retry_After_follows_the_configured_seconds()
    {
        var category = await SeedCategoryAsync();
        using var host = HostWithSearchThrowing(Down(), retryAfterSeconds: 17);
        using var client = host.CreateClient();

        var (response, _) = await PostAsync(client,
            $$"""{ fxArticles(filter: { categoryId: { eq: "{{category}}" } }, search: "zzz") { total } }""");

        RetryAfter(response).Should().Be("17");
    }

    // Pinned: the formatter changes the status only for DATABASE_UNAVAILABLE.
    [Fact]
    public async Task Graphql_resolver_errors_with_other_codes_keep_their_status_and_carry_no_Retry_After()
    {
        var category = await SeedCategoryAsync();
        var query = $$"""{ fxArticles(filter: { categoryId: { eq: "{{category}}" } }, search: "zzz") { total } }""";

        using var searchHost = HostWithSearchThrowing(new SearchUnavailableException("meili down"));
        using var searchClient = searchHost.CreateClient();
        var (searchResponse, searchRoot) = await PostAsync(searchClient, query);

        using var internalHost = HostWithSearchThrowing(new InvalidOperationException("boom"));
        using var internalClient = internalHost.CreateClient();
        var (internalResponse, internalRoot) = await PostAsync(internalClient, query);

        searchRoot.GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString().Should().Be("SEARCH_UNAVAILABLE");
        searchResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        searchResponse.Headers.Contains("Retry-After").Should().BeFalse();
        internalRoot.GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString().Should().Be("INTERNAL_SERVER_ERROR");
        internalResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        internalResponse.Headers.Contains("Retry-After").Should().BeFalse();
    }
}
