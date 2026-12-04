using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Query;

// Rows tied on a many-to-many nested sort keep the order the editor arranged on the junction.
[Collection("ApiIntegration")]
public class NestedManyToManySortTieTests(ApiFactory factory)
{
    private static async Task<string> Post(HttpClient c, string collection, object body)
    {
        var response = await c.PostAsJsonAsync($"/api/items/{collection}", body);
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return JsonDocument.Parse(text).RootElement.GetProperty("data").GetProperty("id").GetString()!;
    }

    private static async Task<List<string>> TagOrder(HttpClient c, string article, string sort)
    {
        var body = new
        {
            filter = new { id = new Dictionary<string, object> { ["_eq"] = article } },
            deep = new { tags = new { sort = new[] { sort } } },
        };
        var response = await c.PostAsJsonAsync("/api/items/fxArticle/query?locale=en", body);
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return JsonDocument.Parse(text).RootElement.GetProperty("data")[0].GetProperty("tags").EnumerateArray()
            .Select(t => t.GetProperty("id").GetString()!).ToList();
    }

    [Fact]
    public async Task Tied_rows_stay_in_the_junction_order_whichever_order_it_holds()
    {
        var c = await factory.CreateAuthenticatedClientAsync();
        var name = $"tie-{Guid.NewGuid():N}";
        var tags = new List<string>();
        for (var i = 0; i < 4; i++) tags.Add(await Post(c, "fxTag", new { name }));

        foreach (var order in new[] { tags, Enumerable.Reverse(tags).ToList() })
        {
            var article = await Post(c, "fxArticle", new
            {
                status = "draft", tags = order, translations = new { en = new { title = "tie" } },
            });

            (await TagOrder(c, article, "name")).Should().Equal(order);
        }
    }
}
