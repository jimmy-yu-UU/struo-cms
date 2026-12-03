using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Struo.Application.Security;
using Struo.Infrastructure.Identity;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// A request the rate limiter rejects never pays for permission resolution. The "login" endpoint shares
// one global concurrency partition, so the test holds one login open and drives a second into a 429;
// TestServer reports no client address, which would collapse any per-IP partition.
[Collection("ApiIntegration")]
public class RateLimiterPrecedesPermissionResolutionTests(ApiFactory factory)
{
    private sealed class LoadCounter
    {
        public int Loads;
    }

    private sealed class CountingRolePermissionStore(SqlSugarRolePermissionStore inner, LoadCounter counter)
        : IRolePermissionStore
    {
        public Task<RolePermissionData> LoadForUserAsync(Guid? userId, CancellationToken ct = default)
        {
            Interlocked.Increment(ref counter.Loads);
            return inner.LoadForUserAsync(userId, ct);
        }

        public Task<RolePermissionData> LoadForRolesAsync(IReadOnlyList<Guid> roleIds, CancellationToken ct = default) =>
            inner.LoadForRolesAsync(roleIds, ct);
    }

    private sealed class GatedPasswordHasher : IPasswordHasher, IDisposable
    {
        private readonly Argon2idPasswordHasher _inner = new();
        private readonly ManualResetEventSlim _gate = new(false);
        public int Entered;
        public void Release() => _gate.Set();
        public void Dispose() => _gate.Dispose();
        public string Hash(string password) => _inner.Hash(password);
        public bool Verify(string encoded, string password)
        {
            Interlocked.Increment(ref Entered);
            _gate.Wait(TimeSpan.FromSeconds(30));
            return _inner.Verify(encoded, password);
        }
    }

    [Fact]
    public async Task Rejected_request_does_not_load_role_permissions()
    {
        using var hasher = new GatedPasswordHasher();
        var counter = new LoadCounter();
        using var host = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:Login:Enabled"] = "false",
                ["RateLimiting:LoginConcurrency:Enabled"] = "true",
                ["RateLimiting:LoginConcurrency:PermitLimit"] = "1",
                ["RateLimiting:LoginConcurrency:QueueLimit"] = "0",
            }));
            b.ConfigureServices(s =>
            {
                s.AddSingleton<IPasswordHasher>(hasher);
                s.AddSingleton(counter);
                s.AddScoped<SqlSugarRolePermissionStore>();
                s.AddScoped<IRolePermissionStore, CountingRolePermissionStore>();
            });
        });
        var (email, password, _) = await factory.SeedEditorAsync([], []);

        using var firstClient = host.CreateClient();
        using var secondClient = host.CreateClient();
        var first = Task.Run(() => firstClient.PostAsJsonAsync("/api/auth/login", new { email, password }));
        await WaitUntilAsync(() => hasher.Entered == 1);
        var loadsBeforeRejected = Volatile.Read(ref counter.Loads);
        loadsBeforeRejected.Should().Be(1);

        using var second = await secondClient
            .PostAsJsonAsync("/api/auth/login", new { email, password = "other" });

        second.StatusCode.Should().Be((HttpStatusCode)429);
        Volatile.Read(ref counter.Loads).Should().Be(loadsBeforeRejected);

        hasher.Release();
        using var firstResponse = await first;
        firstResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not reached.");
            await Task.Delay(20);
        }
    }
}
