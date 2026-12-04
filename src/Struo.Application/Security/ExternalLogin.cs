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

public sealed record ExternalLoginResult(bool Succeeded, Guid? UserId, bool Provisioned, ExternalLoginFailure? Failure)
{
    public static ExternalLoginResult Ok(Guid id, bool provisioned) => new(true, id, provisioned, null);
    public static ExternalLoginResult Fail(ExternalLoginFailure failure) => new(false, null, false, failure);

    /// <summary>A refusal of the existing local account <paramref name="userId"/>, which the caller may log.</summary>
    public static ExternalLoginResult Fail(ExternalLoginFailure failure, Guid userId) => new(false, userId, false, failure);
}
