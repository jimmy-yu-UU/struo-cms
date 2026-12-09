using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Struo.Application.Security;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Identity;

/// <summary>
/// An email that holds U+0000 is a wrong credential, never a database query: PostgreSQL refuses the character
/// in a parameter (SQLSTATE 22021), and a 500 there would tell a caller which input is special.
/// </summary>
public sealed class NulCharacterLoginTests
{
    private const string Nul = "a\u0000b@struo.test";

    private sealed class ThrowingStore : IUserCredentialStore
    {
        public Task<UserCredential?> FindByEmailAsync(string email, CancellationToken ct = default) =>
            throw new InvalidOperationException("The store must not be asked.");
        public Task<UserCredential?> FindByAccessTokenAsync(string tokenHash, CancellationToken ct = default) =>
            throw new InvalidOperationException("The store must not be asked.");
        public Task<UserCredential?> FindByIdAsync(Guid id, CancellationToken ct = default) =>
            throw new InvalidOperationException("The store must not be asked.");
        public Task TouchAccessTokenLastUsedAsync(Guid userId, DateTime nowUtc, CancellationToken ct = default) =>
            throw new InvalidOperationException("The store must not be asked.");
    }

    private sealed class CountingHasher : IPasswordHasher
    {
        public int Verifications;
        public string Hash(string password) => "enc:" + password;
        public bool Verify(string encoded, string password)
        {
            Verifications++;
            return false;
        }
    }

    [Fact]
    public async Task The_service_fails_the_login_without_asking_the_store_and_still_spends_the_verify_cost()
    {
        var hasher = new CountingHasher();
        var service = new AuthService(new ThrowingStore(), hasher);

        var result = await service.AuthenticateAsync(Nul, "pw");

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(AuthFailure.InvalidCredentials);
        hasher.Verifications.Should().Be(1);
    }
}

[Collection("ApiIntegration")]
public sealed class NulCharacterLoginApiTests(ApiFactory factory)
{
    private const string Nul = "a\u0000b@struo.test";

    private static async Task<(HttpStatusCode Status, string Shape)> LoginAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "not-the-password" });
        var text = await response.Content.ReadAsStringAsync();
        text.Should().NotContain("\\u0000").And.NotContain("\u0000");
        var root = JsonDocument.Parse(text).RootElement;
        var error = root.GetProperty("error");
        return (response.StatusCode, $"{error.GetProperty("code").GetString()}|{error.GetProperty("message").GetString()}");
    }

    [Fact]
    public async Task A_nul_in_the_email_answers_like_an_unknown_email()
    {
        var client = factory.CreateClient();

        var unknown = await LoginAsync(client, $"nobody-{Guid.NewGuid():N}@struo.test");
        var nul = await LoginAsync(client, Nul);

        nul.Status.Should().Be(HttpStatusCode.Unauthorized);
        nul.Should().Be(unknown);
    }

    // The attempt is reserved before the credential check, exactly as for an unknown email, so the account
    // lock counts it and is never reset by a success.
    [Fact]
    public async Task A_nul_in_the_email_counts_toward_the_account_lock_like_an_unknown_email()
    {
        using var host = factory.WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:LoginAccount:Enabled"] = "true",
                ["RateLimiting:LoginAccount:PermitLimit"] = "2",
                ["RateLimiting:LoginAccount:WindowSeconds"] = "300",
                ["RateLimiting:Login:Enabled"] = "false",
            })));
        var client = host.CreateClient();
        var email = $"a\u0000{Guid.NewGuid():N}@struo.test";

        (await LoginAsync(client, email)).Status.Should().Be(HttpStatusCode.Unauthorized);
        (await LoginAsync(client, email)).Status.Should().Be(HttpStatusCode.Unauthorized);

        var blocked = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "x" });
        blocked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }
}
