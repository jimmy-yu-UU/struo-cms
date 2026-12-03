using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Struo.Infrastructure.Identity;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// A permission row written through the item API names a known collection, stored in the casing the
// metadata reports, as PUT /api/roles/{id}/permissions does.
[Collection("ApiIntegration")]
public class PermissionCollectionNameTests(ApiFactory factory)
{
    private static JsonElement Data(string body) => JsonDocument.Parse(body).RootElement.GetProperty("data");

    private static async Task<Guid> CreateRoleAsync(HttpClient admin)
    {
        var resp = await admin.PostAsJsonAsync("/api/items/role", new { name = $"perm-name-{Guid.NewGuid():N}" });
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return Guid.Parse(Data(await resp.Content.ReadAsStringAsync()).GetProperty("id").GetString()!);
    }

    private static async Task<string> StoredCollectionAsync(HttpClient admin, Guid roleId)
    {
        var resp = await admin.GetAsync($"/api/roles/{roleId}/permissions");
        var rows = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
        return rows.EnumerateArray().Single().GetProperty("collection").GetString()!;
    }

    [Fact]
    public async Task Create_with_an_unknown_collection_is_400()
    {
        const string collection = "not-a-collection";
        var admin = await factory.CreateAuthenticatedClientAsync();
        var role = await CreateRoleAsync(admin);

        var resp = await admin.PostAsJsonAsync("/api/items/permission", new { roleId = role, collection, canRead = true });

        var body = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest, body);
        JsonDocument.Parse(body).RootElement.GetProperty("error").GetProperty("code").GetString()
            .Should().Be("BAD_USER_INPUT");
    }

    [Fact]
    public async Task Create_stores_the_collection_in_the_casing_the_metadata_reports()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var role = await CreateRoleAsync(admin);

        var resp = await admin.PostAsJsonAsync("/api/items/permission",
            new { roleId = role, collection = "MEDIAFOLDER", canRead = true });

        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        Data(await resp.Content.ReadAsStringAsync()).GetProperty("collection").GetString().Should().Be("mediaFolder");
        (await StoredCollectionAsync(admin, role)).Should().Be("mediaFolder");
    }

    [Fact]
    public async Task Update_to_an_unknown_collection_is_400_and_a_known_one_is_stored_canonical()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var role = await CreateRoleAsync(admin);
        var created = await admin.PostAsJsonAsync("/api/items/permission",
            new { roleId = role, collection = "language", canRead = true });
        var id = Data(await created.Content.ReadAsStringAsync()).GetProperty("id").GetString();

        var bad = await admin.PutAsJsonAsync($"/api/items/permission/{id}", new { collection = "nope" });
        var good = await admin.PutAsJsonAsync($"/api/items/permission/{id}", new { collection = "MEDIAFOLDER" });

        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest, await bad.Content.ReadAsStringAsync());
        good.StatusCode.Should().Be(HttpStatusCode.OK, await good.Content.ReadAsStringAsync());
        (await StoredCollectionAsync(admin, role)).Should().Be("mediaFolder");
    }

    [Fact]
    public async Task Update_that_leaves_the_collection_alone_still_works()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var role = await CreateRoleAsync(admin);
        var created = await admin.PostAsJsonAsync("/api/items/permission",
            new { roleId = role, collection = "language", canRead = true });
        var id = Data(await created.Content.ReadAsStringAsync()).GetProperty("id").GetString();

        var resp = await admin.PutAsJsonAsync($"/api/items/permission/{id}", new { canWrite = true });

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        (await StoredCollectionAsync(admin, role)).Should().Be("language");
    }

    [Fact]
    public async Task Update_that_leaves_an_unknown_stored_collection_alone_still_works()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var role = await CreateRoleAsync(admin);
        var rowId = Guid.CreateVersion7();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
            await db.Insertable(new Permission { Id = rowId, RoleId = role, Collection = "removed-collection", CanRead = true })
                .ExecuteCommandAsync();
        }

        var untouched = await admin.PutAsJsonAsync($"/api/items/permission/{rowId}", new { canWrite = true });
        var renamed = await admin.PutAsJsonAsync($"/api/items/permission/{rowId}", new { collection = "another-gone" });

        untouched.StatusCode.Should().Be(HttpStatusCode.OK, await untouched.Content.ReadAsStringAsync());
        renamed.StatusCode.Should().Be(HttpStatusCode.BadRequest, await renamed.Content.ReadAsStringAsync());
    }
}
