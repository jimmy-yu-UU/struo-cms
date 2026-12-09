using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SqlSugar;
using Struo.Api.Auth;
using Struo.Application.Configuration;
using Struo.Application.Query;
using Struo.Application.Security;
using Struo.Infrastructure.Identity;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// The session generation of a user: a counter the cookie ticket carries and every cookie request compares with
// the stored one. A write that makes a user a super-admin increments it inside the write's transaction, so a
// session issued before the promotion ends even when the cleanup that follows the commit fails.
[Collection("ApiIntegration")]
public class SessionGenerationTests(ApiFactory factory)
{
    private const string Password = "gen-pw-123456";

    private sealed class ThrowingRevocationService : IUserSessionRevocationService
    {
        public Task RevokeAllForUserAsync(Guid userId, CancellationToken ct = default) =>
            throw new InvalidOperationException("session index unreachable");
    }

    // Fails the write after the core interceptors have run, inside its transaction.
    private sealed class FailAfterCoreInterceptor : IItemWriteInterceptor
    {
        public bool AppliesTo(string collection) => collection == "user";

        public Task InTransactionAsync(ItemWriteContext context, CancellationToken ct) =>
            context.Operation == ItemWriteOperation.Update
                ? throw new InvalidOperationException("forced rollback")
                : Task.CompletedTask;
    }

    // A login that reports the generation read before a promotion.
    private sealed class StaleGenerationAuthService(IAuthService inner, long generation) : IAuthService
    {
        public async Task<AuthResult> AuthenticateAsync(string email, string password, CancellationToken ct = default) =>
            (await inner.AuthenticateAsync(email, password, ct)) with { SessionGeneration = generation };

        public Task<bool> ConfirmUnchangedAsync(AuthResult result, CancellationToken ct = default) =>
            inner.ConfirmUnchangedAsync(result, ct);
    }

