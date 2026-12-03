using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Struo.Api.Auth;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// Redis carries the session tickets, the login throttle and the data-protection key ring, so a
// non-local connection without TLS is warned about in Production. Nothing connects.
public sealed class RedisTlsWarningsTests
{
    [Theory]
    [InlineData("localhost:6379")]
    [InlineData("LOCALHOST:6379,password=x")]
    [InlineData("127.0.0.1:6379")]
    [InlineData("127.5.4.3:6379")]
    [InlineData("[::1]:6379")]
    [InlineData("localhost:6379,127.0.0.1:6380")]
    [InlineData("localhost")]
    [InlineData("localhost.:6379")]
    [InlineData("LocalHost.:6379")]
    [InlineData("[::ffff:127.0.0.1]:6379")]
    [InlineData("::ffff:127.0.0.1")]
    public void A_loopback_endpoint_without_TLS_is_not_flagged(string connection) =>
        RedisTlsWarnings.SendsPlaintextOffHost(connection).Should().BeFalse();

    [Theory]
    [InlineData("redis:6379")]
    [InlineData("redis.internal:6379,password=x,ssl=false")]
    [InlineData("10.0.0.5:6379")]
    [InlineData("[2001:db8::1]:6379")]
    [InlineData("localhost:6379,redis.internal:6379")]
    [InlineData("redis.internal:6379,ssl=false")]
    [InlineData("127.0.0.1.example.com:6379")]
    public void A_remote_endpoint_without_TLS_is_flagged(string connection) =>
        RedisTlsWarnings.SendsPlaintextOffHost(connection).Should().BeTrue();

    [Theory]
    [InlineData("redis.internal:6379,ssl=true")]
    [InlineData("redis.internal:6380,ssl=True,password=x")]
    [InlineData("localhost:6379,redis.internal:6379,ssl=true")]
    public void A_remote_endpoint_with_TLS_is_not_flagged(string connection) =>
        RedisTlsWarnings.SendsPlaintextOffHost(connection).Should().BeFalse();

    // The client reads a URI as a host named "scheme://host" or, with one colon, drops it as an unparsable
    // endpoint, and turns TLS on only through ssl=true: such a string cannot be used at all.
    [Theory]
    [InlineData("rediss://redis.internal:6380")]
    [InlineData("rediss://redis.internal")]
    [InlineData("redis://host")]
    [InlineData("REDISS://h:6380")]
    [InlineData("redis://localhost:6379")]
    [InlineData("rediss://localhost:6380,password=x")]
    [InlineData("host:6379, rediss://other:6380")]
    public void A_URI_style_string_is_not_a_plaintext_finding_but_a_malformed_one(string connection)
    {
        RedisTlsWarnings.SendsPlaintextOffHost(connection).Should().BeFalse();
        RedisTlsWarnings.IsUriStyle(connection).Should().BeTrue();
    }

    [Fact]
    public void A_URI_style_string_in_Production_logs_one_distinct_warning_with_the_correct_form_and_no_secret()
    {
        var messages = Run("Production", "rediss://secret-host.internal:6380,password=hunter2");

        var message = messages.Should().ContainSingle().Subject;
        message.Should().Contain("Redis:ConnectionString").And.Contain("host:port,ssl=true")
            .And.Contain("URI").And.NotContain("without TLS");
        message.Should().NotContain("secret-host").And.NotContain("hunter2");
    }

    [Theory]
    [InlineData("redis.internal:6379")]
    [InlineData("localhost:6379")]
    [InlineData("redis.internal:6380,ssl=true")]
    [InlineData("host:6379,password=a://b")]
    [InlineData("host:6379,password=redis://b")]
    public void A_host_and_port_string_is_not_URI_style(string connection) =>
        RedisTlsWarnings.IsUriStyle(connection).Should().BeFalse();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ssl=true,,,=")]
    [InlineData("redis:notaport")]
    public void An_unusable_string_is_left_to_the_Redis_consumers(string connection) =>
        RedisTlsWarnings.SendsPlaintextOffHost(connection).Should().BeFalse();

    private static List<string> Run(string environment, string? redis)
    {
        var settings = new Dictionary<string, string?> { ["Redis:ConnectionString"] = redis };
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var logger = new ListLogger();
        RedisTlsWarnings.Log(config, new HostingEnvironment { EnvironmentName = environment }, logger);
        logger.Entries.Should().OnlyContain(e => e.Level == LogLevel.Warning);
        return logger.Entries.Select(e => e.Message).ToList();
    }

    [Fact]
    public void Production_with_a_remote_plaintext_Redis_warns_once_naming_the_key_and_not_the_host()
    {
        var messages = Run("Production", "secret-host.internal:6379,password=hunter2");

        var message = messages.Should().ContainSingle().Subject;
        message.Should().Contain("Redis:ConnectionString").And.Contain("ssl=true");
        message.Should().NotContain("secret-host").And.NotContain("hunter2");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void A_URI_style_string_is_warned_about_in_every_environment(string environment) =>
        Run(environment, "rediss://redis.internal").Should().ContainSingle().Which.Should().Contain("host:port,ssl=true");

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public void Outside_Production_nothing_is_logged(string environment) =>
        Run(environment, "redis:6379").Should().BeEmpty();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("localhost:6379")]
    [InlineData("redis:6379,ssl=true")]
    public void Production_without_Redis_or_with_a_safe_one_logs_nothing(string? redis) =>
        Run("Production", redis).Should().BeEmpty();
}
