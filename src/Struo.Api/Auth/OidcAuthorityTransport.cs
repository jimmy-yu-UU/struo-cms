using Struo.Api.Hosting;

namespace Struo.Api.Auth;

/// <summary>Whether an OIDC Authority may use plain <c>http</c>: only in the Development environment and only
/// for a loopback host (<see cref="LocalHost.IsLocal"/>), so a local identity provider works without TLS.</summary>
internal static class OidcAuthorityTransport
{
    internal static bool AllowsPlainHttp(IHostEnvironment? environment, string? authority) =>
        environment is not null && environment.IsDevelopment()
        && Uri.TryCreate(authority, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttp
        && LocalHost.IsLocal(uri.DnsSafeHost);
}
