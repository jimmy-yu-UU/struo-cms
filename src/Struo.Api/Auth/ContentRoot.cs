using Microsoft.Extensions.Hosting;

namespace Struo.Api.Auth;

/// <summary>The directory relative path settings resolve against; the working directory only for a container without a host environment.</summary>
internal static class ContentRoot
{
    public static string Of(IHostEnvironment? environment) =>
        environment?.ContentRootPath ?? Directory.GetCurrentDirectory();
}
