using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Struo.Api.Auth;
using Struo.Api.Http;
using ErrorCodes = Struo.Api.Http.ErrorCodes; // disambiguates from the global `HotChocolate.ErrorCodes` using (GraphQl)
using Struo.Application.Abstractions;
using Struo.Application.Configuration;
using Struo.Application.Metadata;
using Struo.Application.Query;
using Struo.Application.Security;

namespace Struo.Api.Controllers;

public sealed record CreateUserRequest(string Email, string Password, string? Name);
public sealed record ChangePasswordRequest(string NewPassword, string? CurrentPassword);

[ApiController]
[Route("api/users")]
[Authorize(AuthenticationSchemes = AuthSchemes.CookieOrBearer)]
public sealed class UsersController(
    IUserAccountStore accounts, IPasswordHasher hasher, IUserCredentialStore store,
    ICurrentPermissions permissions, ICurrentUserAccessor currentUser,
    IOptions<PasswordPolicyOptions> passwordPolicy, SuperAdminGuard superAdmins,
    IMetadataProvider metadata) : ControllerBase
{
    // The user collection's declared maximum length for a string field, the limit the items API enforces.
    private int? MaxLengthOf(string field) =>
        metadata.GetCollection(UserCollection.Name)?.Fields
            .FirstOrDefault(f => string.Equals(f.Name, field, StringComparison.OrdinalIgnoreCase))?.MaxLength;

    private ObjectResult? CheckLength(string field, string? value) =>
        MaxLengthOf(field) is { } max && value is not null && value.Length > max
            ? ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput,
                $"Field '{field}' exceeds maximum length {max}.")
            : null;

    private ObjectResult? RequireWrite() =>
        permissions.Current.CanWrite(UserCollection.Name)
            ? null
            : ApiResults.Fail(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden,
                "Write permission on the user collection is required.");

    private ObjectResult? RequireRead() =>
        permissions.Current.CanRead(UserCollection.Name)
            ? null
            : ApiResults.Fail(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden,
                "Read permission on the user collection is required.");

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateUserRequest body, CancellationToken ct)
    {
        if (RequireWrite() is { } denied) return denied;
        NulCharacter.RequireNone("email", body.Email);
        NulCharacter.RequireNone("name", body.Name);
        if (string.IsNullOrWhiteSpace(body.Email))
            return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput, "Email is required.");
        if (PasswordPolicy.Validate(body.Password, passwordPolicy.Value) is { } policyError)
            return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput, policyError);
        var email = EmailAddress.Normalize(body.Email);
        if (!FieldFormatRules.IsEmail(email))
            return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput,
                $"Field 'email' {FieldFormatRules.EmailPhrase}.");
        if (CheckLength("email", email) is { } emailTooLong) return emailTooLong;
        if (CheckLength("name", body.Name) is { } nameTooLong) return nameTooLong;
        if (await store.FindByEmailAsync(email, ct) is not null)
            return ApiResults.Fail(StatusCodes.Status409Conflict, ErrorCodes.Conflict, "Email already in use.");

        var id = await accounts.CreateAsync(email, hasher.Hash(body.Password), body.Name, ct);
        return Created($"/api/items/user/{id}", new { id, email, name = body.Name });
    }

    [HttpPut("{id:guid}/password")]
    // Same rationale as the login limiter, one layer in: the self-service branch runs a full Argon2id
    // verify on a caller-supplied value, and being behind authentication puts it outside the login
    // policy entirely. Partitioned per user — see PasswordRateLimitOptions.
    [EnableRateLimiting("password")]
    public async Task<IActionResult> ChangePassword(
        Guid id, [FromBody] ChangePasswordRequest body,
        [FromServices] IUserSessionRevocationService sessionRevocation,
        [FromServices] ILogger<UsersController> logger,
        CancellationToken ct)
    {
        if (PasswordPolicy.Validate(body.NewPassword, passwordPolicy.Value) is { } policyError)
            return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput, policyError);

        var isSelf = currentUser.GetCurrentUserId() is { } me && me == id;
        if (!isSelf)
        {
            // Changing another user needs write on the user collection, and a super-admin account's
            // password is a super-admin's to reset.
            if (RequireWrite() is { } denied) return denied;
            await superAdmins.RequireForUserAsync(id, "reset the password of a super-admin account", ct);
        }
        else
        {
            // Self-service: must prove knowledge of the current password.
            var existing = await store.FindByIdAsync(id, ct);
            if (existing is null) return NotFound();

            // OIDC-provisioned accounts carry an empty hash. Guard BEFORE verifying — handing an
            // empty encoded string to the hasher is unacceptable in either outcome (a throw is a
            // masked 500; a false reads as "wrong current password", which is misleading).
            if (string.IsNullOrWhiteSpace(existing.PasswordEncoded))
                return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.NoLocalPassword,
                    "This account signs in through an external provider and has no local password.");

            if (string.IsNullOrEmpty(body.CurrentPassword) || !hasher.Verify(existing.PasswordEncoded, body.CurrentPassword))
                return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.InvalidCurrentPassword,
                    "Current password is incorrect.");
        }

        var updated = await accounts.SetPasswordAsync(
            id, hasher.Hash(body.NewPassword), currentUser.GetCurrentUserId(), DateTime.UtcNow, ct);
        if (!updated) return NotFound();

        // The password write above already committed — there is nothing left to roll back. Revocation
        // uses CancellationToken.None deliberately: a client that disconnects right after the write
        // must not also cause its now-superseded sessions to go un-revoked. A revocation failure is a
        // real caller-visible signal (SessionRevocationFailedException -> a distinct error code), not
        // silently swallowed as success — the caller (and the SPA/operator) needs to know some of this
        // user's sessions might still be alive.
        try
        {
            await sessionRevocation.RevokeAllForUserAsync(id, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Password change for user {UserId} succeeded, but revoking their existing sessions failed.",
                id);
            throw new SessionRevocationFailedException(
                "Password was changed, but revoking existing sessions failed. Some sessions may still be active.",
                ex);
        }
        return NoContent();
    }

    [HttpPost("{id:guid}/access-token")]
    public async Task<IActionResult> GenerateToken(Guid id, CancellationToken ct)
    {
        if (RequireWrite() is { } denied) return denied;
        await superAdmins.RequireForUserAsync(id, "issue a token for a super-admin account", ct);
        var (token, hash) = AccessTokenHasher.Generate();
        var updated = await accounts.SetAccessTokenAsync(
            id, hash, currentUser.GetCurrentUserId(), DateTime.UtcNow, ct);
        if (!updated) return NotFound();
        return Ok(new { token }); // shown once
    }

    /// <summary>
    /// When the user's token was issued and last used. The last-used time is written at most once a
    /// minute by the bearer handler, so it can trail the latest request. The token hash is never
    /// returned.
    /// </summary>
    [HttpGet("{id:guid}/access-token")]
    public async Task<IActionResult> GetTokenInfo(Guid id, CancellationToken ct)
    {
        if (RequireRead() is { } denied) return denied;
        var info = await accounts.FindAccessTokenInfoAsync(id, ct);
        if (info is null)
            return ApiResults.Fail(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "User not found.");
        return Ok(new { hasToken = info.HasToken, createdAt = info.CreatedAt, lastUsedAt = info.LastUsedAt });
    }

    [HttpDelete("{id:guid}/access-token")]
    public async Task<IActionResult> RevokeToken(Guid id, CancellationToken ct)
    {
        if (RequireWrite() is { } denied) return denied;
        await superAdmins.RequireForUserAsync(id, "revoke the token of a super-admin account", ct);
        var updated = await accounts.ClearAccessTokenAsync(
            id, currentUser.GetCurrentUserId(), DateTime.UtcNow, ct);
        return updated ? NoContent() : NotFound();
    }

    /// <summary>
    /// Read-only preview for the User form. Reuses the exact per-request resolution pair
    /// (IRolePermissionStore + PermissionResolver), so the preview is by construction identical to
    /// real authorization — including the public-role floor for every caller and the super-admin
    /// short-circuit. Projection mirrors AuthController.Me: probe each schema collection.
    /// The stored-role query needs `user` read; the hypothetical <c>?roles=</c> preview needs `user` write.
    /// </summary>
    [HttpGet("{id:guid}/effective-permissions")]
    public async Task<IActionResult> GetEffectivePermissions(
        Guid id,
        [FromServices] IRolePermissionStore rolePermissions,
        [FromServices] SchemaService schema,
        CancellationToken ct)
    {
        var hypothetical = Request.Query.ContainsKey("roles");
        if ((hypothetical ? RequireWrite() : RequireRead()) is { } denied) return denied;
        if (!await accounts.ExistsAsync(id, ct))
            return ApiResults.Fail(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "User not found.");

        RolePermissionData data;
        // Read the raw query directly rather than via a bound `string? roles` parameter: ASP.NET
        // Core's SimpleTypeModelBinder binds an empty query VALUE to null for string parameters,
        // which would make "?roles=" indistinguishable from the param being absent entirely — and
        // the whole point of this endpoint is that those two cases mean different things (absent =
        // stored roles, empty = hypothetical public-floor preview).
        if (!Request.Query.TryGetValue("roles", out var rolesValues))
        {
            data = await rolePermissions.LoadForUserAsync(id, ct);
        }
        else
        {
            var (loaded, error) = await LoadHypotheticalAsync(rolePermissions, rolesValues.ToString(), ct);
            if (error is not null) return error;
            data = loaded!;
        }
        var eff = PermissionResolver.Resolve(data);
        var map = PermissionMap.Build(eff, schema);
        return Ok(new { isSuperAdmin = eff.IsSuperAdmin, permissions = map });
    }

    // Hypothetical preview of an unsaved role selection. Empty -> public floor.
    private static async Task<(RolePermissionData? Data, IActionResult? Error)> LoadHypotheticalAsync(
        IRolePermissionStore rolePermissions, string roles, CancellationToken ct)
    {
        var parts = roles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var ids = new List<Guid>(parts.Length);
        foreach (var p in parts)
        {
            if (!Guid.TryParse(p, out var rid))
                return (null, ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput,
                    $"Malformed role id: {p}"));
            ids.Add(rid);
        }
        var data = await rolePermissions.LoadForRolesAsync(ids, ct);
        // Unknown ids silently shrinking the preview would show grants that don't match the
        // selection — reject instead. Skip when no ids were requested: there is nothing to
        // validate (no id can be "missing" when none was asked for), and the empty request still
        // gets the public floor via LoadForRolesAsync's built-in union.
        if (ids.Count == 0) return (data, null);
        var loaded = data.Roles.Select(r => r.Id).ToHashSet();
        var missing = ids.Where(i => !loaded.Contains(i)).ToList();
        return missing.Count > 0
            ? (null, ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput,
                $"Unknown role ids: {string.Join(", ", missing)}"))
            : (data, null);
    }
}
