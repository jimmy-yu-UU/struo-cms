using System.Net;

namespace Struo.Api.Hosting;

/// <summary>What the startup warnings count as this host: <c>localhost</c> (a trailing dot allowed) and
/// any loopback address, IPv4-mapped IPv6 included.</summary>
internal static class LocalHost
{
    internal static bool IsLocal(string host) =>
        string.Equals(host.TrimEnd('.'), "localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var address) && IsLoopback(address));

    internal static bool IsLoopback(IPAddress address) =>
        IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
}
