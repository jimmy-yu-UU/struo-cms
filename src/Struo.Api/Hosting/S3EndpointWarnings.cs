using Struo.Application.Configuration;
using Struo.Application.Files;

namespace Struo.Api.Hosting;

/// <summary>
/// Production startup warning for the S3 file backend when <c>Struo:Files:S3:Endpoint</c> is an
/// <c>http://</c> URL on a non-local host: the file bytes and the request signatures cross the network in
/// clear text. The URL is parsed, never connected to. Only the key name and its environment-variable form
/// are logged, not the host. A missing or unparseable endpoint is left to the options validation.
/// </summary>
public static class S3EndpointWarnings
{
    private const string EndpointKey = $"{FileStorageOptions.SectionName}:S3:Endpoint";

    public static void Log(FileStorageOptions files, IHostEnvironment env, ILogger logger)
    {
        if (!env.IsProduction()
            || !string.Equals(files.Backend, "s3", StringComparison.OrdinalIgnoreCase)
            || !SendsPlaintextOffHost(files.S3.Endpoint)) return;

        logger.LogWarning(
            "{Key} is an http:// URL for a server that is not on this host: file contents and request " +
            "signatures cross the network unencrypted. Use an https:// endpoint, set with the environment " +
            "variable {Variable}, or keep the storage service on this host.",
            EndpointKey, ConfigurationPlaceholders.EnvironmentVariable(EndpointKey));
    }

    internal static bool SendsPlaintextOffHost(string? endpoint) =>
        Uri.TryCreate(endpoint?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttp
        && !LocalHost.IsLocal(uri.DnsSafeHost);
}
