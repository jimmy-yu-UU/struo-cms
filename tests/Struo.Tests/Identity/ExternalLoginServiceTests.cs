using AwesomeAssertions;
using Struo.Application.Security;
using Xunit;

namespace Struo.Tests.Identity;

public class ExternalLoginServiceTests
{
    private static ExternalLoginPolicy Policy(
        bool requireVerified = false, string? tenant = null, string[]? domains = null) =>
        new(requireVerified, tenant, domains ?? []);

    private sealed class FakeStore : IExternalUserStore
    {
        private readonly ExternalUserMatch? _match;
        public FakeStore(ExternalUserMatch? match = null) => _match = match;
        public string? CreatedEmail { get; private set; }
        public Guid CreatedId { get; } = Guid.CreateVersion7();
        public Task<ExternalUserMatch?> FindByEmailAsync(string email, CancellationToken ct = default) => Task.FromResult(_match);
        public Task<Guid> CreateExternalUserAsync(string email, string? name, CancellationToken ct = default)
        { CreatedEmail = email; return Task.FromResult(CreatedId); }
    }

    private static ExternalIdentity Id(
        string? email = "alice@corp.com", bool? verified = null, string? tid = null, string? name = "Alice") =>
        new("https://idp", tid, email, verified, name);

    [Fact]
    public async Task Existing_active_user_resolves_without_provisioning()
    {
        var existing = new ExternalUserMatch(Guid.CreateVersion7(), IsActive: true, Email: "alice@corp.com");
        var sut = new ExternalLoginService(new FakeStore(existing), SuperAdminDoubles.Guard());
        var r = await sut.ResolveOrProvisionAsync(Id(), Policy());
        r.Succeeded.Should().BeTrue();
        r.Provisioned.Should().BeFalse();
        r.UserId.Should().Be(existing.Id);
    }

    [Fact]
    public async Task Missing_user_is_jit_provisioned()
    {
        var store = new FakeStore(match: null);
        var sut = new ExternalLoginService(store, SuperAdminDoubles.Guard());
        var r = await sut.ResolveOrProvisionAsync(Id(email: "new@corp.com"), Policy());
        r.Succeeded.Should().BeTrue();
        r.Provisioned.Should().BeTrue();
        r.UserId.Should().Be(store.CreatedId);
        store.CreatedEmail.Should().Be("new@corp.com");
    }

    [Fact]
    public async Task Existing_inactive_user_is_rejected()
    {
        var sut = new ExternalLoginService(new FakeStore(new ExternalUserMatch(Guid.CreateVersion7(), IsActive: false, Email: "alice@corp.com")), SuperAdminDoubles.Guard());
        var r = await sut.ResolveOrProvisionAsync(Id(), Policy());
        r.Succeeded.Should().BeFalse();
        r.Failure.Should().Be(ExternalLoginFailure.Inactive);
    }

    [Fact]
    public async Task No_email_fails()
    {
        var sut = new ExternalLoginService(new FakeStore(), SuperAdminDoubles.Guard());
        var r = await sut.ResolveOrProvisionAsync(Id(email: null), Policy());
        r.Failure.Should().Be(ExternalLoginFailure.NoEmail);
    }

    [Fact]
    public async Task Require_email_verified_rejects_unverified()
    {
        var sut = new ExternalLoginService(new FakeStore(), SuperAdminDoubles.Guard());
        var r = await sut.ResolveOrProvisionAsync(Id(verified: null), Policy(requireVerified: true));
        r.Failure.Should().Be(ExternalLoginFailure.EmailNotVerified);
    }

    [Fact]
    public async Task Tenant_mismatch_is_rejected()
    {
        var sut = new ExternalLoginService(new FakeStore(), SuperAdminDoubles.Guard());
        var r = await sut.ResolveOrProvisionAsync(Id(tid: "other-tenant"), Policy(tenant: "my-tenant"));
        r.Failure.Should().Be(ExternalLoginFailure.TenantNotAllowed);
    }

