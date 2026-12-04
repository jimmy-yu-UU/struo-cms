using System.Net;
using StackExchange.Redis;

namespace Struo.Api.Auth;

/// <summary>
/// Startup warnings for <c>Redis:ConnectionString</c>: in every environment when it is written as a URI
/// (<c>redis://</c>, <c>rediss://</c>), which the client cannot use, and in Production when it reaches a
/// non-local server without TLS, so the session tickets, the login throttle and the data-protection key
/// ring cross the network in clear text. The string is parsed, never connected to. Only the configuration key name is logged, not
/// the host or the credentials. An unparseable string is left to the Redis consumers, which report it.
/// </summary>
public static class RedisTlsWarnings
{
    public static void Log(IConfiguration config, IHostEnvironment env, ILogger logger)
    {
        var redis = config.GetValue<string>("Redis:ConnectionString");
        if (string.IsNullOrWhiteSpace(redis)) return;

        // A string the client cannot use is reported in every environment; the plaintext warning is
        // Production only.
        if (IsUriStyle(redis))
        {
            logger.LogWarning(
                "Redis:ConnectionString is written as a URI (redis:// or rediss://), which the Redis client " +
                "cannot use. Write it as host:port,ssl=true for TLS (host:port without ssl=true for plaintext), " +
                "for example redis.example.com:6380,ssl=true.");
            return;
        }

        if (!env.IsProduction() || !SendsPlaintextOffHost(redis)) return;
        logger.LogWarning(
            "Redis:ConnectionString reaches a Redis server that is not on this host without TLS: session " +
            "tickets, the login throttle and the data-protection key ring cross the network unencrypted. " +
            "Add ssl=true (and a server certificate Redis is configured for), or keep Redis on this host.");
    }

    // Read from the raw text because the client drops or renames a URI endpoint while parsing. A token with
    // '=' is a setting such as password=..., never an endpoint.
    internal static bool IsUriStyle(string connectionString) =>
        connectionString.Split(',').Select(token => token.Trim()).Any(token =>
            !token.Contains('=')
            && (token.StartsWith("redis://", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("rediss://", StringComparison.OrdinalIgnoreCase)));

    internal static bool SendsPlaintextOffHost(string connectionString) =>
        TryParse(connectionString) is { Ssl: false } options
        && !IsUriStyle(connectionString)
        && options.EndPoints.Any(endpoint => !IsLocal(endpoint));

    private static ConfigurationOptions? TryParse(string connectionString)
    {
        try
        {
            return ConfigurationOptions.Parse(connectionString);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool IsLocal(EndPoint endpoint) => endpoint switch
    {
        IPEndPoint ip => IsLoopback(ip.Address),
        DnsEndPoint dns => string.Equals(dns.Host.TrimEnd('.'), "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(dns.Host, out var address) && IsLoopback(address)),
        _ => true,
    };

    private static bool IsLoopback(IPAddress address) =>
        IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
}
