using AwesomeAssertions;
using Struo.Application.Security;
using Struo.Domain.Query;
using Xunit;

namespace Struo.Tests.Security;

// A caller who is not a super-admin turns a grant flag on only for a collection on which it holds that flag.
public class GrantCeilingTests
{
    private static GrantCeiling Ceiling(bool superAdmin, params (string Collection, bool R, bool W, bool D)[] held)
    {
        var byCollection = held.ToDictionary(
            h => h.Collection, h => (h.R, h.W, h.D), StringComparer.OrdinalIgnoreCase);
        var current = new CurrentPermissions();
        current.Set(new EffectivePermissions(superAdmin, byCollection));
        return new GrantCeiling(current);
    }

    private static PermissionGrant G(string collection, bool r = false, bool w = false, bool d = false) =>
        new(collection, r, w, d);

    private static PermissionGrant[] None => [];

    [Fact]
    public void A_flag_turned_on_and_held_is_allowed()
    {
        var ceiling = Ceiling(false, ("user", true, true, true));
        ceiling.Invoking(c => c.Require(None, [G("user", r: true, w: true, d: true)])).Should().NotThrow();
    }

    [Fact]
    public void A_flag_turned_on_and_not_held_is_refused_naming_the_collection_only()
    {
        var ceiling = Ceiling(false, ("role", true, true, false));
        var act = () => ceiling.Require(None, [G("user", r: true), G("role", w: true)]);
        var thrown = act.Should().Throw<PermissionDeniedException>().Which;
        thrown.Message.Should().Contain("user").And.NotContain("role");
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Each_flag_is_checked_on_its_own(bool r, bool w, bool d)
    {
        // The caller holds the other two flags but not the one under test.
        var ceiling = Ceiling(false, ("user", !r, !w, !d));
        var act = () => ceiling.Require(None, [G("user", r, w, d)]);
        act.Should().Throw<PermissionDeniedException>();
    }

    [Fact]
    public void A_held_flag_does_not_cover_a_different_flag_on_the_same_collection()
    {
        var ceiling = Ceiling(false, ("user", true, false, false));
        var act = () => ceiling.Require(None, [G("user", r: true, w: true)]);
        act.Should().Throw<PermissionDeniedException>();
    }

    [Fact]
    public void A_flag_that_was_already_on_may_stay_on_without_being_held()
    {
        var ceiling = Ceiling(false);
        ceiling.Invoking(c => c.Require([G("user", r: true, w: true)], [G("user", r: true, w: true)]))
            .Should().NotThrow();
    }

    [Fact]
    public void Only_the_flag_that_is_added_is_checked()
    {
        var ceiling = Ceiling(false, ("user", true, false, false));
        // Read stays on; delete is added and not held.
        var act = () => ceiling.Require([G("user", r: true)], [G("user", r: true, d: true)]);
        act.Should().Throw<PermissionDeniedException>();
    }

    [Fact]
    public void Turning_a_flag_off_or_removing_the_grant_is_allowed()
    {
        var ceiling = Ceiling(false);
        ceiling.Invoking(c => c.Require([G("user", r: true, w: true)], [G("user", r: true)])).Should().NotThrow();
        ceiling.Invoking(c => c.Require([G("user", r: true, w: true)], None)).Should().NotThrow();
    }

    [Fact]
    public void A_row_that_moved_is_a_new_grant_so_every_on_flag_is_checked()
    {
        var ceiling = Ceiling(false, ("user", true, true, true));
        // The before-state is a grant on another collection, so nothing of it carries over to "role".
        var act = () => ceiling.Require([G("user", r: true)], [G("role", r: true)]);
        act.Should().Throw<PermissionDeniedException>();
    }

    [Fact]
    public void A_super_admin_is_never_limited()
    {
        var ceiling = Ceiling(true);
        ceiling.Invoking(c => c.Require(None, [G("user", r: true, w: true, d: true)])).Should().NotThrow();
    }

    [Fact]
    public void Collection_names_are_compared_ignoring_case()
    {
        var ceiling = Ceiling(false, ("User", true, false, false));
        ceiling.Invoking(c => c.Require(None, [G("user", r: true)])).Should().NotThrow();
        // The before-state matches the after-state by collection ignoring case, so the kept flag stays allowed.
        ceiling.Invoking(c => c.Require([G("USER", w: true)], [G("user", w: true)])).Should().NotThrow();
    }
}
