using AwesomeAssertions;
using Struo.Application.Security;
using Xunit;

namespace Struo.Tests.Identity;

/// <summary>
/// A provider claim that holds U+0000 is refused with the existing external-login outcome before the user store
/// is asked: PostgreSQL refuses the character in a parameter (SQLSTATE 22021).
/// </summary>
public sealed class ExternalLoginNulCharacterTests
{
    private sealed class ThrowingStore : IExternalUserStore
    {
        public Task<ExternalUserMatch?> FindByEmailAsync(string email, CancellationToken ct = default) =>
            throw new InvalidOperationException("The store must not be asked.");
        public Task<Guid> CreateExternalUserAsync(string email, string? name, CancellationToken ct = default) =>
            throw new InvalidOperationException("The store must not be asked.");
    }

    private static readonly ExternalLoginPolicy Open = new(false, null, []);

    [Theory]
    [InlineData("a\u0000b@corp.com", "Alice")]
    [InlineData("alice@corp.com", "Al\u0000ice")]
    public async Task A_nul_in_the_email_or_name_is_refused_without_asking_the_store(string email, string name)
    {
        var sut = new ExternalLoginService(new ThrowingStore(), SuperAdminDoubles.Guard());

        var result = await sut.ResolveOrProvisionAsync(new ExternalIdentity("https://idp", null, email, null, name), Open);

        result.Succeeded.Should().BeFalse();
        result.Failure.Should().Be(ExternalLoginFailure.NoEmail);
    }
}
