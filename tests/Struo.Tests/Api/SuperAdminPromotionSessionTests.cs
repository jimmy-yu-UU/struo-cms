using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Struo.Api.Auth;
using Struo.Application.Security;
using Struo.Infrastructure.Identity;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// A write that makes a user a member of a super-admin role they did not belong to ends that user's sessions
// once it is committed; a user who already belonged keeps theirs, and removing a membership revokes nothing.
[Collection("ApiIntegration")]
public class SuperAdminPromotionSessionTests(ApiFactory factory)
{
    private const string Password = "promo-pw-123456";

    private sealed class CountingRevocationService : IUserSessionRevocationService
    {
        public readonly List<Guid> Revoked = [];

        public Task RevokeAllForUserAsync(Guid userId, CancellationToken ct = default)
        {
            lock (Revoked) Revoked.Add(userId);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingRevocationService : IUserSessionRevocationService
    {
        public Task RevokeAllForUserAsync(Guid userId, CancellationToken ct = default) =>
            throw new InvalidOperationException("session index unreachable");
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
            var role = new Role { Id = Guid.CreateVersion7(), Name = $"promo-{Guid.NewGuid():N}", IsSuperAdmin = superAdmin };
            await db.Insertable(role).ExecuteCommandAsync();
            return role.Id;
        });

    private async Task<(Guid Id, string Email)> UserAsync(params Guid[] roles)
    {
        var id = Guid.CreateVersion7();
        var email = $"promo-{id:N}@struo.test";
        await WithDbAsync(async db =>
        {
            var hasher = factory.Services.GetRequiredService<IPasswordHasher>();
            await db.Insertable(new User { Id = id, Email = email, Password = hasher.Hash(Password), IsActive = true })
                .ExecuteCommandAsync();
            foreach (var role in roles)
                await db.Insertable(new UserRole { Id = Guid.CreateVersion7(), UserId = id, RoleId = role }).ExecuteCommandAsync();
            return 0;
        });
        return (id, email);
    }

    private Task<Guid> MembershipRowAsync(Guid userId, Guid roleId) =>
        WithDbAsync(async db => (await db.Queryable<UserRole>()
            .Where(ur => ur.UserId == userId && ur.RoleId == roleId).FirstAsync()).Id);

