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

    private static ExternalLoginService WithSuperAdmin(ExternalUserMatch existing) =>
        new(new Store(existing), SuperAdminDoubles.Guard(existing.Id));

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
            new Store(existing), SuperAdminDoubles.Guard());

        (await sut.ResolveOrProvisionAsync(Id(), Policy())).Succeeded.Should().BeTrue();
        (await sut.ResolveOrProvisionAsync(Id(), Policy() with { AllowSuperAdminSignIn = true })).Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task A_provisioned_account_never_asks_the_super_admin_directory()
    {
        var store = new Store(match: null);
        var sut = new ExternalLoginService(store, SuperAdminDoubles.Guard());

        var r = await sut.ResolveOrProvisionAsync(Id(email: "new@corp.com"), Policy());

        r.Succeeded.Should().BeTrue();
        r.Provisioned.Should().BeTrue();
    }

    [Fact]
    public void The_constructor_rejects_a_missing_guard()
    {
        var act = () => new ExternalLoginService(new Store(null), null!);

        act.Should().Throw<ArgumentNullException>();
    }

    // Looks the address up under a script: each lookup returns the next entry (the last repeats), and every
    // create reports a lost race.
    private sealed class RaceStore(params ExternalUserMatch?[] lookups) : IExternalUserStore
    {
        private int _next;
        public Task<ExternalUserMatch?> FindByEmailAsync(string email, CancellationToken ct = default) =>
            Task.FromResult(lookups[Math.Min(_next++, lookups.Length - 1)]);
        public Task<Guid> CreateExternalUserAsync(string email, string? name, CancellationToken ct = default) =>
            throw new InvalidOperationException("unused");
        public Task<Guid?> TryCreateExternalUserAsync(string email, string? name, CancellationToken ct = default) =>
            Task.FromResult<Guid?>(null);
    }

    private static ExternalUserMatch Admin() =>
        new(Guid.CreateVersion7(), IsActive: true, Email: "alice@corp.com");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_super_admin_found_after_the_first_lost_create_race_follows_the_option(bool allow)
    {
        var admin = Admin();
        var sut = new ExternalLoginService(new RaceStore(null, admin), SuperAdminDoubles.Guard(admin.Id));

        var r = await sut.ResolveOrProvisionAsync(Id(), Policy() with { AllowSuperAdminSignIn = allow });

        r.Succeeded.Should().Be(allow);
        if (!allow) r.Failure.Should().Be(ExternalLoginFailure.SuperAdminNotAllowed);
        else r.UserId.Should().Be(admin.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_super_admin_found_after_the_second_lost_create_race_follows_the_option(bool allow)
    {
        var admin = Admin();
        var sut = new ExternalLoginService(new RaceStore(null, null, admin), SuperAdminDoubles.Guard(admin.Id));

        var r = await sut.ResolveOrProvisionAsync(Id(), Policy() with { AllowSuperAdminSignIn = allow });

        r.Succeeded.Should().Be(allow);
        if (!allow) r.Failure.Should().Be(ExternalLoginFailure.SuperAdminNotAllowed);
        else r.UserId.Should().Be(admin.Id);
    }

    [Fact]
    public async Task Each_provider_applies_its_own_option_to_the_same_super_admin()
    {
        var admin = Admin();
        var options = new OidcOptions();
        options.Providers["open"] = new OidcProviderOptions { Enabled = true, AllowSuperAdminSignIn = true };
        options.Providers["closed"] = new OidcProviderOptions { Enabled = true };
        var sut = new ExternalLoginService(new Store(admin), SuperAdminDoubles.Guard(admin.Id));

        var open = await sut.ResolveOrProvisionAsync(Id(), options.Providers["open"].ToPolicy());
        var closed = await sut.ResolveOrProvisionAsync(Id(), options.Providers["closed"].ToPolicy());

        open.Succeeded.Should().BeTrue();
        closed.Failure.Should().Be(ExternalLoginFailure.SuperAdminNotAllowed);
    }
}