    [Fact]
    public async Task Domain_not_allowed_is_rejected()
    {
        var sut = new ExternalLoginService(new FakeStore(), SuperAdminDoubles.Guard());
        var r = await sut.ResolveOrProvisionAsync(Id(email: "bob@evil.com"), Policy(domains: ["corp.com"]));
        r.Failure.Should().Be(ExternalLoginFailure.DomainNotAllowed);
    }

    [Theory]
    [InlineData("a@evil.com@example.com")]
    [InlineData("a@example.com@evil.com")]
    [InlineData("@example.com")]
    [InlineData("a@sub.example.com")]
    [InlineData("a@example.com.")]
    [InlineData("a@")]
    [InlineData("example.com")]
    public async Task Domain_pin_refuses_addresses_whose_whole_domain_is_not_listed(string email)
    {
        var sut = new ExternalLoginService(new FakeStore(), SuperAdminDoubles.Guard());
        var r = await sut.ResolveOrProvisionAsync(Id(email: email), Policy(domains: ["example.com"]));
        r.Failure.Should().Be(ExternalLoginFailure.DomainNotAllowed);
    }

    [Fact]
    public async Task Domain_pin_compares_the_domain_ignoring_case()
    {
        var sut = new ExternalLoginService(new FakeStore(), SuperAdminDoubles.Guard());
        var r = await sut.ResolveOrProvisionAsync(Id(email: "a@EXAMPLE.com"), Policy(domains: ["example.com"]));
        r.Succeeded.Should().BeTrue();
    }

    private sealed class MismatchStore(string storedEmail) : IExternalUserStore
    {
        public int Created { get; private set; }
        public Task<ExternalUserMatch?> FindByEmailAsync(string email, CancellationToken ct = default) =>
            Task.FromResult<ExternalUserMatch?>(new ExternalUserMatch(Guid.CreateVersion7(), true, storedEmail));
        public Task<Guid> CreateExternalUserAsync(string email, string? name, CancellationToken ct = default)
        { Created++; return Task.FromResult(Guid.CreateVersion7()); }
    }

    [Fact]
    public async Task A_found_account_whose_email_differs_after_normalizing_is_refused_without_linking_or_creating()
    {
        var store = new MismatchStore("jos\u00e9@corp.com");
        var sut = new ExternalLoginService(store, SuperAdminDoubles.Guard());

        var r = await sut.ResolveOrProvisionAsync(Id(email: "jose@corp.com"), Policy());

        r.Succeeded.Should().BeFalse();
        r.UserId.Should().BeNull();
        r.Failure.Should().Be(ExternalLoginFailure.AccountMismatch);
        store.Created.Should().Be(0);
    }

    [Fact]
    public async Task Case_differences_link_the_existing_account()
    {
        var store = new MismatchStore("alice@corp.com");
        var sut = new ExternalLoginService(store, SuperAdminDoubles.Guard());

        var r = await sut.ResolveOrProvisionAsync(Id(email: " Alice@Corp.com "), Policy());

        r.Succeeded.Should().BeTrue();
        r.Provisioned.Should().BeFalse();
    }

    // The first lookup misses, the create loses the race to another request, and the second lookup finds
    // the row that request created.
    private sealed class LostRaceStore(ExternalUserMatch winner) : IExternalUserStore
    {
        private int _lookups;
        public int Lookups => _lookups;
        public Task<ExternalUserMatch?> FindByEmailAsync(string email, CancellationToken ct = default) =>
            Task.FromResult(Interlocked.Increment(ref _lookups) == 1 ? null : winner);
        public Task<Guid> CreateExternalUserAsync(string email, string? name, CancellationToken ct = default) =>
            throw new InvalidOperationException("The service must create through TryCreateExternalUserAsync.");
        public Task<Guid?> TryCreateExternalUserAsync(string email, string? name, CancellationToken ct = default) =>
            Task.FromResult<Guid?>(null);
    }

