using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Struo.Api.Hosting;
using Xunit;

namespace Struo.Tests.Hosting;

/// <summary>The host gives the file sink the <c>logs</c> directory under its own content root.</summary>
[Collection(SerilogConsoleCollection.Name)]
public sealed class HostLogDirectoryTests : IDisposable
{
    private readonly string _contentRoot =
        Path.Combine(Path.GetTempPath(), "struo-host-logs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_contentRoot)) Directory.Delete(_contentRoot, recursive: true);
    }

    [Fact]
    public void The_file_sink_writes_under_the_content_root_of_the_host_not_the_working_directory()
    {
        Directory.CreateDirectory(_contentRoot);
        Directory.GetCurrentDirectory().Should().NotBe(_contentRoot);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = _contentRoot });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Struo:Logging:ConsoleEnabled"] = "false",
            ["Struo:Logging:FileEnabled"] = "true",
        });
        builder.AddStruoCms();

        using (var app = builder.Build())
        {
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("host-log-test").LogInformation("hello-content-root");
        }

        var file = Directory.GetFiles(Path.Combine(_contentRoot, "logs")).Should().ContainSingle().Subject;
        File.ReadAllText(file).Should().Contain("hello-content-root");
    }
}
