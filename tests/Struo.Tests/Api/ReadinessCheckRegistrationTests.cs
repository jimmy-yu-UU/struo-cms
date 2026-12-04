using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// Single-flight probing only works when every readiness request reaches the same check instance.
[Collection("ApiIntegration")]
public class ReadinessCheckRegistrationTests(ApiFactory factory)
{
    [Fact]
    public void The_database_readiness_check_is_one_instance_for_every_request()
    {
        var registration = factory.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>()
            .Value.Registrations.Single(r => r.Name == "database");

        using var first = factory.Services.CreateScope();
        using var second = factory.Services.CreateScope();

        registration.Factory(first.ServiceProvider).Should().BeSameAs(registration.Factory(second.ServiceProvider));
    }
}
