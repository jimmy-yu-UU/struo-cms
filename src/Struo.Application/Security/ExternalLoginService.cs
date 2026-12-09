using Struo.Application.Query;

namespace Struo.Application.Security;

/// <summary>
/// Resolves an external identity to a local user id, JIT-provisioning if none exists. Pure orchestration
/// (no HttpContext). Trust is anchored on the issuer/tenant; <c>email_verified</c> is an
/// opt-in hardening. The store matches an email under the database collation; a match whose own address is a
/// different spelling after normalizing is refused (<see cref="EmailAddress.IsSameAccount"/>).
/// </summary>
public sealed class ExternalLoginService : IExternalLoginService
{
    private readonly IExternalUserStore store;
    private readonly SuperAdminGuard superAdmins;

    public ExternalLoginService(IExternalUserStore store, SuperAdminGuard superAdmins)
    {
        this.store = store;
        this.superAdmins = superAdmins ?? throw new ArgumentNullException(nameof(superAdmins));
    }

    public async Task<ExternalLoginResult> ResolveOrProvisionAsync(
        ExternalIdentity identity, ExternalLoginPolicy policy, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(policy.AllowedTenantId) &&
            !string.Equals(identity.TenantId, policy.AllowedTenantId, StringComparison.OrdinalIgnoreCase))
            return ExternalLoginResult.Fail(ExternalLoginFailure.TenantNotAllowed);

        if (policy.RequireEmailVerified && identity.EmailVerified != true)
            return ExternalLoginResult.Fail(ExternalLoginFailure.EmailNotVerified);

        var email = identity.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            return ExternalLoginResult.Fail(ExternalLoginFailure.NoEmail);

        // The database refuses U+0000 in a parameter; a claim that holds it is refused before any lookup or insert.
        if (NulCharacter.In(email) || NulCharacter.In(identity.Name))
            return ExternalLoginResult.Fail(ExternalLoginFailure.NoEmail);

        if (!IsDomainAllowed(policy, email))
            return ExternalLoginResult.Fail(ExternalLoginFailure.DomainNotAllowed);

        var match = await store.FindByEmailAsync(email, ct);
        if (match is not null)
            return await ResolveExistingAccountAsync(match, email, policy, ct);

        var newId = await store.TryCreateExternalUserAsync(email, identity.Name, ct);
        if (newId is { } created)
            return ExternalLoginResult.Ok(created, provisioned: true);

        // Another request created the user between the lookup and the insert: sign in as that user, under
        // the same rules as for any existing account.
        match = await store.FindByEmailAsync(email, ct);
        if (match is not null)
            return await ResolveExistingAccountAsync(match, email, policy, ct);

        // That user is gone again: create once more. A second lost race with nobody to find is a failure
        // the sign-in endpoint reports as a generic external-login failure.
        if (await store.TryCreateExternalUserAsync(email, identity.Name, ct) is { } retried)
            return ExternalLoginResult.Ok(retried, provisioned: true);
        match = await store.FindByEmailAsync(email, ct)
            ?? throw new InvalidOperationException(
                "Creating the external user reported a duplicate twice, but no user matches the address.");
        return await ResolveExistingAccountAsync(match, email, policy, ct);
    }

    private static bool IsDomainAllowed(ExternalLoginPolicy policy, string email)
    {
        if (policy.AllowedEmailDomains.Count == 0)
            return true;

        // A second '@' would let the text before it pose as the domain, so only a one-'@' address is compared.
        var at = email.IndexOf('@');
        if (at <= 0 || at == email.Length - 1 || email.IndexOf('@', at + 1) >= 0)
            return false;

        var domain = email[(at + 1)..];
        return policy.AllowedEmailDomains.Any(d => string.Equals(d, domain, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<ExternalLoginResult> ResolveExistingAccountAsync(
        ExternalUserMatch match, string email, ExternalLoginPolicy policy, CancellationToken ct)
    {
        // The database matched this address under its collation, but the account's own address is a
        // different spelling: linking would attach the identity to an account the provider did not
        // name, and provisioning would collide with it. The login is refused instead.
        if (!EmailAddress.IsSameAccount(match.Email, email))
            return ExternalLoginResult.Fail(ExternalLoginFailure.AccountMismatch);
        if (!match.IsActive)
            return ExternalLoginResult.Fail(ExternalLoginFailure.Inactive);

        // The account was found by email alone, so a super-admin signs in through a provider only when
        // that provider says so.
        if (!policy.AllowSuperAdminSignIn
            && await superAdmins.IsActiveSuperAdminAsync(match.Id, ct))
            return ExternalLoginResult.Fail(ExternalLoginFailure.SuperAdminNotAllowed, match.Id);

        return ExternalLoginResult.Ok(match.Id, provisioned: false, match.SessionGeneration);
    }
}