    [Fact]
    public async Task A_lost_create_race_signs_in_as_the_user_the_other_request_created()
    {
        var winner = new ExternalUserMatch(Guid.CreateVersion7(), IsActive: true, Email: "new@corp.com");
        var store = new LostRaceStore(winner);
        var sut = new ExternalLoginService(store, SuperAdminDoubles.Guard());

        var r = await sut.ResolveOrProvisionAsync(Id(email: "new@corp.com"), Policy());

        r.Succeeded.Should().BeTrue();
        r.Provisioned.Should().BeFalse();
        r.UserId.Should().Be(winner.Id);
        store.Lookups.Should().Be(2);
    }

    [Fact]
    public async Task A_lost_create_race_applies_the_existing_user_rules_to_the_winner()
    {
        var inactive = await new ExternalLoginService(new LostRaceStore(new ExternalUserMatch(Guid.CreateVersion7(), IsActive: false, Email: "new@corp.com")), SuperAdminDoubles.Guard())
            .ResolveOrProvisionAsync(Id(email: "new@corp.com"), Policy());
        var mismatch = await new ExternalLoginService(new LostRaceStore(new ExternalUserMatch(Guid.CreateVersion7(), IsActive: true, Email: "néw@corp.com")), SuperAdminDoubles.Guard())
            .ResolveOrProvisionAsync(Id(email: "new@corp.com"), Policy());

        inactive.Failure.Should().Be(ExternalLoginFailure.Inactive);
        mismatch.Failure.Should().Be(ExternalLoginFailure.AccountMismatch);
    }

    [Fact]
    public async Task A_lost_create_race_whose_winner_is_gone_creates_the_user_on_one_more_try()
    {
        var store = new NoWinnerStore(secondCreateSucceeds: true);
        var sut = new ExternalLoginService(store, SuperAdminDoubles.Guard());

        var r = await sut.ResolveOrProvisionAsync(Id(email: "new@corp.com"), Policy());

        r.Succeeded.Should().BeTrue();
        r.Provisioned.Should().BeTrue();
        r.UserId.Should().Be(store.SecondCreateId);
        store.Creates.Should().Be(2);
    }

    // Two lost races with nobody to find end in the exception the sign-in endpoint reports as the generic
    // external_login_failed; there is no third try.
    [Fact]
    public async Task A_second_lost_create_race_with_nobody_to_find_fails_generically()
    {
        var store = new NoWinnerStore(secondCreateSucceeds: false);
        var sut = new ExternalLoginService(store, SuperAdminDoubles.Guard());

        var act = () => sut.ResolveOrProvisionAsync(Id(email: "new@corp.com"), Policy());

        await act.Should().ThrowAsync<InvalidOperationException>();
        store.Creates.Should().Be(2);
        store.Lookups.Should().Be(3);
    }

    private sealed class NoWinnerStore(bool secondCreateSucceeds) : IExternalUserStore
    {
        public int Lookups { get; private set; }
        public int Creates { get; private set; }
        public Guid SecondCreateId { get; } = Guid.CreateVersion7();
        public Task<ExternalUserMatch?> FindByEmailAsync(string email, CancellationToken ct = default)
        { Lookups++; return Task.FromResult<ExternalUserMatch?>(null); }
        public Task<Guid> CreateExternalUserAsync(string email, string? name, CancellationToken ct = default) =>
            throw new InvalidOperationException("unused");
        public Task<Guid?> TryCreateExternalUserAsync(string email, string? name, CancellationToken ct = default) =>
            Task.FromResult<Guid?>(++Creates == 2 && secondCreateSucceeds ? SecondCreateId : null);
    }

    [Fact]
    public async Task An_identity_without_a_verified_email_is_refused_when_verification_is_required()
    {
        var existing = new ExternalUserMatch(Guid.CreateVersion7(), IsActive: true, Email: "bob@corp.com");
        var sut = new ExternalLoginService(new FakeStore(existing), SuperAdminDoubles.Guard());

        var r = await sut.ResolveOrProvisionAsync(Id(email: "bob@corp.com", verified: null), Policy(requireVerified: true));

        r.Succeeded.Should().BeFalse();
        r.Failure.Should().Be(ExternalLoginFailure.EmailNotVerified);
    }
}
