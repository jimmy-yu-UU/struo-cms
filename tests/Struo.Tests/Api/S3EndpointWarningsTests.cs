using AwesomeAssertions;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Struo.Api.Hosting;
using Struo.Application.Files;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// An S3 endpoint over http sends the file bytes and the request signatures in clear text. The check
// parses the configured URL and never connects.
public sealed class S3EndpointWarningsTests
{
    private static List<string> Run(string environment, string backend, string? endpoint)
    {
        var options = new FileStorageOptions { Backend = backend, S3 = { Endpoint = endpoint } };
        var logger = new ListLogger();
        S3EndpointWarnings.Log(options, new HostingEnvironment { EnvironmentName = environment }, logger);
        logger.Entries.Should().OnlyContain(e => e.Level == LogLevel.Warning);
        return logger.Entries.Select(e => e.Message).ToList();
    }

    [Theory]
    [InlineData("http://minio.internal:9000")]
    [InlineData("HTTP://10.0.0.5:9000")]
    [InlineData("http://s3.example.com")]
    [InlineData("http://[2001:db8::1]:9000")]
    public void Production_with_an_http_non_local_endpoint_warns_once_naming_keys_and_not_the_host(string endpoint)
    {
        var message = Run("Production", "s3", endpoint).Should().ContainSingle().Subject;

        message.Should().Contain("Struo:Files:S3:Endpoint").And.Contain("Struo__Files__S3__Endpoint").And.Contain("https");
        message.Should().NotContain("minio").And.NotContain("10.0.0.5").And.NotContain("example.com")
            .And.NotContain("2001:db8");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public void Outside_Production_an_http_endpoint_is_not_warned_about(string environment) =>
        Run(environment, "s3", "http://minio.internal:9000").Should().BeEmpty();

    [Theory]
    [InlineData("https://minio.internal:9000")]
    [InlineData("HTTPS://s3.example.com")]
    public void An_https_endpoint_is_not_warned_about(string endpoint) =>
        Run("Production", "s3", endpoint).Should().BeEmpty();

    [Theory]
    [InlineData("http://localhost:9000")]
    [InlineData("http://LocalHost.:9000")]
    [InlineData("http://127.0.0.1:9000")]
    [InlineData("http://127.5.4.3:9000")]
    [InlineData("http://[::1]:9000")]
    [InlineData("http://[::ffff:127.0.0.1]:9000")]
    public void A_loopback_http_endpoint_is_not_warned_about(string endpoint) =>
        Run("Production", "s3", endpoint).Should().BeEmpty();

    [Theory]
    [InlineData("local")]
    [InlineData("custom")]
    public void A_backend_other_than_s3_is_not_checked(string backend) =>
        Run("Production", backend, "http://minio.internal:9000").Should().BeEmpty();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("minio.internal:9000")]
    public void A_missing_or_unparseable_endpoint_is_left_to_the_options_validation(string? endpoint) =>
        Run("Production", "s3", endpoint).Should().BeEmpty();
}