    // Starts a session whose ticket has no generation claim, the way a session issued before the claim existed does.
    private sealed class LegacySessionStartup : IStartupFilter
    {
        public const string Path = "/__test/legacy-session";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (ctx, nextMiddleware) =>
            {
                if (ctx.Request.Path != Path) { await nextMiddleware(); return; }

                var id = Guid.Parse(ctx.Request.Query["id"]!);
                var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], AuthSchemes.Cookie);
                await ctx.SignInAsync(AuthSchemes.Cookie, new ClaimsPrincipal(identity));
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
            });
            next(app);
        };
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
            var role = new Role { Id = Guid.CreateVersion7(), Name = $"gen-{Guid.NewGuid():N}", IsSuperAdmin = superAdmin };
            await db.Insertable(role).ExecuteCommandAsync();
            return role.Id;
        });

    private async Task<(Guid Id, string Email)> UserAsync(long generation = 0, params Guid[] roles)
    {
        var id = Guid.CreateVersion7();
        var email = $"gen-{id:N}@struo.test";
        await WithDbAsync(async db =>
        {
            var hasher = factory.Services.GetRequiredService<IPasswordHasher>();
            await db.Insertable(new User { Id = id, Email = email, Password = hasher.Hash(Password), IsActive = true })
                .ExecuteCommandAsync();
            if (generation != 0)
                await db.Updateable<User>().SetColumns(u => u.SessionGeneration == generation).Where(u => u.Id == id)
                    .ExecuteCommandAsync();
            foreach (var role in roles)
                await db.Insertable(new UserRole { Id = Guid.CreateVersion7(), UserId = id, RoleId = role }).ExecuteCommandAsync();
            return 0;
        });
        return (id, email);
    }

    private Task<long> GenerationAsync(Guid userId) =>
        WithDbAsync(async db => (await db.Queryable<User>().Where(u => u.Id == userId).FirstAsync()).SessionGeneration);

    private Task<Guid> MembershipRowAsync(Guid userId, Guid roleId) =>
        WithDbAsync(async db => (await db.Queryable<UserRole>()
            .Where(ur => ur.UserId == userId && ur.RoleId == roleId).FirstAsync()).Id);

    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> host, string email)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(CsrfProtectionMiddleware.HeaderName, "1");
        (await client.PostAsJsonAsync("/api/auth/login", new { email, password = Password })).EnsureSuccessStatusCode();
        return client;
    }

    private async Task<HttpClient> LoginAdminAsync(WebApplicationFactory<Program> host)
    {
        await factory.EnsureAdminSeededAsync();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(CsrfProtectionMiddleware.HeaderName, "1");
        (await client.PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword })).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<HttpStatusCode> MeAsync(HttpClient client) => (await client.GetAsync("/api/auth/me")).StatusCode;

    // ------------------------------------------------------------ promotion increments the generation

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
                var (holder, _) = await UserAsync(0, superRole);
                var holderRow = await MembershipRowAsync(holder, superRole);
                return await admin.PutAsJsonAsync($"/api/items/userRole/{holderRow}", new { userId });
        }
    }

    [Theory, MemberData(nameof(Promotions))]
    public async Task A_promotion_increments_the_generation_and_ends_a_session_issued_before_it(string path)
    {
        var superRole = await SuperRoleAsync();
        var (id, email) = await UserAsync();
        var user = await LoginAsync(factory.WithWebHostBuilder(_ => { }), email);
        (await MeAsync(user)).Should().Be(HttpStatusCode.OK);
        var admin = await factory.CreateAuthenticatedClientAsync();

        (await PromoteAsync(admin, path, id, superRole)).IsSuccessStatusCode.Should().BeTrue();

        (await GenerationAsync(id)).Should().Be(1);
        (await MeAsync(user)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory, MemberData(nameof(Promotions))]
    public async Task The_old_session_is_refused_and_the_write_reports_success_when_the_revocation_service_throws(string path)
    {
        var superRole = await SuperRoleAsync();
        var (id, email) = await UserAsync();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddScoped<IUserSessionRevocationService, ThrowingRevocationService>()));
        var user = await LoginAsync(host, email);
        var admin = await LoginAdminAsync(host);

        var resp = await PromoteAsync(admin, path, id, superRole);

        resp.IsSuccessStatusCode.Should().BeTrue(await resp.Content.ReadAsStringAsync());
        (await GenerationAsync(id)).Should().Be(1);
        (await MeAsync(user)).Should().Be(HttpStatusCode.Unauthorized);
    }

    private sealed class CapturingLogger : ILogger<SqlSugarSuperAdminPromotionSessions>
    {
        public readonly List<(LogLevel Level, string Message, Exception? Error)> Entries = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries) Entries.Add((logLevel, formatter(state, exception), exception));
        }
    }

    [Fact]
    public async Task A_failing_revocation_after_a_promotion_is_logged_and_the_write_still_succeeds()
    {
        var superRole = await SuperRoleAsync();
        var (id, _) = await UserAsync();
        var capture = new CapturingLogger();
        using var host = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(s =>
            {
                s.AddScoped<IUserSessionRevocationService, ThrowingRevocationService>();
                s.AddSingleton<ILogger<SqlSugarSuperAdminPromotionSessions>>(capture);
            });
        });
        var admin = await LoginAdminAsync(host);

        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { superRole } })).StatusCode
            .Should().Be(HttpStatusCode.OK);

        lock (capture.Entries)
            capture.Entries.Should().Contain(e => e.Level >= LogLevel.Warning && e.Error is InvalidOperationException
                                                  && e.Message.Contains(id.ToString()));
    }

    [Fact]
    public async Task A_ticket_built_from_a_read_before_the_promotion_is_refused()
    {
        var superRole = await SuperRoleAsync();
        var (id, email) = await UserAsync();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddScoped<IAuthService>(sp => new StaleGenerationAuthService(
                ActivatorUtilities.CreateInstance<AuthService>(sp), generation: 0))));
        var admin = await LoginAdminAsync(host);
        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { superRole } })).EnsureSuccessStatusCode();

        // The login finishes after the promotion with the generation it read before it.
        var late = await LoginAsync(host, email);

        (await MeAsync(late)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_promotion_whose_write_rolls_back_leaves_the_generation_alone()
    {
        var superRole = await SuperRoleAsync();
        var (id, _) = await UserAsync();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddScoped<IItemWriteInterceptor, FailAfterCoreInterceptor>()));
        var admin = await LoginAdminAsync(host);

        var resp = await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = new[] { superRole } });

        resp.IsSuccessStatusCode.Should().BeFalse();
        (await GenerationAsync(id)).Should().Be(0);
        (await WithDbAsync(db => db.Queryable<UserRole>().Where(ur => ur.UserId == id).AnyAsync())).Should().BeFalse();
    }

    [Fact]
    public async Task Writes_that_do_not_promote_leave_the_generation_alone()
    {
        var superRole = await SuperRoleAsync();
        var plain = await RoleAsync(superAdmin: false);
        var (id, _) = await UserAsync(0);
        var (already, _) = await UserAsync(0, superRole);
        var admin = await factory.CreateAuthenticatedClientAsync();

        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { name = "renamed", roles = new[] { plain } }))
            .EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = already, roleId = await RoleAsync(true) }))
            .EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/items/user/{id}", new { roles = Array.Empty<Guid>() })).EnsureSuccessStatusCode();

        (await GenerationAsync(id)).Should().Be(0);
        (await GenerationAsync(already)).Should().Be(0);
    }

    [Fact]
    public async Task A_promotion_through_a_userRole_row_does_not_touch_the_users_version_so_the_next_save_works()
    {
        var superRole = await SuperRoleAsync();
        var (id, _) = await UserAsync();
        var admin = await factory.CreateAuthenticatedClientAsync();
        var before = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/user/{id}")).GetProperty("data");
        var version = before.GetProperty("version").GetInt64();

        (await admin.PostAsJsonAsync("/api/items/userRole", new { userId = id, roleId = superRole })).EnsureSuccessStatusCode();
        var saved = await admin.PutAsJsonAsync($"/api/items/user/{id}", new { name = "after promotion", version });

        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        (await GenerationAsync(id)).Should().Be(1);
    }

    [Fact]
    public async Task An_item_update_of_a_copy_read_earlier_does_not_write_the_generation_back()
    {
        var (id, _) = await UserAsync(generation: 5);

        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IItemRepository>();
        var stale = (User)(await repository.GetByIdAsync("user", id.ToString()))!;
        stale.SessionGeneration = 0;
        stale.Name = "stale writer";
        await repository.UpdateAsync("user", id.ToString(), stale);

        (await GenerationAsync(id)).Should().Be(5);
    }

    // ------------------------------------------------------------ the ticket

    [Fact]
    public async Task A_login_after_the_generation_moved_on_carries_the_stored_generation()
    {
        var (_, email) = await UserAsync(generation: 3);
        using var host = factory.WithWebHostBuilder(_ => { });

        var client = await LoginAsync(host, email);

        (await MeAsync(client)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_ticket_without_the_claim_counts_as_generation_zero()
    {
        var (zero, _) = await UserAsync(generation: 0);
        var (one, _) = await UserAsync(generation: 1);
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddTransient<IStartupFilter, LegacySessionStartup>()));

        var legacyZero = host.CreateClient();
        (await legacyZero.GetAsync($"{LegacySessionStartup.Path}?id={zero}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var legacyOne = host.CreateClient();
        (await legacyOne.GetAsync($"{LegacySessionStartup.Path}?id={one}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await MeAsync(legacyZero)).Should().Be(HttpStatusCode.OK);
        (await MeAsync(legacyOne)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_external_login_ticket_carries_the_generation_of_the_result()
    {
        var id = Guid.CreateVersion7();
        var services = new ServiceCollection()
            .AddSingleton<IExternalLoginService>(new FixedExternalLogin(id, 7))
            .AddSingleton(Microsoft.Extensions.Options.Options.Create(new OidcOptions { Providers = { ["acme"] = new OidcProviderOptions { Enabled = true } } }))
            .AddSingleton(factory.Services.GetRequiredService<SessionRotation>())
            .BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };

        var principal = (await OidcWiring.ResolveLocalPrincipalAsync(ctx, new ClaimsPrincipal(new ClaimsIdentity()), "acme")).Principal;

        SessionGenerationClaim.Read(principal!).Should().Be(7);
    }

    private sealed class FixedExternalLogin(Guid userId, long generation) : IExternalLoginService
    {
        public Task<ExternalLoginResult> ResolveOrProvisionAsync(
            ExternalIdentity identity, ExternalLoginPolicy policy, CancellationToken ct = default) =>
            Task.FromResult(ExternalLoginResult.Ok(userId, false, generation));
    }

    // ------------------------------------------------------------ nothing extra per request, nothing exposed

    private sealed class CountingCredentialStore(IUserCredentialStore inner) : IUserCredentialStore
    {
        public int Calls;

        public Task<UserCredential?> FindByEmailAsync(string email, CancellationToken ct = default) { Calls++; return inner.FindByEmailAsync(email, ct); }
        public Task<UserCredential?> FindByAccessTokenAsync(string tokenHash, CancellationToken ct = default) { Calls++; return inner.FindByAccessTokenAsync(tokenHash, ct); }
        public Task<UserCredential?> FindByIdAsync(Guid id, CancellationToken ct = default) { Calls++; return inner.FindByIdAsync(id, ct); }
        public Task TouchAccessTokenLastUsedAsync(Guid userId, DateTime nowUtc, CancellationToken ct = default) { Calls++; return inner.TouchAccessTokenLastUsedAsync(userId, nowUtc, ct); }
    }

    [Fact]
    public async Task Validating_a_cookie_request_reads_the_user_once()
    {
        var (_, email) = await UserAsync();
        var counting = new List<CountingCredentialStore>();
        using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddScoped<SqlSugarUserCredentialStore>();
            s.AddScoped<IUserCredentialStore>(sp =>
            {
                var store = new CountingCredentialStore(sp.GetRequiredService<SqlSugarUserCredentialStore>());
                lock (counting) counting.Add(store);
                return store;
            });
        }));
        var client = await LoginAsync(host, email);
        lock (counting) counting.Clear();

        (await MeAsync(client)).Should().Be(HttpStatusCode.OK);

        lock (counting) counting.Sum(c => c.Calls).Should().Be(1);
    }

    private static readonly string[] HiddenQueries =
    [
        "/api/items/user?fields=sessionGeneration",
        "/api/items/user?filter[sessionGeneration][_eq]=0",
        "/api/items/user?sort=sessionGeneration",
        "/api/items/user?aggregate[max]=sessionGeneration",
    ];

    [Fact]
    public async Task The_generation_is_in_no_read_surface()
    {
        var (id, _) = await UserAsync(generation: 4);
        var admin = await factory.CreateAuthenticatedClientAsync();

        var item = await admin.GetStringAsync($"/api/items/user/{id}");
        var list = await admin.GetStringAsync("/api/items/user?limit=50");
        var schema = await admin.GetStringAsync("/api/schema/user");

        foreach (var text in new[] { item, list, schema })
            text.Should().NotContainEquivalentOf("sessionGeneration");
        foreach (var url in HiddenQueries)
            (await admin.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.BadRequest, url);
    }

    [Fact]
    public async Task The_generation_is_in_no_graphql_type_or_input()
    {
        var admin = await factory.CreateAuthenticatedClientAsync();

        var resp = await admin.PostAsJsonAsync("/graphql", new
        {
            query = "{ __schema { types { name fields { name } inputFields { name } } } }",
        });

        (await resp.Content.ReadAsStringAsync()).Should().NotContainEquivalentOf("sessionGeneration");
    }

    [Fact]
    public async Task A_body_that_names_the_generation_does_not_change_it()
    {
        var (id, _) = await UserAsync(generation: 2);
        var admin = await factory.CreateAuthenticatedClientAsync();

        var resp = await admin.PutAsJsonAsync($"/api/items/user/{id}", new { name = "x", sessionGeneration = 99 });

        (await resp.Content.ReadAsStringAsync()).Should().NotContainEquivalentOf("\"sessionGeneration\":99");
        (await GenerationAsync(id)).Should().Be(2);
    }
}
