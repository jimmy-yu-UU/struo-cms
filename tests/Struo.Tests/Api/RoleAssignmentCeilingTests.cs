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

// A caller who is not a super-admin makes a user a member only of a role whose grants are all flags the caller
// holds (the public floor counts as held); removing a membership or keeping one is never refused.
[Collection("ApiIntegration")]
public class RoleAssignmentCeilingTests(ApiFactory factory)
{
    private const string NotHeld = "fxTag";

    private async Task<T> WithDbAsync<T>(Func<ISqlSugarClient, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<ISqlSugarClient>());
    }

    private Task<Guid> RoleAsync(params (string Collection, bool Read, bool Write)[] grants) =>
        WithDbAsync(async db =>
        {
            var role = new Role { Id = Guid.CreateVersion7(), Name = $"ceil-{Guid.NewGuid():N}" };
            await db.Insertable(role).ExecuteCommandAsync();
            foreach (var (collection, read, write) in grants)
                await db.Insertable(new Permission
                {
                    Id = Guid.CreateVersion7(), RoleId = role.Id, Collection = collection, CanRead = read, CanWrite = write,
                }).ExecuteCommandAsync();
            return role.Id;
        });

    private Task<Guid> UserAsync(params Guid[] roles) =>
        WithDbAsync(async db =>
        {
            var id = Guid.CreateVersion7();
            await db.Insertable(new User { Id = id, Email = $"ceil-{id:N}@struo.test", Password = "x", IsActive = true })
                .ExecuteCommandAsync();
            foreach (var role in roles)
                await db.Insertable(new UserRole { Id = Guid.CreateVersion7(), UserId = id, RoleId = role }).ExecuteCommandAsync();
            return id;
        });

    private Task<List<Guid>> MembershipsAsync(Guid userId) =>
        WithDbAsync(db => db.Queryable<UserRole>().Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToListAsync());

    private Task<Guid> RowAsync(Guid userId, Guid roleId) =>
        WithDbAsync(async db => (await db.Queryable<UserRole>()
            .Where(ur => ur.UserId == userId && ur.RoleId == roleId).FirstAsync()).Id);

    // Write on `user` (which governs the hidden userRole junction), and read on `role` for the relation links.
    private async Task<HttpClient> ManagerAsync() =>
        (await factory.CreateEditorClientAsync(["user", "role"], ["user"])).client;

    private static async Task<string> ForbiddenAsync(HttpResponseMessage resp)
    {
        var text = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, text);
        JsonDocument.Parse(text).RootElement.GetProperty("error").GetProperty("code").GetString().Should().Be("FORBIDDEN");
        return text;
    }

    private static async Task<JsonElement> GraphQlAsync(HttpClient c, string query) =>
        JsonDocument.Parse(await (await c.PostAsJsonAsync("/graphql", new { query })).Content.ReadAsStringAsync()).RootElement;

    private static string FirstError(JsonElement result) =>
        result.TryGetProperty("errors", out var errors) ? errors[0].GetProperty("message").GetString() ?? "" : "";

    // ------------------------------------------------------------ userRole item write

    [Fact]
    public async Task Creating_a_membership_in_a_role_with_a_flag_the_caller_lacks_is_403_naming_the_collection()
    {
        var role = await RoleAsync((NotHeld, true, false));
        var user = await UserAsync();
        var manager = await ManagerAsync();

        var text = await ForbiddenAsync(await manager.PostAsJsonAsync("/api/items/userRole", new { userId = user, roleId = role }));

        text.Should().Contain(NotHeld).And.Contain("Only a super-admin").And.NotContain(role.ToString());
        (await MembershipsAsync(user)).Should().BeEmpty();
    }

    [Fact]
    public async Task Updating_a_membership_to_a_role_with_a_flag_the_caller_lacks_is_403_and_the_row_is_unchanged()
    {
        var plain = await RoleAsync();
        var unheld = await RoleAsync((NotHeld, true, false));
        var user = await UserAsync(plain);
        var row = await RowAsync(user, plain);
        var manager = await ManagerAsync();

        await ForbiddenAsync(await manager.PutAsJsonAsync($"/api/items/userRole/{row}", new { roleId = unheld }));

        (await MembershipsAsync(user)).Should().Equal(plain);
    }

    [Fact]
    public async Task Moving_a_membership_of_such_a_role_to_another_user_is_403()
    {
        var unheld = await RoleAsync((NotHeld, true, false));
        var holder = await UserAsync(unheld);
        var receiver = await UserAsync();
        var row = await RowAsync(holder, unheld);
        var manager = await ManagerAsync();

        await ForbiddenAsync(await manager.PutAsJsonAsync($"/api/items/userRole/{row}", new { userId = receiver }));

        (await MembershipsAsync(receiver)).Should().BeEmpty();
        (await MembershipsAsync(holder)).Should().Equal(unheld);
    }

    [Fact]
    public async Task A_membership_in_a_role_whose_flags_are_all_held_is_allowed()
    {
        var held = await RoleAsync(("user", true, true));
        var user = await UserAsync();
        var manager = await ManagerAsync();

        (await manager.PostAsJsonAsync("/api/items/userRole", new { userId = user, roleId = held }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await MembershipsAsync(user)).Should().Equal(held);
    }

    [Fact]
    public async Task A_role_without_grants_can_be_assigned_by_anyone_with_write_on_user()
    {
        var empty = await RoleAsync();
        var user = await UserAsync();
        var manager = await ManagerAsync();

        (await manager.PostAsJsonAsync("/api/items/userRole", new { userId = user, roleId = empty }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_flag_the_caller_holds_only_through_the_public_role_counts_as_held()
    {
        var collection = $"publicOnly{Guid.NewGuid():N}";
        var publicGrant = await WithDbAsync(async db =>
        {
            var publicRole = await db.Queryable<Role>().Where(r => r.Name == "public").FirstAsync();
            var row = new Permission { Id = Guid.CreateVersion7(), RoleId = publicRole.Id, Collection = collection, CanRead = true };
            await db.Insertable(row).ExecuteCommandAsync();
            return row.Id;
        });
        try
        {
            var role = await RoleAsync((collection, true, false));
            var user = await UserAsync();
            var manager = await ManagerAsync();

            (await manager.PostAsJsonAsync("/api/items/userRole", new { userId = user, roleId = role }))
                .StatusCode.Should().Be(HttpStatusCode.Created);
        }
        finally
        {
            await WithDbAsync(db => db.Deleteable<Permission>().Where(p => p.Id == publicGrant).ExecuteCommandAsync());
        }
    }

    [Fact]
    public async Task Removing_a_membership_of_such_a_role_is_never_refused()
    {
        var unheld = await RoleAsync((NotHeld, true, false));
        var user = await UserAsync(unheld);
        var row = await RowAsync(user, unheld);
        var manager = await ManagerAsync();

        (await manager.DeleteAsync($"/api/items/userRole/{row}?purge=true")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await MembershipsAsync(user)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_super_admin_may_assign_any_role()
    {
        var unheld = await RoleAsync((NotHeld, true, true));
        var user = await UserAsync();
        var admin = await factory.CreateAuthenticatedClientAsync();

        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = user, roleId = unheld }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    // ------------------------------------------------------------ user item write (`roles`)

    [Fact]
    public async Task A_user_update_adding_such_a_role_is_403_and_the_roles_are_unchanged()
    {
        var kept = await RoleAsync();
        var unheld = await RoleAsync((NotHeld, true, false));
        var user = await UserAsync(kept);
        var manager = await ManagerAsync();

        await ForbiddenAsync(await manager.PutAsJsonAsync($"/api/items/user/{user}", new { roles = new[] { kept, unheld } }));

        (await MembershipsAsync(user)).Should().Equal(kept);
    }

    [Fact]
    public async Task A_user_update_that_resubmits_roles_the_user_already_has_is_allowed()
    {
        var unheld = await RoleAsync((NotHeld, true, false));
        var user = await UserAsync(unheld);
        var manager = await ManagerAsync();

        (await manager.PutAsJsonAsync($"/api/items/user/{user}", new { name = "same", roles = new[] { unheld } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_user_update_removing_such_a_role_is_allowed()
    {
        var unheld = await RoleAsync((NotHeld, true, false));
        var user = await UserAsync(unheld);
        var manager = await ManagerAsync();

        (await manager.PutAsJsonAsync($"/api/items/user/{user}", new { roles = Array.Empty<Guid>() }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await MembershipsAsync(user)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_user_update_adding_a_role_whose_flags_are_held_is_allowed()
    {
        var held = await RoleAsync(("user", true, true));
        var user = await UserAsync();
        var manager = await ManagerAsync();

        (await manager.PutAsJsonAsync($"/api/items/user/{user}", new { roles = new[] { held } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await MembershipsAsync(user)).Should().Equal(held);
    }

    [Fact]
    public async Task A_user_create_through_the_item_api_is_refused_before_any_role_is_looked_at()
    {
        var unheld = await RoleAsync((NotHeld, true, false));
        var manager = await ManagerAsync();

        var resp = await manager.PostAsJsonAsync("/api/items/user",
            new { email = $"c-{Guid.NewGuid():N}@struo.test", roles = new[] { unheld } });

        resp.StatusCode.Should().NotBe(HttpStatusCode.Created);
    }

    // ------------------------------------------------------------ GraphQL

    [Fact]
    public async Task Graphql_updateUser_adding_such_a_role_is_refused_and_a_held_role_is_allowed()
    {
        var unheld = await RoleAsync((NotHeld, true, false));
        var held = await RoleAsync(("user", true, true));
        var user = await UserAsync();
        var manager = await ManagerAsync();

        var refused = await GraphQlAsync(manager,
            "mutation { updateUser(id: \"" + user + "\", input: { roles: [\"" + unheld + "\"] }) { id } }");
        FirstError(refused).Should().Contain("Only a super-admin").And.Contain(NotHeld);
        (await MembershipsAsync(user)).Should().BeEmpty();

        var allowed = await GraphQlAsync(manager,
            "mutation { updateUser(id: \"" + user + "\", input: { roles: [\"" + held + "\"] }) { id } }");
        FirstError(allowed).Should().BeEmpty(allowed.ToString());
    }

    [Fact]
    public async Task Graphql_createUserRole_and_updateUserRole_follow_the_same_rule()
    {
        var unheld = await RoleAsync((NotHeld, true, false));
        var plain = await RoleAsync();
        var user = await UserAsync(plain);
        var other = await UserAsync();
        var row = await RowAsync(user, plain);
        var manager = await ManagerAsync();

        var created = await GraphQlAsync(manager,
            "mutation { createUserRole(input: { userId: \"" + other + "\", roleId: \"" + unheld + "\" }) { id } }");
        FirstError(created).Should().Contain("Only a super-admin").And.Contain(NotHeld);
        (await MembershipsAsync(other)).Should().BeEmpty();

        var updated = await GraphQlAsync(manager,
            "mutation { updateUserRole(id: \"" + row + "\", input: { roleId: \"" + unheld + "\" }) { id } }");
        FirstError(updated).Should().Contain("Only a super-admin").And.Contain(NotHeld);
        (await MembershipsAsync(user)).Should().Equal(plain);
    }
}
