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
        if (string.IsNullOrWhiteSpace(redis) || !SendsPlaintextOffHost(redis)) return;

        logger.LogWarning(
            "Redis:ConnectionString reaches a Redis server that is not on this host without TLS: session " +
            "tickets, the login throttle and the data-protection key ring cross the network unencrypted. " +
            "Add ssl=true (and a server certificate Redis is configured for), or keep Redis on this host.");
    }

    internal static bool SendsPlaintextOffHost(string connectionString)
    {
        ConfigurationOptions options;
        try
        {
            options = ConfigurationOptions.Parse(connectionString);
        }
        catch (ArgumentException)
        {
            return false;
        }
        return !options.Ssl && options.EndPoints.Any(endpoint => !IsLocal(endpoint));
    }

    private static bool IsLocal(EndPoint endpoint) => endpoint switch
    {
        IPEndPoint ip => IPAddress.IsLoopback(ip.Address),
        DnsEndPoint dns => string.Equals(dns.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(dns.Host, out var address) && IPAddress.IsLoopback(address)),
        _ => true,
    };
}
