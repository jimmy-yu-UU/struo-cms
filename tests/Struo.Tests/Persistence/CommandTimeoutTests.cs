using AwesomeAssertions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Infrastructure.Persistence;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Persistence;

/// <summary>Database:CommandTimeoutSeconds reaches the command timeout of every inner client the factory builds.</summary>
public class CommandTimeoutTests
{
    private static ISqlSugarClient Create(int? seconds)
    {
        var options = new DatabaseOptions
        {
            DbType = StruoDbType.Sqlite,
            ConnectionString = "Data Source=" + Path.Combine(Path.GetTempPath(), "struo-cmdtimeout.db"),
        };
        if (seconds is { } configured) options.CommandTimeoutSeconds = configured;
        return SqlSugarClientFactory.Create(options, new TestCurrentUserAccessor(null));
    }

    [Fact]
    public void Default_equals_the_command_timeout_of_an_unconfigured_SqlSugar_client()
    {
        using var bare = new SqlSugarClient(new ConnectionConfig
        {
            ConnectionString = "Data Source=:memory:",
            DbType = DbType.Sqlite,
        });

        using var client = Create(null);

        new DatabaseOptions().CommandTimeoutSeconds.Should().Be(bare.Ado.CommandTimeOut);
        client.Ado.CommandTimeOut.Should().Be(bare.Ado.CommandTimeOut);
    }

    [Fact]
    public void Configured_value_reaches_the_client()
    {
        using var client = Create(42);

        client.Ado.CommandTimeOut.Should().Be(42);
    }

    [Fact]
    public void A_copy_of_the_client_has_the_command_timeout_of_an_unconfigured_SqlSugar_client()
    {
        using var client = Create(42);
        using var copy = client.CopyNew();

        copy.Ado.CommandTimeOut.Should().Be(new DatabaseOptions().CommandTimeoutSeconds);
    }

    [Fact]
    public async Task Inner_client_created_in_a_new_async_flow_carries_the_value()
    {
        using var scope = Create(42);

        var seen = await Task.Run(async () =>
        {
            await Task.Yield();
            return scope.Ado.CommandTimeOut;
        });

        seen.Should().Be(42);
    }

    [Fact]
    public void Retry_after_defaults_to_five_seconds()
    {
        new DatabaseOptions().UnavailableRetryAfterSeconds.Should().Be(5);
    }
}
