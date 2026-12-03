using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Struo.Api.Auth;
using Struo.Api.Hosting;
using Struo.Application.Configuration;
using Struo.Application.Files;
using Struo.Infrastructure.DependencyInjection;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Files;

/// <summary>
/// A relative path setting resolves against the host's content root, never the process working
/// directory; an absolute one is used as given. Each test runs with a content root that differs from
/// the working directory.
/// </summary>
public sealed class RelativePathsResolveAgainstContentRootTests : IDisposable
{
    private readonly string _contentRoot =
        Path.Combine(Path.GetTempPath(), "struo-content-root-" + Guid.NewGuid().ToString("N"));

    private readonly string _elsewhere =
        Path.Combine(Path.GetTempPath(), "struo-absolute-" + Guid.NewGuid().ToString("N"));

    public RelativePathsResolveAgainstContentRootTests() => Directory.CreateDirectory(_contentRoot);

    public void Dispose()
    {
        foreach (var dir in new[] { _contentRoot, _elsewhere })
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    private IHost HostFor(string rootPath)
    {
        Directory.GetCurrentDirectory().Should().NotBe(_contentRoot);
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = _contentRoot });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Struo:Files:Backend"] = "local",
            ["Struo:Files:Local:RootPath"] = rootPath,
        });
        builder.Services.AddStruoFiles();
        return builder.Build();
    }

    [Fact]
    public async Task A_relative_storage_root_resolves_under_the_content_root()
    {
        using var host = HostFor(Path.Combine("data", "uploads"));
        var storage = host.Services.GetRequiredService<IFileStorage>();

        storage.Describe().Should().Be($"local, root {Path.Combine(_contentRoot, "data", "uploads")}");
        await storage.SaveAsync("a/b.txt", new MemoryStream([1]), "text/plain");
        File.Exists(Path.Combine(_contentRoot, "data", "uploads", "a", "b.txt")).Should().BeTrue();
    }

    [Fact]
    public async Task An_absolute_storage_root_is_used_as_given()
    {
        using var host = HostFor(_elsewhere);
        var storage = host.Services.GetRequiredService<IFileStorage>();

        storage.Describe().Should().Be($"local, root {_elsewhere}");
        await storage.SaveAsync("c.txt", new MemoryStream([1]), "text/plain");
        File.Exists(Path.Combine(_elsewhere, "c.txt")).Should().BeTrue();
    }

    private async Task<OptionsValidationException> StartupFailureAsync(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = _contentRoot });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddStruoFiles();
        using var host = builder.Build();

        var act = () => host.StartAsync();

        return (await act.Should().ThrowAsync<OptionsValidationException>()).Which;
    }

    [WindowsOnlyFact("drive-relative and root-relative paths exist on Windows only")]
    public async Task A_drive_relative_storage_root_fails_options_validation_naming_the_key_and_env_var()
    {
        var failure = await StartupFailureAsync(new()
        {
            ["Struo:Files:Backend"] = "local", ["Struo:Files:Local:RootPath"] = "C:uploads",
        });

        failure.Message.Should().Contain("Struo:Files:Local:RootPath").And.Contain("Struo__Files__Local__RootPath");
    }

    [WindowsOnlyFact("drive-relative and root-relative paths exist on Windows only")]
    public async Task A_drive_relative_cache_path_fails_options_validation_naming_the_key_and_env_var()
    {
        var failure = await StartupFailureAsync(new()
        {
            ["Struo:Files:Backend"] = "local", ["Struo:Files:Local:RootPath"] = Path.Combine(_contentRoot, "u"),
            ["Struo:Files:ImageTransform:CachePath"] = "C:cache",
        });

        failure.Message.Should().Contain("Struo:Files:ImageTransform:CachePath")
            .And.Contain("Struo__Files__ImageTransform__CachePath");
    }

    [Fact]
    public void The_relative_log_directory_resolves_under_the_content_root()
    {
        StruoCmsLogging.ResolveLogDirectory(_contentRoot)
            .Should().Be(Path.Combine(_contentRoot, StruoCmsLogging.DefaultLogDirectory));
    }

    private string NewPfx()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=content-root", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var path = Path.Combine(_contentRoot, "keys.pfx");
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, "pw"));
        return path;
    }

    [Fact]
    public void A_relative_certificate_path_resolves_under_the_content_root()
    {
        NewPfx();
        var options = new StruoDataProtectionOptions
        {
            Certificate = { Path = "keys.pfx", Password = "pw" },
        };

        using var loaded = DataProtectionCertificates.Load(options, _contentRoot);

        loaded.Should().NotBeNull();
    }

    [Fact]
    public void An_absolute_certificate_path_is_used_as_given()
    {
        var absolute = NewPfx();
        var options = new StruoDataProtectionOptions
        {
            Certificate = { Path = absolute, Password = "pw" },
        };

        using var loaded = DataProtectionCertificates.Load(options, Path.Combine(_contentRoot, "unrelated"));

        loaded.Should().NotBeNull();
    }
}
