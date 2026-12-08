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

// PUT /api/roles/{id}/permissions: a caller who is not a super-admin turns a flag on only where it holds it.
[Collection("ApiIntegration")]
public class GrantCeilingMatrixTests(ApiFactory factory)
{
    private sealed record Row(string Collection, bool CanRead, bool CanWrite, bool CanDelete);

    private static Row R(string collection, bool r = false, bool w = false, bool d = false) => new(collection, r, w, d);

    private static object[] Body(params Row[] rows) =>
        rows.Select(r => (object)new { collection = r.Collection, canRead = r.CanRead, canWrite = r.CanWrite, canDelete = r.CanDelete })
            .ToArray();

    private static async Task<Guid> CreateRoleAsync(HttpClient admin, params Row[] grants)
    {
        var resp = await admin.PostAsJsonAsync("/api/items/role", new { name = $"ceil-{Guid.NewGuid():N}" });
        var id = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetGuid();
        if (grants.Length > 0)
            (await admin.PutAsJsonAsync($"/api/roles/{id}/permissions", Body(grants))).EnsureSuccessStatusCode();
        return id;
    }

    private static async Task<List<Row>> StoredAsync(HttpClient admin, Guid roleId)
    {
        var data = (await admin.GetFromJsonAsync<JsonElement>($"/api/roles/{roleId}/permissions")).GetProperty("data");
        return data.EnumerateArray().Select(e => new Row(
                e.GetProperty("collection").GetString()!, e.GetProperty("canRead").GetBoolean(),
                e.GetProperty("canWrite").GetBoolean(), e.GetProperty("canDelete").GetBoolean()))
            .OrderBy(r => r.Collection, StringComparer.Ordinal).ToList();
    }

    // A caller with read and write on the role collection only; returns the id of the role it holds.
    private async Task<(HttpClient Client, Guid RoleId)> RoleEditorAsync()
    {
        var (client, userId) = await factory.CreateEditorClientAsync(["role"], ["role"]);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
        var link = await db.Queryable<UserRole>().Where(ur => ur.UserId == userId).FirstAsync();
        return (client, link.RoleId);
    }

    [Fact]
    public async Task A_caller_cannot_grant_itself_a_collection_it_does_not_hold()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var (editor, ownRole) = await RoleEditorAsync();
        var before = await StoredAsync(admin, ownRole);

        var resp = await editor.PutAsJsonAsync($"/api/roles/{ownRole}/permissions",
            Body(R("role", r: true, w: true), R("user", r: true, w: true, d: true)));

        var text = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, text);
        JsonDocument.Parse(text).RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("FORBIDDEN");
        text.Should().Contain("user");
        (await StoredAsync(admin, ownRole)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Re_putting_a_matrix_unchanged_keeps_grants_the_caller_does_not_hold()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var (editor, _) = await RoleEditorAsync();
        var target = await CreateRoleAsync(admin, R("user", r: true, w: true, d: true), R("fxTag", r: true));

        var resp = await editor.PutAsJsonAsync($"/api/roles/{target}/permissions",
            Body(R("user", r: true, w: true, d: true), R("fxTag", r: true)));

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        (await StoredAsync(admin, target)).Should().BeEquivalentTo(
            [R("fxTag", r: true), R("user", r: true, w: true, d: true)]);
    }

    [Fact]
    public async Task A_caller_may_remove_a_grant_it_does_not_hold()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var (editor, _) = await RoleEditorAsync();
        var target = await CreateRoleAsync(admin, R("user", r: true, w: true), R("fxTag", r: true));

        var resp = await editor.PutAsJsonAsync($"/api/roles/{target}/permissions", Body(R("fxTag", r: true)));

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        (await StoredAsync(admin, target)).Should().BeEquivalentTo([R("fxTag", r: true)]);
    }

    [Fact]
    public async Task A_caller_may_add_a_grant_it_holds()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var (editor, _) = await RoleEditorAsync();
        var target = await CreateRoleAsync(admin);

        var resp = await editor.PutAsJsonAsync($"/api/roles/{target}/permissions", Body(R("role", r: true, w: true)));

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        (await StoredAsync(admin, target)).Should().BeEquivalentTo([R("role", r: true, w: true)]);
    }

    [Fact]
    public async Task A_super_admin_may_grant_anything()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var target = await CreateRoleAsync(admin);

        var resp = await admin.PutAsJsonAsync($"/api/roles/{target}/permissions",
            Body(R("user", r: true, w: true, d: true)));

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
    }
}
