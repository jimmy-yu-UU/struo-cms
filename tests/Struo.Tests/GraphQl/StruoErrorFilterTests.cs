// tests/Struo.Tests/GraphQl/StruoErrorFilterTests.cs
using System.Security.Claims;
using AwesomeAssertions;
using HotChocolate;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Struo.Api.GraphQl;
using Struo.Domain.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.GraphQl;

public class StruoErrorFilterTests
{
    private static IError Wrap(Exception ex) =>
        ErrorBuilder.New().SetMessage("original").SetException(ex).Build();

    // No HttpContext ⇒ unauthenticated (non-HTTP execution path).
    private static StruoErrorFilter FilterAnonymous() =>
        new(NullLoggerFactory.Instance.CreateLogger<StruoErrorFilter>(),
            new HttpContextAccessor { HttpContext = null });

    // An authenticated HttpContext (a ClaimsPrincipal whose identity IsAuthenticated).
    private static StruoErrorFilter FilterAuthenticated()
    {
        var ctx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(authenticationType: "Test"))
        };
        return new(NullLoggerFactory.Instance.CreateLogger<StruoErrorFilter>(),
            new HttpContextAccessor { HttpContext = ctx });
    }

    private readonly StruoErrorFilter _filter = FilterAnonymous();

    [Fact]
    public void QueryException_maps_to_BAD_USER_INPUT()
    {
        var e = _filter.OnError(Wrap(new QueryException("bad")));
        e.Code.Should().Be("BAD_USER_INPUT");
        e.Message.Should().Be("bad");
    }

    [Fact]
    public void CollectionNotFound_maps_to_NOT_FOUND()
        => _filter.OnError(Wrap(new CollectionNotFoundException("x"))).Code.Should().Be("NOT_FOUND");

    // With no HttpContext (unauthenticated), PermissionDenied maps to UNAUTHORIZED, matching REST
    // semantics via the shared DomainErrorMap.
    [Fact]
    public void PermissionDenied_when_unauthenticated_maps_to_UNAUTHORIZED()
    {
        var e = FilterAnonymous().OnError(Wrap(new PermissionDeniedException("no")));
        e.Code.Should().Be("UNAUTHORIZED");
        e.Message.Should().Be("no");
    }

    [Fact]
    public void PermissionDenied_when_authenticated_maps_to_FORBIDDEN()
    {
        var e = FilterAuthenticated().OnError(Wrap(new PermissionDeniedException("no")));
        e.Code.Should().Be("FORBIDDEN");
        e.Message.Should().Be("no");
    }

    [Fact]
    public void Conflict_maps_to_CONFLICT()
        => _filter.OnError(Wrap(new RelationConflictException("c"))).Code.Should().Be("CONFLICT");

    // Optimistic-lock CAS miss splits to VERSION_CONFLICT over GraphQL too (shared DomainErrorMap).
    [Fact]
    public void ConcurrencyConflict_maps_to_VERSION_CONFLICT()
        => _filter.OnError(Wrap(new ConcurrencyConflictException("c"))).Code.Should().Be("VERSION_CONFLICT");

    [Fact]
    public void InvalidVersion_maps_to_INVALID_VERSION()
        => _filter.OnError(Wrap(new InvalidVersionException("v"))).Code.Should().Be("INVALID_VERSION");

    [Fact]
    public void Unknown_exception_is_masked_as_INTERNAL_SERVER_ERROR()
    {
        var e = _filter.OnError(Wrap(new InvalidOperationException("secret detail")));
        e.Code.Should().Be("INTERNAL_SERVER_ERROR");
        e.Message.Should().NotContain("secret");
    }

    [Fact]
    public void Null_exception_error_is_returned_unchanged()
    {
        var validationError = ErrorBuilder.New().SetMessage("parse error").Build();
        _filter.OnError(validationError).Should().BeSameAs(validationError);
    }

    [Fact]
    public void SearchUnavailable_maps_to_SEARCH_UNAVAILABLE_with_fixed_message_and_no_exception()
    {
        var logger = new ListLogger<StruoErrorFilter>();
        var filter = new StruoErrorFilter(logger, new HttpContextAccessor { HttpContext = null });

        var e = filter.OnError(Wrap(new SearchUnavailableException("meilisearch at 10.0.0.5:7700 refused")));

        e.Code.Should().Be("SEARCH_UNAVAILABLE");
        e.Message.Should().Be("Search is temporarily unavailable.");
        e.Exception.Should().BeNull("the raw exception (and its host name) must not leak through GraphQL error details");
        logger.Entries.Should().ContainSingle(x => x.Level == LogLevel.Warning);
    }

    [Fact]
    public void DatabaseUnavailable_maps_to_DATABASE_UNAVAILABLE_with_fixed_message_and_no_exception()
    {
        var logger = new ListLogger<StruoErrorFilter>();
        var filter = new StruoErrorFilter(logger, new HttpContextAccessor { HttpContext = null });

        var e = filter.OnError(Wrap(new DatabaseUnavailableException("down", new InvalidOperationException("10.9.8.7:5432"))));

        e.Code.Should().Be("DATABASE_UNAVAILABLE");
        e.Message.Should().Be("The database is temporarily unavailable.");
        e.Exception.Should().BeNull("the raw exception (and its host name) must not leak through GraphQL error details");
        logger.Entries.Should().ContainSingle(x => x.Level == LogLevel.Warning);
    }
}
