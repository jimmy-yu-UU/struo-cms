using AwesomeAssertions;
using Struo.Application.Security;
using Xunit;

namespace Struo.Tests.Identity;

public class ExternalLoginSuperAdminTests
{
    private static ExternalLoginPolicy Policy() => new(false, null, []);

    private static ExternalIdentity Id(string email = "alice@corp.com") =>
        new("https://idp", null, email, null, "Alice");

    private sealed class Store(ExternalUserMatch? match) : IExternalUserStore
    {
        public Guid CreatedId { get; } = Guid.CreateVersion7();
        public Task<ExternalUserMatch?> FindByEmailAsync(string email, CancellationToken ct = default) => Task.FromResult(match);
        public Task<Guid> CreateExternalUserAsync(string email, string? name, CancellationToken ct = default) => Task.FromResult(CreatedId);
    }

    private sealed class StubPermissions : IPermissionService
    {
        public bool CanRead(string collection) => false;
        public bool CanWrite(string collection) => false;
        public bool CanDelete(string collection) => false;
        public IReadOnlyCollection<string> ReadableFields(string collection, IEnumerable<string> allFieldNames) => [];
    }

    private sealed class StubDirectory(params Guid[] activeSuperAdmins) : ISuperAdminDirectory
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

    private static ExternalLoginService WithSuperAdmin(ExternalUserMatch existing) =>
        new(new Store(existing), new SuperAdminGuard(new StubPermissions(), new StubDirectory(existing.Id)));

    [Fact]
    public async Task An_existing_super_admin_is_refused_by_default()
    {
        var existing = new ExternalUserMatch(Guid.CreateVersion7(), IsActive: true, Email: "alice@corp.com");

        var r = await WithSuperAdmin(existing).ResolveOrProvisionAsync(Id(), Policy());

        r.Succeeded.Should().BeFalse();
        r.Failure.Should().Be(ExternalLoginFailure.SuperAdminNotAllowed);
        r.UserId.Should().Be(existing.Id);
    }

    [Fact]
    public async Task An_existing_super_admin_signs_in_when_the_provider_allows_it()
    {
        var existing = new ExternalUserMatch(Guid.CreateVersion7(), IsActive: true, Email: "alice@corp.com");

        var r = await WithSuperAdmin(existing).ResolveOrProvisionAsync(
            Id(), Policy() with { AllowSuperAdminSignIn = true });

        r.Succeeded.Should().BeTrue();
        r.UserId.Should().Be(existing.Id);
    }

    [Fact]
    public async Task An_existing_non_super_admin_signs_in_whatever_the_option_says()
    {
        var existing = new ExternalUserMatch(Guid.CreateVersion7(), IsActive: true, Email: "alice@corp.com");
        var sut = new ExternalLoginService(
            new Store(existing), new SuperAdminGuard(new StubPermissions(), new StubDirectory()));

        (await sut.ResolveOrProvisionAsync(Id(), Policy())).Succeeded.Should().BeTrue();
        (await sut.ResolveOrProvisionAsync(Id(), Policy() with { AllowSuperAdminSignIn = true })).Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task A_provisioned_account_never_asks_the_super_admin_directory()
    {
        var store = new Store(match: null);
        var sut = new ExternalLoginService(store, new SuperAdminGuard(new StubPermissions(), new StubDirectory()));

        var r = await sut.ResolveOrProvisionAsync(Id(email: "new@corp.com"), Policy());

        r.Succeeded.Should().BeTrue();
        r.Provisioned.Should().BeTrue();
    }
}
