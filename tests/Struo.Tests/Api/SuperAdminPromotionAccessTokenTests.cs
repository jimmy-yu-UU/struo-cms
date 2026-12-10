using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Struo.Application.Query;
using Struo.Application.Security;
using Struo.Infrastructure.Identity;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// A write that makes a user a member of a super-admin role they did not belong to clears that user's API access
// token in the same statement that moves the session generation; every other write leaves the token alone.
[Collection("ApiIntegration")]
public class SuperAdminPromotionAccessTokenTests(ApiFactory factory)
{
    private const string Password = "promo-token-pw-123456";

    // Fails the write after the core interceptors have run, inside its transaction.
    private sealed class FailAfterCoreInterceptor : IItemWriteInterceptor
    {
        public bool AppliesTo(string collection) => collection == "user";

        public Task InTransactionAsync(ItemWriteContext context, CancellationToken ct) =>
            context.Operation == ItemWriteOperation.Update
                ? throw new InvalidOperationException("forced rollback")
                : Task.CompletedTask;
    }

    private async Task<T> WithDbAsync<T>(Func<ISqlSugarClient, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<ISqlSugarClient>());
    }

    private async Task<Guid> SuperRoleAsync()
    {
        await factory.EnsureAdminSeededAsync();
        return await WithDbAsync(async db => (await db.Queryable<Role>().Where(r => r.Name == "admin").FirstAsync()).Id);
    }

    private Task<Guid> RoleAsync(bool superAdmin) =>
        WithDbAsync(async db =>
        {
            var role = new Role { Id = Guid.CreateVersion7(), Name = $"tok-{Guid.NewGuid():N}", IsSuperAdmin = superAdmin };
            await db.Insertable(role).ExecuteCommandAsync();
            return role.Id;
        });

    private async Task<Guid> UserAsync(long generation = 0, params Guid[] roles)
    {
        var id = Guid.CreateVersion7();
        await WithDbAsync(async db =>
        {
            var hasher = factory.Services.GetRequiredService<IPasswordHasher>();
            await db.Insertable(new User
            {
                Id = id, Email = $"tok-{id:N}@struo.test", Password = hasher.Hash(Password), IsActive = true,
                SessionGeneration = generation,
            }).ExecuteCommandAsync();
            foreach (var role in roles)
                await db.Insertable(new UserRole { Id = Guid.CreateVersion7(), UserId = id, RoleId = role }).ExecuteCommandAsync();
            return 0;
        });
        return id;
    }

    private Task<User> RowAsync(Guid id) =>
        WithDbAsync(db => db.Queryable<User>().Where(u => u.Id == id).FirstAsync());

    private Task<Guid> MembershipRowAsync(Guid userId, Guid roleId) =>
        WithDbAsync(async db => (await db.Queryable<UserRole>()
            .Where(ur => ur.UserId == userId && ur.RoleId == roleId).FirstAsync()).Id);

    private async Task<HttpClient> IssueBearerAsync(HttpClient admin, Guid userId)
    {
        var gen = await admin.PostAsync($"/api/users/{userId}/access-token", null);
        gen.StatusCode.Should().Be(HttpStatusCode.OK, await gen.Content.ReadAsStringAsync());
        var token = JsonDocument.Parse(await gen.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("token").GetString()!;
        var bearer = factory.CreateClient();
        bearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await bearer.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK, "the token works when issued");
        return bearer;
    }

    private static async Task<HttpStatusCode> MeAsync(HttpClient bearer) => (await bearer.GetAsync("/api/auth/me")).StatusCode;

    private static async Task<JsonElement> TokenInfoAsync(HttpClient admin, Guid userId)
    {
        var res = await admin.GetAsync($"/api/users/{userId}/access-token");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
    }

    private static async Task AssertNoTokenAsync(HttpClient admin, Guid userId)
    {
        var info = await TokenInfoAsync(admin, userId);
        info.GetProperty("hasToken").GetBoolean().Should().BeFalse();
        info.GetProperty("createdAt").ValueKind.Should().Be(JsonValueKind.Null);
        info.GetProperty("lastUsedAt").ValueKind.Should().Be(JsonValueKind.Null);
    }

    public static TheoryData<string> Promotions => ["user", "userRoleCreate", "userRoleMoveRole", "userRoleMoveUser"];

    private async Task<HttpResponseMessage> PromoteAsync(HttpClient admin, string path, Guid userId, Guid superRole)
    {
        switch (path)
        {
            case "user":
                return await admin.PutAsJsonAsync($"/api/items/user/{userId}", new { roles = new[] { superRole } });
            case "userRoleCreate":
                return await admin.PostAsJsonAsync("/api/items/userRole", new { userId, roleId = superRole });
            case "userRoleMoveRole":
                var plain = await RoleAsync(superAdmin: false);
                await WithDbAsync(db => db.Insertable(new UserRole { Id = Guid.CreateVersion7(), UserId = userId, RoleId = plain })
                    .ExecuteCommandAsync());
                var row = await MembershipRowAsync(userId, plain);
                return await admin.PutAsJsonAsync($"/api/items/userRole/{row}", new { roleId = superRole });
            default:
                var holder = await UserAsync(0, superRole);
                var holderRow = await MembershipRowAsync(holder, superRole);
                return await admin.PutAsJsonAsync($"/api/items/userRole/{holderRow}", new { userId });
        }
    }

    [Theory, MemberData(nameof(Promotions))]
    public async Task A_promotion_clears_the_users_access_token(string path)
    {
        var superRole = await SuperRoleAsync();
        var id = await UserAsync();
        var admin = await factory.CreateAuthenticatedClientAsync();
        var bearer = await IssueBearerAsync(admin, id);

        (await PromoteAsync(admin, path, id, superRole)).IsSuccessStatusCode.Should().BeTrue();

        (await MeAsync(bearer)).Should().Be(HttpStatusCode.Unauthorized);
        await AssertNoTokenAsync(admin, id);
        var row = await RowAsync(id);
        row.AccessToken.Should().BeNull();
        row.AccessTokenCreatedAt.Should().BeNull();
        row.AccessTokenLastUsedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_token_issued_after_the_promotion_works()
    {
        var superRole = await SuperRoleAsync();
        var id = await UserAsync();
        var admin = await factory.CreateAuthenticatedClientAsync();
        var old = await IssueBearerAsync(admin, id);
        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = superRole })).EnsureSuccessStatusCode();
        (await MeAsync(old)).Should().Be(HttpStatusCode.Unauthorized);

        var fresh = await IssueBearerAsync(admin, id);

        (await MeAsync(fresh)).Should().Be(HttpStatusCode.OK);
        (await TokenInfoAsync(admin, id)).GetProperty("hasToken").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task A_user_who_already_is_a_super_admin_keeps_the_token()
    {
        var superRole = await SuperRoleAsync();
        var otherSuper = await RoleAsync(superAdmin: true);
        var id = await UserAsync(0, superRole);
        var admin = await factory.CreateAuthenticatedClientAsync();
        var bearer = await IssueBearerAsync(admin, id);

        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = otherSuper })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { name = "renamed" })).EnsureSuccessStatusCode();

        (await MeAsync(bearer)).Should().Be(HttpStatusCode.OK);
        (await RowAsync(id)).SessionGeneration.Should().Be(0);
    }

    [Fact]
    public async Task A_membership_in_an_ordinary_role_keeps_the_token()
    {
        var plain = await RoleAsync(superAdmin: false);
        var id = await UserAsync();
        var admin = await factory.CreateAuthenticatedClientAsync();
        var bearer = await IssueBearerAsync(admin, id);

        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = plain })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { plain } })).EnsureSuccessStatusCode();

        (await MeAsync(bearer)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Promote_demote_promote_moves_the_generation_by_one_each_time_and_clears_the_token_only_on_promotion()
    {
        var superRole = await SuperRoleAsync();
        var id = await UserAsync(generation: 5);
        var admin = await factory.CreateAuthenticatedClientAsync();
        await IssueBearerAsync(admin, id);

        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = superRole })).EnsureSuccessStatusCode();
        (await RowAsync(id)).SessionGeneration.Should().Be(6);

        var bearer = await IssueBearerAsync(admin, id);
        var rowId = await MembershipRowAsync(id, superRole);
        (await admin.DeleteAsync($"/api/items/userRole/{rowId}?purge=true")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await MeAsync(bearer)).Should().Be(HttpStatusCode.OK, "a demotion keeps the token");
        (await RowAsync(id)).SessionGeneration.Should().Be(6);

        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = superRole })).EnsureSuccessStatusCode();

        (await RowAsync(id)).SessionGeneration.Should().Be(7);
        (await MeAsync(bearer)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_promotion_whose_write_rolls_back_leaves_the_token_in_place()
    {
        var superRole = await SuperRoleAsync();
        var id = await UserAsync();
        var admin = await factory.CreateAuthenticatedClientAsync();
        var bearer = await IssueBearerAsync(admin, id);
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddScoped<IItemWriteInterceptor, FailAfterCoreInterceptor>()));
        var failing = await LoginAdminAsync(host);

        var resp = await failing.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { superRole } });

        resp.IsSuccessStatusCode.Should().BeFalse();
        (await MeAsync(bearer)).Should().Be(HttpStatusCode.OK);
        (await RowAsync(id)).SessionGeneration.Should().Be(0);
    }

    private async Task<HttpClient> LoginAdminAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host)
    {
        await factory.EnsureAdminSeededAsync();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(Struo.Api.Auth.CsrfProtectionMiddleware.HeaderName, "1");
        (await client.PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword })).EnsureSuccessStatusCode();
        return client;
    }

    // ------------------------------------------------------------ the store

    [Fact]
    public async Task InvalidateAsync_moves_the_generation_and_nulls_the_token_columns_and_touches_nothing_else()
    {
        var id = await UserAsync(generation: 4);
        var stamp = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        await WithDbAsync(db => db.Updateable<User>()
            .SetColumns(u => new User
            {
                AccessToken = "HASH", AccessTokenCreatedAt = stamp, AccessTokenLastUsedAt = stamp, Name = "keep", Version = 9,
            })
            .Where(u => u.Id == id).ExecuteCommandAsync());
        var before = await RowAsync(id);

        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ISuperAdminPromotionSessions>().InvalidateAsync([id]);

        var after = await RowAsync(id);
        after.SessionGeneration.Should().Be(5);
        after.AccessToken.Should().BeNull();
        after.AccessTokenCreatedAt.Should().BeNull();
        after.AccessTokenLastUsedAt.Should().BeNull();
        after.Version.Should().Be(before.Version).And.Be(9);
        after.Name.Should().Be("keep");
        after.Email.Should().Be(before.Email);
        after.Password.Should().Be(before.Password);
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        after.IsActive.Should().Be(before.IsActive);
    }

    // ------------------------------------------------------------ the item repository

    [Fact]
    public async Task An_item_update_of_a_copy_read_before_the_token_was_cleared_does_not_write_the_token_back()
    {
        var id = await UserAsync();
        var admin = await factory.CreateAuthenticatedClientAsync();
        var bearer = await IssueBearerAsync(admin, id);

        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IItemRepository>();
        var stale = (User)(await repository.GetByIdAsync("user", id.ToString()))!;
        stale.AccessToken.Should().NotBeNull();
        await scope.ServiceProvider.GetRequiredService<ISuperAdminPromotionSessions>().InvalidateAsync([id]);
        stale.Name = "stale writer";
        await repository.UpdateAsync("user", id.ToString(), stale);

        (await MeAsync(bearer)).Should().Be(HttpStatusCode.Unauthorized);
        await AssertNoTokenAsync(admin, id);
        (await RowAsync(id)).Name.Should().Be("stale writer");
    }

    [Fact]
    public async Task An_item_update_does_not_touch_the_token_columns()
    {
        var id = await UserAsync();
        var admin = await factory.CreateAuthenticatedClientAsync();
        var bearer = await IssueBearerAsync(admin, id);
        var before = await RowAsync(id);

        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { name = "renamed" })).EnsureSuccessStatusCode();

        (await MeAsync(bearer)).Should().Be(HttpStatusCode.OK);
        (await RowAsync(id)).AccessToken.Should().Be(before.AccessToken);
    }

    [Fact]
    public async Task A_put_body_that_sends_an_access_token_does_not_set_it()
    {
        var id = await UserAsync();
        var admin = await factory.CreateAuthenticatedClientAsync();

        await admin.PutAsJsonAsync($"/api/items/user/{id}", new { accessToken = "FORGED" });

        (await RowAsync(id)).AccessToken.Should().BeNull();
        await AssertNoTokenAsync(admin, id);
    }
}
