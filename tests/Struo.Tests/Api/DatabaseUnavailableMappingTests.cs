using System.Data.Common;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Struo.Api.Http;
using Struo.Domain.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>The shared map and the REST handler answer an unavailable database as 503 DATABASE_UNAVAILABLE.</summary>
public class DatabaseUnavailableMappingTests
{
    private const string Secret = "10.9.8.7:5432 password=hunter2";

    private sealed class FakeDbException(bool transient, string? sqlState, string message) : DbException(message)
    {
        public override bool IsTransient { get; } = transient;
        public override string? SqlState { get; } = sqlState;
    }

    [Fact]
    public void The_exception_maps_to_the_code_503_and_the_fixed_message_without_the_inner_text()
    {
        var exception = new DatabaseUnavailableException("down", new InvalidOperationException(Secret));

        var (code, message) = DomainErrorMap.Map(exception, authenticated: true);

        code.Should().Be("DATABASE_UNAVAILABLE");
        message.Should().Be("The database is temporarily unavailable.").And.NotContain("hunter2");
        DomainErrorMap.StatusFor(exception, code).Should().Be(503);
    }

    [Fact]
    public void A_transient_DbException_maps_directly_and_when_wrapped()
    {
        var transient = new FakeDbException(true, null, Secret);

        DomainErrorMap.Map(transient, true).Code.Should().Be("DATABASE_UNAVAILABLE");
        DomainErrorMap.Map(new InvalidOperationException("outer", transient), true).Code.Should().Be("DATABASE_UNAVAILABLE");
    }

    [Fact]
    public void A_non_transient_DbException_stays_internal()
    {
        DomainErrorMap.Map(new FakeDbException(false, null, "x"), true).Code.Should().Be("INTERNAL_SERVER_ERROR");
    }

    [Fact]
    public void A_transient_deadlock_victim_and_a_transient_unique_violation_stay_conflicts()
    {
        DomainErrorMap.Map(new FakeDbException(true, "40P01", "x"), true).Code.Should().Be("CONFLICT");
        DomainErrorMap.Map(new FakeDbException(true, "23505", "x"), true).Code.Should().Be("CONFLICT");
    }

    [Fact]
    public void The_REST_handler_logs_a_warning_with_the_real_exception()
    {
        var logger = new ListLogger<StruoExceptionHandler>();

        var (status, body) = StruoExceptionHandler.Map(
            new DatabaseUnavailableException("down", new InvalidOperationException(Secret)), authenticated: false, logger);

        status.Should().Be(503);
        body.Code.Should().Be("DATABASE_UNAVAILABLE");
        logger.Entries.Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }
}
