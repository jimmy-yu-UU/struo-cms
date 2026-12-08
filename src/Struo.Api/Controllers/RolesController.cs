// src/Struo.Api/Controllers/RolesController.cs
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Struo.Api.Auth;
using Struo.Api.Http;
using ErrorCodes = Struo.Api.Http.ErrorCodes; // disambiguates from HotChocolate.ErrorCodes
using Struo.Application.Metadata;
using Struo.Application.Security;

namespace Struo.Api.Controllers;

/// <summary>Wire DTO for one grant row of the Role permission matrix.</summary>
public sealed record RolePermissionEntry(string Collection, bool CanRead, bool CanWrite, bool CanDelete);

[ApiController]
[Route("api/roles")]
[Authorize(AuthenticationSchemes = AuthSchemes.CookieOrBearer)]
public sealed class RolesController(
    IPermissionGrantStore grants, IMetadataProvider metadata, ICurrentPermissions permissions,
    SuperAdminGuard superAdmins, GrantCeiling grantCeiling) : ControllerBase
{
    private const string RoleNotFound = "Role not found.";

    private ObjectResult? RequireRead() =>
        permissions.Current.CanRead(RbacCollections.Role)
            ? null
            : ApiResults.Fail(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden,
                "Read permission on the role collection is required.");

    private ObjectResult? RequireWrite() =>
        permissions.Current.CanWrite(RbacCollections.Role)
            ? null
            : ApiResults.Fail(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden,
                "Write permission on the role collection is required.");

    [HttpGet("{id:guid}/permissions")]
    public async Task<IActionResult> GetPermissions(Guid id, CancellationToken ct)
    {
        if (RequireRead() is { } denied) return denied;
        if (!await grants.RoleExistsAsync(id, ct))
            return ApiResults.Fail(StatusCodes.Status404NotFound, ErrorCodes.NotFound, RoleNotFound);

        var rows = await grants.ListAsync(id, ct);
        return Ok(rows.Select(ToEntry).OrderBy(e => e.Collection, StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Full-replace of the role's grant set (the matrix always PUTs everything it knows). Rows whose
    /// three flags are all false carry no grant and are treated as absent (never stored) — filtered
    /// here, since "which submitted rows count as grants" is a wire-contract decision rather than a
    /// storage one. How the replacement is applied atomically is
    /// <see cref="IPermissionGrantStore.ReplaceAsync"/>'s concern. The optional <c>version</c> query
    /// parameter must equal the role's current version (409 VERSION_CONFLICT otherwise); the success
    /// envelope's <c>meta.version</c> is the role's new version. A caller who is not a super-admin gets 403
    /// for a flag it turns on without holding it on that collection (<see cref="GrantCeiling"/>).
    /// </summary>
    [HttpPut("{id:guid}/permissions")]
    public async Task<IActionResult> PutPermissions(
        Guid id, [FromBody] List<RolePermissionEntry>? body,
        [FromQuery(Name = "version")] string[]? version, CancellationToken ct)
    {
        if (RequireWrite() is { } denied) return denied;
        if (body is null)
            return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput,
                "Body must be a JSON array of permission entries.");
        if (!await grants.RoleExistsAsync(id, ct))
            return ApiResults.Fail(StatusCodes.Status404NotFound, ErrorCodes.NotFound, RoleNotFound);
        await superAdmins.RequireToChangeRolesAsync([id], grants: true, ct);

        // Duplicates checked on the raw body (an all-false duplicate still signals a client bug).
        var dupes = body.GroupBy(e => e.Collection, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dupes.Count > 0)
            return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput,
                $"Duplicate collection entries: {string.Join(", ", dupes)}.");

        var unknown = body.Where(e => string.IsNullOrWhiteSpace(e.Collection)
                                      || metadata.GetCollection(e.Collection) is null)
            .Select(e => e.Collection).Distinct().ToList();
        if (unknown.Count > 0)
            return ApiResults.Fail(StatusCodes.Status400BadRequest, ErrorCodes.BadUserInput,
                $"Unknown collections: {string.Join(", ", unknown)}.");

        var rows = body
            .Where(e => e.CanRead || e.CanWrite || e.CanDelete)
            .Select(e => new PermissionGrant(
                // Canonicalize casing: the unknown-collection check above guarantees this is non-null.
                metadata.GetCollection(e.Collection)!.Name, e.CanRead, e.CanWrite, e.CanDelete))
            .ToList();

        grantCeiling.Require(await grants.ListAsync(id, ct), rows);

        var expectedVersion = VersionQuery.Parse(version);
        var newVersion = await grants.ReplaceAsync(id, rows, expectedVersion, ct);
        // The role was deleted after the existence check above.
        if (newVersion is null)
            return ApiResults.Fail(StatusCodes.Status404NotFound, ErrorCodes.NotFound, RoleNotFound);

        return Ok(Envelope.Versioned(
            rows.Select(ToEntry).OrderBy(e => e.Collection, StringComparer.Ordinal).ToList(), newVersion.Value));
    }

    private static RolePermissionEntry ToEntry(PermissionGrant g) =>
        new(g.Collection, g.CanRead, g.CanWrite, g.CanDelete);
}
