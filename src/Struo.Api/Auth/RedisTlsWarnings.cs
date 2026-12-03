using System.Net;
using StackExchange.Redis;

namespace Struo.Api.Auth;

/// <summary>
/// Production startup warning for a <c>Redis:ConnectionString</c> that reaches a non-local server without
/// TLS: the session tickets, the login throttle and the data-protection key ring cross the network in
/// clear text. The string is parsed, never connected to. Only the configuration key name is logged, not
/// the host or the credentials. An unparseable string is left to the Redis consumers, which report it.
/// </summary>
public static class RedisTlsWarnings
{
    public static void Log(IConfiguration config, IHostEnvironment env, ILogger logger)
    {
        if (!env.IsProduction()) return;
        var redis = config.GetValue<string>("Redis:ConnectionString");
        if (string.IsNullOrWhiteSpace(redis)) return;

        if (IsUriStyle(redis))
        {
            logger.LogWarning(
                "Redis:ConnectionString is written as a URI (redis:// or rediss://), which the Redis client does " +
                "not understand: it reads the whole text as a host name. Write it as host:port,ssl=true for TLS " +
                "(host:port without ssl=true for plaintext), for example redis.example.com:6380,ssl=true.");
            return;
        }

        if (!SendsPlaintextOffHost(redis)) return;
        logger.LogWarning(
            "Redis:ConnectionString reaches a Redis server that is not on this host without TLS: session " +
            "tickets, the login throttle and the data-protection key ring cross the network unencrypted. " +
            "Add ssl=true (and a server certificate Redis is configured for), or keep Redis on this host.");
    }

    // The client parses a URI-style string as a DNS host literally named "scheme://host".
    internal static bool IsUriStyle(string connectionString) =>
        TryParse(connectionString)?.EndPoints.OfType<DnsEndPoint>()
            .Any(endpoint => endpoint.Host.Contains("://", StringComparison.Ordinal)) == true;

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
