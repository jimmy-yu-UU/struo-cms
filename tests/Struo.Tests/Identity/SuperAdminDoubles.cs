using Struo.Application.Security;

namespace Struo.Tests.Identity;

/// <summary>A <see cref="SuperAdminGuard"/> over fakes: the given ids are the active super-admins.</summary>
internal static class SuperAdminDoubles
{
    public static SuperAdminGuard Guard(params Guid[] activeSuperAdmins) =>
        new(new StubPermissions(), new StubDirectory(activeSuperAdmins));

    internal sealed class StubPermissions : IPermissionService
    {
        public bool CanRead(string collection) => false;
        public bool CanWrite(string collection) => false;
        public bool CanDelete(string collection) => false;
        public IReadOnlyCollection<string> ReadableFields(string collection, IEnumerable<string> allFieldNames) => [];
    }

    internal sealed class StubDirectory(params Guid[] activeSuperAdmins) : ISuperAdminDirectory
    {
        public Task<IReadOnlySet<Guid>> ActiveSuperAdminUserIdsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(activeSuperAdmins.ToHashSet());
        public Task<IReadOnlySet<Guid>> SuperAdminUserIdsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlySet<string>> SuperAdminEmailsAsync(IReadOnlyCollection<string> emails, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlySet<Guid>> SuperAdminRoleIdsAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlySet<Guid>> PublicRoleIdsAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public bool IsPublicRoleName(string? name) => throw new NotSupportedException();
        public Task LockSuperAdminRolesAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
}
