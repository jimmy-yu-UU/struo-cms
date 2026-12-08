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

// The permission item write (REST and GraphQL): a caller who is not a super-admin turns a flag on only where
// it holds that flag on the named collection.
[Collection("ApiIntegration")]
public class GrantCeilingItemTests(ApiFactory factory)
{
    private const string Held = "role";
    private const string NotHeld = "fxTag";

    private static async Task<Guid> RoleAsync(HttpClient admin)
    {
        var resp = await admin.PostAsJsonAsync("/api/items/role", new { name = $"item-{Guid.NewGuid():N}" });
        return (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetGuid();
    }

    private static async Task<Guid> GrantAsync(HttpClient admin, Guid role, string collection, bool read, bool write)
    {
        var resp = await admin.PostAsJsonAsync("/api/items/permission",
            new { roleId = role, collection, canRead = read, canWrite = write });
        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
        return (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetGuid();
    }

    private async Task<HttpClient> RoleEditorAsync() =>
        (await factory.CreateEditorClientAsync([Held], [Held])).client;

    private async Task<Permission> StoredAsync(Guid rowId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISqlSugarClient>()
            .Queryable<Permission>().Where(p => p.Id == rowId).FirstAsync();
    }

    private static async Task<JsonElement> GraphQlAsync(HttpClient c, string query) =>
        JsonDocument.Parse(await (await c.PostAsJsonAsync("/graphql", new { query })).Content.ReadAsStringAsync()).RootElement;

    private static string FirstError(JsonElement result) =>
        result.TryGetProperty("errors", out var errors) ? errors[0].GetProperty("message").GetString() ?? "" : "";

    [Fact]
    public async Task Creating_a_grant_the_caller_does_not_hold_is_403_and_stores_nothing()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var role = await RoleAsync(admin);
        var editor = await RoleEditorAsync();

        var resp = await editor.PostAsJsonAsync("/api/items/permission",
            new { roleId = role, collection = NotHeld, canRead = true });

        var text = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, text);
        JsonDocument.Parse(text).RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("FORBIDDEN");
        text.Should().Contain(NotHeld);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/roles/{role}/permissions"))
            .GetProperty("data").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Creating_a_grant_the_caller_holds_is_allowed()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var role = await RoleAsync(admin);
        var editor = await RoleEditorAsync();

        var resp = await editor.PostAsJsonAsync("/api/items/permission",
            new { roleId = role, collection = Held, canRead = true, canWrite = true });

        resp.StatusCode.Should().Be(HttpStatusCode.Created, await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Turning_a_flag_on_without_holding_it_is_403_and_the_row_is_unchanged()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var row = await GrantAsync(admin, await RoleAsync(admin), NotHeld, read: true, write: false);
        var editor = await RoleEditorAsync();

        var resp = await editor.PutAsJsonAsync($"/api/items/permission/{row}", new { canWrite = true });

        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, await resp.Content.ReadAsStringAsync());
        (await StoredAsync(row)).CanWrite.Should().BeFalse();
    }

    [Fact]
    public async Task An_update_that_keeps_a_flag_on_or_turns_one_off_is_allowed()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var row = await GrantAsync(admin, await RoleAsync(admin), NotHeld, read: true, write: true);
        var editor = await RoleEditorAsync();

        // Read stays on while write goes off: nothing is turned on.
        var resp = await editor.PutAsJsonAsync($"/api/items/permission/{row}", new { canRead = true, canWrite = false });

        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var stored = await StoredAsync(row);
        (stored.CanRead, stored.CanWrite).Should().Be((true, false));
    }

    [Fact]
    public async Task Moving_a_grant_to_another_role_checks_every_flag_that_is_on()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var source = await RoleAsync(admin);
        var target = await RoleAsync(admin);
        var row = await GrantAsync(admin, source, NotHeld, read: true, write: false);
        var editor = await RoleEditorAsync();

        var resp = await editor.PutAsJsonAsync($"/api/items/permission/{row}", new { roleId = target });

        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, await resp.Content.ReadAsStringAsync());
        (await StoredAsync(row)).RoleId.Should().Be(source);
    }

    [Fact]
    public async Task A_super_admin_may_grant_anything_through_the_item_path()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        await GrantAsync(admin, await RoleAsync(admin), NotHeld, read: true, write: true);
    }

    [Fact]
    public async Task Graphql_refuses_a_flag_the_caller_does_not_hold_and_allows_one_it_holds()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();
        var role = await RoleAsync(admin);
        var editor = await RoleEditorAsync();

        var refused = await GraphQlAsync(editor,
            "mutation { createPermission(input: { roleId: \"" + role + "\", collection: \"" + NotHeld + "\", canRead: true }) { id } }");
        FirstError(refused).Should().Contain("Only a super-admin").And.Contain(NotHeld);

        var allowed = await GraphQlAsync(editor,
            "mutation { createPermission(input: { roleId: \"" + role + "\", collection: \"" + Held + "\", canRead: true }) { id } }");
        FirstError(allowed).Should().BeEmpty();
        allowed.GetProperty("data").GetProperty("createPermission").GetProperty("id").GetString().Should().NotBeNullOrEmpty();
    }
}
