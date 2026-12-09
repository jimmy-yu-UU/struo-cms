namespace Struo.Application.Security;

/// <summary>Normalized external-IdP identity, after claim extraction (see Api OidcClaimsMapper).</summary>
public sealed record ExternalIdentity(
    string Issuer, string? TenantId, string? Email, bool? EmailVerified, string? Name);

/// <summary>The trust-relevant subset of OIDC config, passed to the login service.</summary>
public sealed record ExternalLoginPolicy(
    bool RequireEmailVerified, string? AllowedTenantId, IReadOnlyList<string> AllowedEmailDomains)
{
    /// <summary>Whether an existing local super-admin account may sign in through this provider.</summary>
    public bool AllowSuperAdminSignIn { get; init; }
}

public enum ExternalLoginFailure { NoEmail, EmailNotVerified, DomainNotAllowed, TenantNotAllowed, Inactive, AccountMismatch, SuperAdminNotAllowed }

/// <summary>The outcome of an external sign-in. <see cref="SessionGeneration"/> is the user's session generation as
/// read when the account was resolved; the session the sign-in writes carries it.</summary>
public sealed record ExternalLoginResult(
    bool Succeeded, Guid? UserId, bool Provisioned, ExternalLoginFailure? Failure, long SessionGeneration = 0)
{
    public static ExternalLoginResult Ok(Guid id, bool provisioned, long sessionGeneration = 0) =>
        new(true, id, provisioned, null, sessionGeneration);
    public static ExternalLoginResult Fail(ExternalLoginFailure failure) => new(false, null, false, failure);

    /// <summary>A refusal of the existing local account <paramref name="userId"/>, which the caller may log.</summary>
    public static ExternalLoginResult Fail(ExternalLoginFailure failure, Guid userId) => new(false, userId, false, failure);
}
