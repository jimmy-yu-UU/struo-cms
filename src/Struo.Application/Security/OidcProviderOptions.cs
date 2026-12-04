namespace Struo.Application.Security;

/// <summary>Settings of one OIDC provider, bound from <c>Oidc:Providers:{id}</c>.
/// <c>ClientSecret</c> comes from env / user-secrets, never committed.</summary>
public sealed class OidcProviderOptions
{
    public bool Enabled { get; set; }

    /// <summary>Label of the provider's sign-in button.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Icon token the admin UI maps to a glyph; blank or unknown shows a generic key icon.</summary>
    public string? Icon { get; set; }

    /// <summary>Sort key of the sign-in buttons, ascending; ties fall back to the provider id.
    /// IConfiguration enumerates keys alphabetically, so the file order cannot be relied on.</summary>
    public int Order { get; set; }

    public string? Authority { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>The path the provider redirects back to; blank means <c>/signin-oidc-{id}</c>.</summary>
    public string? CallbackPath { get; set; }

    /// <summary>The scopes applied by <see cref="ApplyCollectionDefaults"/> when none are configured.
    /// Held as a named default rather than a property initializer because ConfigurationBinder APPENDS
    /// bound array elements to a non-empty collection default instead of replacing it, which made
    /// narrowing this list impossible.</summary>
    public static readonly string[] DefaultScopes = ["openid", "email", "profile"];

    public string[] Scopes { get; set; } = [];

    /// <summary>The prompt values an authorize request may carry.</summary>
    public static readonly string[] AllowedPromptValues = ["select_account", "login", "consent", "none"];

    /// <summary>Value of the authorize request's <c>prompt</c> parameter: one or more space-separated
    /// entries of <see cref="AllowedPromptValues"/>. Blank sends no prompt.</summary>
    public string? Prompt { get; set; } = "select_account";

    // An external identity links to a local account by email equality, so these guards pin trust.
    // They default to off, except that an enabled multi-tenant Authority needs a tenant or domain pin
    // (see IsUnpinnedMultiTenant) and an enabled Google Authority needs a domain pin (see IsUnpinnedGoogle). See docs/guide/en/16-authentication.md.
    public bool RequireEmailVerified { get; set; }
    public string? AllowedTenantId { get; set; }
    public string[] AllowedEmailDomains { get; set; } = [];

    /// <summary>Whether an existing local account in a super-admin role may sign in through this provider.
    /// Off by default: the account is matched by email, so anyone who controls that address at the provider
    /// would otherwise become a super-admin.</summary>
    public bool AllowSuperAdminSignIn { get; set; }

    /// <summary>The configured <see cref="CallbackPath"/>, or <c>/signin-oidc-{id}</c> when blank.</summary>
    public string EffectiveCallbackPath(string id) =>
        string.IsNullOrWhiteSpace(CallbackPath) ? $"/signin-oidc-{id}" : CallbackPath;

    /// <summary>The path the provider's sign-out callback is served on: <c>/signout-callback-oidc-{id}</c>.</summary>
    public static string SignedOutCallbackPathFor(string id) => $"/signout-callback-oidc-{id}";

    /// <summary>True when <see cref="Prompt"/> is blank or every space-separated entry is allowed.</summary>
    public bool HasValidPrompt() =>
        string.IsNullOrWhiteSpace(Prompt)
        || Prompt.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(p => AllowedPromptValues.Contains(p, StringComparer.Ordinal));

    // The GUID is the Entra consumers tenant, which accepts any personal Microsoft account.
    private static readonly string[] MultiTenantSegments =
        ["common", "organizations", "consumers", "9188040d-6c67-4c5b-b112-36a304b66dad"];

    /// <summary>True when <see cref="Authority"/> is an Entra multi-tenant endpoint (a path segment of
    /// <c>common</c>, <c>organizations</c>, <c>consumers</c> or the consumers tenant GUID) and neither a tenant nor an email
    /// domain is pinned.</summary>
    public bool IsUnpinnedMultiTenant()
    {
        if (!IsMultiTenantAuthority()) return false;
        var pinned = !string.IsNullOrWhiteSpace(AllowedTenantId) || HasAllowedEmailDomain();
        return !pinned;
    }

    /// <summary>True when <see cref="Authority"/> is an Entra multi-tenant endpoint and the only pin is
    /// <see cref="AllowedEmailDomains"/>, with no <see cref="AllowedTenantId"/>.</summary>
    public bool IsMultiTenantPinnedByDomainOnly() =>
        IsMultiTenantAuthority() && string.IsNullOrWhiteSpace(AllowedTenantId) && HasAllowedEmailDomain();

    private bool IsMultiTenantAuthority() =>
        Uri.TryCreate(Authority, UriKind.Absolute, out var uri)
        && uri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(s => MultiTenantSegments.Contains(s, StringComparer.OrdinalIgnoreCase));

    private const string GoogleAuthorityHost = "accounts.google.com";

    /// <summary>True when <see cref="Authority"/> is Google's (<c>accounts.google.com</c>, any case, with or
    /// without a trailing slash) and no email domain is pinned. Google has no tenant to pin, so
    /// <see cref="AllowedTenantId"/> does not count: without a domain, any Google account could sign in.</summary>
    public bool IsUnpinnedGoogle() =>
        Uri.TryCreate(Authority, UriKind.Absolute, out var uri)
        && string.Equals(uri.Host.TrimEnd('.'), GoogleAuthorityHost, StringComparison.OrdinalIgnoreCase)
        && !HasAllowedEmailDomain();

    /// <summary>True when sign-in requires no verified email and no tenant or email domain is pinned, so an
    /// identity with a matching address is accepted whatever tenant or domain it comes from. A pin is
    /// what the sign-in checks take as one: a non-empty tenant id, a listed domain.</summary>
    public bool AcceptsUnverifiedUnrestrictedIdentities() =>
        !RequireEmailVerified && string.IsNullOrEmpty(AllowedTenantId) && AllowedEmailDomains.Length == 0;

    private bool HasAllowedEmailDomain() => AllowedEmailDomains.Any(d => !string.IsNullOrWhiteSpace(d));

    public ExternalLoginPolicy ToPolicy() =>
        new(RequireEmailVerified, AllowedTenantId, AllowedEmailDomains)
        {
            AllowSuperAdminSignIn = AllowSuperAdminSignIn
        };

    /// <summary>Applies defaults that cannot live in a property initializer without
    /// ConfigurationBinder appending to them. Must run after binding and before the value is
    /// consumed; both of <c>OidcWiring.AddStruoOidc</c>'s binds call this.</summary>
    public void ApplyCollectionDefaults()
    {
        if (Scopes.Length == 0) Scopes = [.. DefaultScopes];
    }
}
