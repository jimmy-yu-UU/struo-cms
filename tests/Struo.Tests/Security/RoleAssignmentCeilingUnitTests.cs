using System.Text.Json;
using AwesomeAssertions;
using Struo.Application.Query;
using Struo.Application.Security;
using Struo.Domain.Metadata.Models;
using Struo.Domain.Query;
using Xunit;

namespace Struo.Tests.Security;

// The role assignment ceiling and the user write hook that applies it, below the HTTP layer: the paths the
// item API cannot reach (a user create, a user revert) are covered here.
public class RoleAssignmentCeilingUnitTests
{
    private static readonly Guid Unheld = Guid.CreateVersion7();
    private static readonly Guid Held = Guid.CreateVersion7();
    private static readonly Guid Plain = Guid.CreateVersion7();

    private sealed class FakeStore(Guid? memberOf = null) : IRolePermissionStore
    {
        private static readonly PermissionRow[] Rows =
        [
            new(Unheld, "fxTag", true, false, false),
            new(Held, "user", true, true, false),
        ];

        public Task<RolePermissionData> LoadForUserAsync(Guid? userId, CancellationToken ct = default) =>
            Task.FromResult(Data(memberOf is { } id ? [id] : []));

        public Task<RolePermissionData> LoadForRolesAsync(IReadOnlyList<Guid> roleIds, CancellationToken ct = default) =>
            Task.FromResult(Data(roleIds));

        private static RolePermissionData Data(IReadOnlyCollection<Guid> ids) =>
            new([.. ids.Select(id => new RoleRow(id, "r", false))], [.. Rows.Where(r => ids.Contains(r.RoleId))]);
    }

    private sealed class NoSuperAdmins : ISuperAdminDirectory
    {
        public Task<IReadOnlySet<Guid>> SuperAdminUserIdsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());

        public Task<IReadOnlySet<string>> SuperAdminEmailsAsync(IReadOnlyCollection<string> emails, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());

        public Task<IReadOnlySet<Guid>> SuperAdminRoleIdsAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());

        public Task<IReadOnlySet<Guid>> PublicRoleIdsAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());

        public bool IsPublicRoleName(string? name) => false;

        public Task LockSuperAdminRolesAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlySet<Guid>> ActiveSuperAdminUserIdsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());
    }

    private sealed class FakePermissionService(bool superAdmin) : IPermissionService
    {
        public bool CanRead(string collection) => true;
        public bool CanWrite(string collection) => true;
        public bool CanDelete(string collection) => true;
        public IReadOnlyCollection<string> ReadableFields(string collection, IEnumerable<string> allFieldNames) => [];
        public bool IsSuperAdmin => superAdmin;
    }

    private sealed class NoRevocation : IUserSessionRevocationService
    {
        public Task RevokeAllForUserAsync(Guid userId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NoPromotionSessions : ISuperAdminPromotionSessions
    {
        public Task InvalidateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default) => Task.CompletedTask;
        public Task CleanUpAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static RoleAssignmentCeiling Ceiling(bool superAdmin, Guid? memberOf = null)
    {
        var current = new CurrentPermissions();
        current.Set(new EffectivePermissions(superAdmin, new Dictionary<string, (bool, bool, bool)>(StringComparer.OrdinalIgnoreCase)
        {
            ["user"] = (true, true, true),
        }));
        return new RoleAssignmentCeiling(new GrantCeiling(current), current, new FakeStore(memberOf));
    }

    private static UserWriteInterceptor Interceptor(RoleAssignmentCeiling ceiling) =>
        new(null!, new NoRevocation(), new SuperAdminGuard(new FakePermissionService(false), new NoSuperAdmins()), ceiling,
            new NoPromotionSessions());

    private static ItemWriteContext Context(ItemWriteOperation operation, Guid? userId, params Guid[] roles)
    {
        var body = JsonSerializer.SerializeToElement(new { roles });
        return new ItemWriteContext(
            operation, new CollectionMetadata { Name = "user", Label = "User", FieldGroups = [], Fields = [] },
            new object(), userId?.ToString(), new HashSet<string>(["roles"], StringComparer.OrdinalIgnoreCase), body);
    }

    [Fact]
    public async Task A_role_holding_an_unheld_flag_is_refused_and_names_the_collection_not_the_role()
    {
        var act = () => Ceiling(false).RequireAsync([Unheld]);

        var thrown = (await act.Should().ThrowAsync<PermissionDeniedException>()).Which;
        thrown.Message.Should().Contain("fxTag").And.StartWith("Only a super-admin can").And.NotContain(Unheld.ToString());
    }

    [Fact]
    public async Task Roles_with_held_flags_or_no_grants_pass_and_a_super_admin_passes_anything()
    {
        var member = () => Ceiling(false).RequireAsync([Held, Plain]);
        var superAdmin = () => Ceiling(true).RequireAsync([Unheld]);

        await member.Should().NotThrowAsync();
        await superAdmin.Should().NotThrowAsync();
    }

    [Fact]
    public async Task A_role_the_user_already_belongs_to_is_not_checked_again()
    {
        var act = () => Ceiling(false, memberOf: Unheld).RequireNewAsync(Guid.CreateVersion7(), [Unheld, Plain]);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task A_new_user_gains_every_requested_role()
    {
        var act = () => Ceiling(false, memberOf: Unheld).RequireNewAsync(null, [Unheld]);

        await act.Should().ThrowAsync<PermissionDeniedException>();
    }

    [Theory]
    [InlineData(ItemWriteOperation.Create)]
    [InlineData(ItemWriteOperation.Revert)]
    public async Task The_user_write_hook_refuses_an_unheld_role_on_a_create_and_on_a_revert(ItemWriteOperation operation)
    {
        var interceptor = Interceptor(Ceiling(false));
        var userId = operation == ItemWriteOperation.Create ? (Guid?)null : Guid.CreateVersion7();

        var act = () => interceptor.BeforeWriteAsync(Context(operation, userId, Unheld), default);

        await act.Should().ThrowAsync<PermissionDeniedException>().WithMessage("*fxTag*");
    }

    [Fact]
    public async Task The_user_write_hook_allows_a_revert_that_keeps_the_roles_the_user_has()
    {
        var userId = Guid.CreateVersion7();
        var interceptor = Interceptor(Ceiling(false, memberOf: Unheld));

        var act = () => interceptor.BeforeWriteAsync(Context(ItemWriteOperation.Revert, userId, Unheld), default);

        await act.Should().NotThrowAsync();
    }
}
