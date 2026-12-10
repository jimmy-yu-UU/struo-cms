using AwesomeAssertions;
using Struo.Api.Http;
using Struo.Application.Security;
using Struo.Domain.Query;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>
/// The single source of truth shared by REST (<see cref="StruoExceptionHandler"/>) and
/// GraphQL (<c>StruoErrorFilter</c>). One exception ⇒ one code, on both protocols.
/// </summary>
public class DomainErrorMapTests
{
    [Fact]
    public void PermissionDenied_unauthenticated_is_UNAUTHORIZED_with_message()
    {
        var (code, message) = DomainErrorMap.Map(new PermissionDeniedException("nope"), authenticated: false);
        code.Should().Be("UNAUTHORIZED");
        message.Should().Be("nope");
    }

    [Fact]
    public void PermissionDenied_authenticated_is_FORBIDDEN_with_message()
    {
        var (code, message) = DomainErrorMap.Map(new PermissionDeniedException("nope"), authenticated: true);
        code.Should().Be("FORBIDDEN");
        message.Should().Be("nope");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CollectionNotFound_is_NOT_FOUND_regardless_of_auth(bool authenticated)
    {
        var (code, message) = DomainErrorMap.Map(new CollectionNotFoundException("ghost"), authenticated);
        code.Should().Be("NOT_FOUND");
        message.Should().Contain("ghost");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RelationConflict_is_CONFLICT_regardless_of_auth(bool authenticated)
    {
        var (code, message) = DomainErrorMap.Map(new RelationConflictException("rel"), authenticated);
        code.Should().Be("CONFLICT");
        message.Should().Be("rel");
    }

    [Fact]
    public void A_wrapped_unique_violation_is_CONFLICT_with_the_fixed_message()
    {
        var wrapped = new InvalidOperationException(
            "UNIQUE constraint failed: roles.name (ux_roles_name)",
            new Microsoft.Data.Sqlite.SqliteException("constraint failed", 19, 2067));

        var (code, message) = DomainErrorMap.Map(wrapped, authenticated: true);

        code.Should().Be("CONFLICT");
        message.Should().Be(DomainErrorMap.UniqueViolationMessage);
    }

    // Optimistic-lock (CAS miss) is split out from generic CONFLICT so the frontend's
    // "changed by someone else" recovery banner keys on VERSION_CONFLICT alone and is not tripped
    // by any other 409 (e.g. duplicate email). RelationConflict above stays CONFLICT.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConcurrencyConflict_is_VERSION_CONFLICT_regardless_of_auth(bool authenticated)
    {
        var (code, message) = DomainErrorMap.Map(new ConcurrencyConflictException("stale"), authenticated);
        code.Should().Be("VERSION_CONFLICT");
        message.Should().Be("stale");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InvalidVersion_is_INVALID_VERSION_with_status_400_regardless_of_auth(bool authenticated)
    {
        var exception = new InvalidVersionException("bad version");
        var (code, message) = DomainErrorMap.Map(exception, authenticated);
        code.Should().Be("INVALID_VERSION");
        message.Should().Be("bad version");
        DomainErrorMap.StatusFor(exception, code).Should().Be(400);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QueryException_is_BAD_USER_INPUT_regardless_of_auth(bool authenticated)
    {
        var (code, message) = DomainErrorMap.Map(new QueryException("bad"), authenticated);
        code.Should().Be("BAD_USER_INPUT");
        message.Should().Be("bad");
    }

    // A lying/streaming upload whose actual bytes exceed MaxUploadBytes must map to a
    // dedicated 413, distinct from QueryException's generic 400 BAD_USER_INPUT above.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PayloadTooLarge_is_PAYLOAD_TOO_LARGE_regardless_of_auth(bool authenticated)
    {
        var (code, message) = DomainErrorMap.Map(new PayloadTooLargeException("too big"), authenticated);
        code.Should().Be("PAYLOAD_TOO_LARGE");
        message.Should().Be("too big");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LastSuperAdmin_is_LAST_SUPER_ADMIN_with_status_409_regardless_of_auth(bool authenticated)
    {
        var exception = new LastSuperAdminException("last one");
        var (code, message) = DomainErrorMap.Map(exception, authenticated);
        code.Should().Be("LAST_SUPER_ADMIN");
        message.Should().Be("last one");
        DomainErrorMap.StatusFor(exception, code).Should().Be(409);
    }

    // A refusal that knows the limit hands it to the client as a field-level detail.
    [Fact]
    public void PayloadTooLarge_with_a_limit_carries_it_as_a_detail()
    {
        var exception = new PayloadTooLargeException("too big", "file", 4096);

        var details = DomainErrorMap.DetailsFor(exception);

        details.Should().ContainSingle().Which.Should().Be(new ValidationDetail("file", "too big", null, 4096));
        DomainErrorMap.StatusFor(exception, "PAYLOAD_TOO_LARGE").Should().Be(413);
    }

    [Fact]
    public void A_query_error_detail_hands_its_kind_to_the_wire_detail()
    {
        var exception = new QueryException("m", [
            new QueryErrorDetail("weight", null, "Field 'weight' is required.", QueryErrorKinds.Required),
            new QueryErrorDetail("weight", "en", "Field 'weight' is out of range."),
        ]);

        var details = DomainErrorMap.DetailsFor(exception);

        details.Should().Equal(
            new ValidationDetail("weight", "Field 'weight' is required.", null, null, "required"),
            new ValidationDetail("weight", "Field 'weight' is out of range.", "en"));
    }

    [Fact]
    public void PayloadTooLarge_without_a_limit_carries_no_details() =>
        DomainErrorMap.DetailsFor(new PayloadTooLargeException("too big")).Should().BeNull();

    // Distinguishable from a plain unmapped/masked failure: the password/user-delete write already
    // succeeded, so the caller (and the SPA) need a signal that specifically means "the write went
    // through, but some sessions might still be alive" rather than the generic masked 500.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SessionRevocationFailed_is_its_own_code_with_the_client_safe_message(bool authenticated)
    {
        var exception = new SessionRevocationFailedException(
            "Password was changed, but revoking existing sessions failed.",
            new InvalidOperationException("db unreachable"));
        var (code, message) = DomainErrorMap.Map(exception, authenticated);
        code.Should().Be("SESSION_REVOCATION_FAILED");
        message.Should().Be("Password was changed, but revoking existing sessions failed.");
        message.Should().NotContain("db unreachable");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unmapped_exception_is_INTERNAL_and_masked(bool authenticated)
    {
        var (code, message) = DomainErrorMap.Map(new InvalidOperationException("secret leak"), authenticated);
        code.Should().Be("INTERNAL_SERVER_ERROR");
        message.Should().Be("An internal error occurred.");
        message.Should().NotContain("secret");
    }

    [Theory]
    [InlineData("UNAUTHORIZED", 401)]
    [InlineData("FORBIDDEN", 403)]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("CONFLICT", 409)]
    [InlineData("VERSION_CONFLICT", 409)]
    [InlineData("BAD_USER_INPUT", 400)]
    [InlineData("INVALID_VERSION", 400)]
    [InlineData("VALIDATION", 400)]
    [InlineData("PAYLOAD_TOO_LARGE", 413)]
    [InlineData("INTERNAL_SERVER_ERROR", 500)]
    [InlineData("SESSION_REVOCATION_FAILED", 500)]
    public void StatusFor_maps_each_code_to_its_http_status(string code, int expected)
        => DomainErrorMap.StatusFor(code).Should().Be(expected);

    // The status-to-code reverse map keeps 400 on the generic code; INVALID_VERSION comes from the
    // exception path only.
    [Fact]
    public void ForStatus_400_is_BAD_USER_INPUT()
        => ErrorCodes.ForStatus(400).Should().Be("BAD_USER_INPUT");

    // Inline ApiResults.Fail callers (for example the duplicate-email answer) get the generic CONFLICT;
    // VERSION_CONFLICT comes from the exception path only.
    [Fact]
    public void ForStatus_409_is_generic_CONFLICT()
        => ErrorCodes.ForStatus(409).Should().Be("CONFLICT");

    [Fact]
    public void ForStatus_413_is_PAYLOAD_TOO_LARGE()
        => ErrorCodes.ForStatus(413).Should().Be("PAYLOAD_TOO_LARGE");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SearchUnavailable_is_SEARCH_UNAVAILABLE_with_a_fixed_message_regardless_of_auth(bool authenticated)
    {
        var (code, message) = DomainErrorMap.Map(new SearchUnavailableException("meilisearch at 10.0.0.5:7700 refused"), authenticated);
        code.Should().Be("SEARCH_UNAVAILABLE");
        message.Should().Be("Search is temporarily unavailable.");
        message.Should().NotContain("10.0.0.5", "the provider's own message must never reach a client");
    }

    [Fact]
    public void SEARCH_UNAVAILABLE_is_503_in_both_directions()
    {
        DomainErrorMap.StatusFor("SEARCH_UNAVAILABLE").Should().Be(503);
        ErrorCodes.ForStatus(503).Should().Be("SEARCH_UNAVAILABLE");
    }

    [Fact]
    public void Kestrel_413_maps_to_PAYLOAD_TOO_LARGE_with_a_fixed_message()
    {
        var (code, message) = DomainErrorMap.Map(
            new Microsoft.AspNetCore.Http.BadHttpRequestException("internal detail", 413), authenticated: true);

        code.Should().Be("PAYLOAD_TOO_LARGE");
        message.Should().Be("Request body is too large.");
        DomainErrorMap.StatusFor(code).Should().Be(413);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(408)]
    [InlineData(431)]
    public void A_BadHttpRequestException_with_a_4xx_status_is_BAD_USER_INPUT_with_a_fixed_message_and_that_status(int status)
    {
        var exception = new Microsoft.AspNetCore.Http.BadHttpRequestException("internal detail", status);

        var (code, message) = DomainErrorMap.Map(exception, authenticated: true);

        code.Should().Be("BAD_USER_INPUT");
        message.Should().Be("The request body could not be read.");
        DomainErrorMap.StatusFor(exception, code).Should().Be(status);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(302)]
    public void A_BadHttpRequestException_with_a_status_that_is_not_4xx_is_masked_internal(int status)
    {
        var exception = new Microsoft.AspNetCore.Http.BadHttpRequestException("bad chunk", status);

        var (code, message) = DomainErrorMap.Map(exception, authenticated: true);

        code.Should().Be("INTERNAL_SERVER_ERROR");
        message.Should().Be("An internal error occurred.");
        DomainErrorMap.StatusFor(exception, code).Should().Be(500);
    }
}
