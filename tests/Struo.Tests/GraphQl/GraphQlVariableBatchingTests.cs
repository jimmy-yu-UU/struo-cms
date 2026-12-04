using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.GraphQl;

/// <summary>
/// An array under <c>variables</c> runs one operation once per variable set (variable batching, which stays
/// enabled). The static cost limits add up across the sets, and <c>GraphQl:MaxBatchSize</c> bounds how
/// many sets one request may carry.
/// </summary>
[Collection("ApiIntegration")]
public class GraphQlVariableBatchingTests
{
    private const string BatchQuery = "query($a:Int){ fxArticles(limit:$a){ items { id } } }";
    private const string Everything = "*/*";
    private const string GraphQlResponseJson = "application/graphql-response+json";

    private static async Task<(HttpStatusCode Status, string Body)> PostAsync(
        ForkHost host, int variableSets, string accept)
    {
        var sets = string.Join(",", Enumerable.Range(0, variableSets).Select(i => $"{{\"a\":{i + 1}}}"));
        var body = $"{{\"query\":\"{BatchQuery}\",\"variables\":[{sets}]}}";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/graphql")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse(accept));
        using var response = await host.CreateClient().SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static JsonElement FirstError(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("errors")[0].Clone();
    }

    // Pin: the summed cost of a variable batch is what the cost limit is compared with. Single-set cost of
    // BatchQuery is 11; a limit of 25 admits one set and refuses three (33). A HotChocolate upgrade that
    // costs a batch as one operation turns this red.
    [SqliteOnlyFact("starts a full host on a SQLite temp database")]
    public async Task The_field_cost_of_a_variable_batch_is_summed_across_its_sets()
    {
        await using var host = await ForkHost.StartAsync(mutate: s => s["GraphQl:MaxFieldCost"] = "25");

        var (_, single) = await PostAsync(host, 1, Everything);
        var (status, batch) = await PostAsync(host, 3, Everything);

        single.Should().NotContain("HC0047", "one set costs 11, under the limit of 25");
        status.Should().Be(HttpStatusCode.BadRequest, batch);
        var error = FirstError(batch);
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("HC0047");
        error.GetProperty("extensions").GetProperty("fieldCost").GetDouble().Should().Be(33);
    }

    // Pin: the type cost adds up the same way. One set costs 3; a limit of 5 admits one set and refuses three (9).
    [SqliteOnlyFact("starts a full host on a SQLite temp database")]
    public async Task The_type_cost_of_a_variable_batch_is_summed_across_its_sets()
    {
        await using var host = await ForkHost.StartAsync(mutate: s => s["GraphQl:MaxTypeCost"] = "5");

        var (_, single) = await PostAsync(host, 1, Everything);
        var (status, batch) = await PostAsync(host, 3, Everything);

        single.Should().NotContain("maximum allowed type cost", "one set costs 3, under the limit of 5");
        status.Should().Be(HttpStatusCode.BadRequest, batch);
        var extensions = FirstError(batch).GetProperty("extensions");
        extensions.GetProperty("code").GetString().Should().Be("HC0047");
        extensions.GetProperty("typeCost").GetDouble().Should().Be(9);
    }

    [SqliteOnlyFact("starts a full host on a SQLite temp database")]
    public async Task A_batch_at_the_limit_runs_every_set()
    {
        await using var host = await ForkHost.StartAsync(mutate: s => s["GraphQl:MaxBatchSize"] = "2");

        var (status, body) = await PostAsync(host, 2, Everything);

        status.Should().Be(HttpStatusCode.OK);
        body.Should().Contain("\"variableIndex\":0").And.Contain("\"variableIndex\":1").And.NotContain("HC0009");
    }

    [SqliteOnlyTheory("starts a full host on a SQLite temp database")]
    [InlineData(Everything)]
    [InlineData(GraphQlResponseJson)]
    public async Task A_batch_over_the_limit_is_a_400_in_the_GraphQL_error_shape(string accept)
    {
        await using var host = await ForkHost.StartAsync(mutate: s => s["GraphQl:MaxBatchSize"] = "2");

        var (status, body) = await PostAsync(host, 3, accept);

        status.Should().Be(HttpStatusCode.BadRequest, body);
        var error = FirstError(body);
        error.GetProperty("message").GetString().Should().Be("The batch size exceeds the maximum allowed batch size of 2.");
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("HC0009");
        error.GetProperty("extensions").GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
    }

    [SqliteOnlyFact("starts a full host on a SQLite temp database")]
    public async Task The_shipped_limit_is_fifty_sets()
    {
        await using var host = await ForkHost.StartAsync();

        var (status, body) = await PostAsync(host, 51, Everything);

        status.Should().Be(HttpStatusCode.BadRequest, body);
        FirstError(body).GetProperty("message").GetString().Should().Contain("maximum allowed batch size of 50");
    }
}