    private async Task<HttpClient> AdminOnAsync(WebApplicationFactory<Program> host)
    {
        await factory.EnsureAdminSeededAsync();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(CsrfProtectionMiddleware.HeaderName, "1");
        (await client.PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword })).EnsureSuccessStatusCode();
        return client;
    }

    private (WebApplicationFactory<Program> Host, CountingRevocationService Counting) CountingHost()
    {
        var counting = new CountingRevocationService();
        var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddSingleton<IUserSessionRevocationService>(counting)));
        return (host, counting);
    }

    // ------------------------------------------------------------ user item write (`roles`)

    [Fact]
    public async Task A_user_write_that_adds_a_super_admin_role_revokes_that_users_sessions()
    {
        var superRole = await SuperRoleAsync();
        var (id, _) = await UserAsync();
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { superRole } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        counting.Revoked.Should().Equal(id);
    }

    [Fact]
    public async Task A_user_write_that_adds_a_role_that_is_not_super_admin_revokes_nothing()
    {
        var (id, _) = await UserAsync();
        var plain = await RoleAsync(superAdmin: false);
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { plain } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        counting.Revoked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_user_write_for_a_user_who_already_is_a_super_admin_revokes_nothing()
    {
        var superRole = await SuperRoleAsync();
        var otherSuper = await RoleAsync(superAdmin: true);
        var (id, _) = await UserAsync(superRole);
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { superRole, otherSuper } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        counting.Revoked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_user_write_that_removes_a_super_admin_role_revokes_nothing()
    {
        var superRole = await SuperRoleAsync();
        var (id, _) = await UserAsync(superRole);
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = Array.Empty<Guid>() }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        counting.Revoked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_user_write_that_leaves_roles_alone_revokes_nothing()
    {
        var (id, _) = await UserAsync();
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { name = "renamed" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        counting.Revoked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_failing_revocation_after_a_promotion_is_a_distinct_error_and_the_promotion_stays()
    {
        var superRole = await SuperRoleAsync();
        var (id, _) = await UserAsync();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddScoped<IUserSessionRevocationService, ThrowingRevocationService>()));
        var admin = await AdminOnAsync(host);

        var resp = await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { superRole } });

        resp.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await resp.Content.ReadAsStringAsync();
        JsonDocument.Parse(body).RootElement.GetProperty("error").GetProperty("code").GetString()
            .Should().Be("SESSION_REVOCATION_FAILED");
        body.Should().NotContain("session index unreachable").And.Contain("committed");
        (await WithDbAsync(db => db.Queryable<UserRole>().Where(ur => ur.UserId == id && ur.RoleId == superRole).AnyAsync()))
            .Should().BeTrue("the change is committed");
    }

    // ------------------------------------------------------------ userRole junction

    [Fact]
    public async Task A_membership_created_in_a_super_admin_role_revokes_that_users_sessions()
    {
        var superRole = await SuperRoleAsync();
        var (id, _) = await UserAsync();
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = superRole }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        counting.Revoked.Should().Equal(id);
    }

    [Fact]
    public async Task A_membership_created_in_a_role_that_is_not_super_admin_revokes_nothing()
    {
        var plain = await RoleAsync(superAdmin: false);
        var (id, _) = await UserAsync();
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = plain }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        counting.Revoked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_membership_created_for_a_user_who_already_is_a_super_admin_revokes_nothing()
    {
        var superRole = await SuperRoleAsync();
        var otherSuper = await RoleAsync(superAdmin: true);
        var (id, _) = await UserAsync(superRole);
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = otherSuper }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        counting.Revoked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_membership_moved_into_a_super_admin_role_revokes_that_users_sessions()
    {
        var superRole = await SuperRoleAsync();
        var plain = await RoleAsync(superAdmin: false);
        var (id, _) = await UserAsync(plain);
        var rowId = await MembershipRowAsync(id, plain);
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PutAsJsonAsync($"/api/items/userRole/{rowId}", new { roleId = superRole }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        counting.Revoked.Should().Equal(id);
    }

    [Fact]
    public async Task A_super_admin_membership_moved_to_another_user_revokes_that_users_sessions()
    {
        var superRole = await SuperRoleAsync();
        var (holder, _) = await UserAsync(superRole);
        var (receiver, _) = await UserAsync();
        var rowId = await MembershipRowAsync(holder, superRole);
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.PutAsJsonAsync($"/api/items/userRole/{rowId}", new { userId = receiver }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        counting.Revoked.Should().Equal(receiver);
    }

    [Fact]
    public async Task A_membership_removed_from_a_super_admin_role_revokes_nothing()
    {
        var superRole = await SuperRoleAsync();
        var (id, _) = await UserAsync(superRole);
        var rowId = await MembershipRowAsync(id, superRole);
        var (host, counting) = CountingHost();
        using var _ = host;
        var admin = await AdminOnAsync(host);

        (await admin.DeleteAsync($"/api/items/userRole/{rowId}?purge=true"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        counting.Revoked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_failing_revocation_after_a_membership_is_created_is_a_distinct_error_and_the_row_stays()
    {
        var superRole = await SuperRoleAsync();
        var (id, _) = await UserAsync();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddScoped<IUserSessionRevocationService, ThrowingRevocationService>()));
        var admin = await AdminOnAsync(host);

        var resp = await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = superRole });

        resp.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetProperty("code")
            .GetString().Should().Be("SESSION_REVOCATION_FAILED");
        (await WithDbAsync(db => db.Queryable<UserRole>().Where(ur => ur.UserId == id && ur.RoleId == superRole).AnyAsync()))
            .Should().BeTrue("the change is committed");
    }

    // ------------------------------------------------------------ the session itself

    [Fact]
    public async Task A_cookie_issued_before_the_user_became_a_super_admin_no_longer_works()
    {
        var superRole = await SuperRoleAsync();
        var (id, email) = await UserAsync();
        var user = factory.CreateClient();
        user.DefaultRequestHeaders.Add(CsrfProtectionMiddleware.HeaderName, "1");
        (await user.PostAsJsonAsync("/api/auth/login", new { email, password = Password })).EnsureSuccessStatusCode();
        (await user.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var admin = await factory.CreateAuthenticatedClientAsync();

        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { superRole } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await user.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
