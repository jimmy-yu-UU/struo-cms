using System.Reflection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Struo.Application.Configuration;

namespace Struo.Api.Hosting;

/// <summary>
/// The project's name: the <c>StruoProjectName</c> assembly metadata of the host assembly, which the
/// host project takes from <c>struo.project.props</c>. It is the default of <c>Branding:Name</c> and
/// <c>DataProtection:ApplicationName</c>. A host without the metadata is named <c>StruoCMS</c>.
/// </summary>
public sealed record ProjectIdentity(string Name)
{
    public const string DefaultName = "StruoCMS";
    public const string MetadataKey = "StruoProjectName";

    /// <summary>Reads the name from <paramref name="assembly"/>; a missing or blank value gives <see cref="DefaultName"/>.</summary>
    public static ProjectIdentity FromAssembly(Assembly? assembly)
    {
        var value = assembly?.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == MetadataKey)?.Value;
        return new ProjectIdentity(string.IsNullOrWhiteSpace(value) ? DefaultName : value);
    }

    /// <summary>The identity of the process's entry assembly, the host.</summary>
    public static ProjectIdentity FromHost() => FromAssembly(Assembly.GetEntryAssembly());
}

internal static class ProjectIdentityRegistration
{
    /// <summary>Registers the host's <see cref="ProjectIdentity"/>; one registered earlier or later wins.</summary>
    internal static IServiceCollection AddStruoProjectIdentity(this IServiceCollection services)
    {
        services.TryAddSingleton(_ => ProjectIdentity.FromHost());
        return services;
    }

    /// <summary>
    /// Gives <typeparamref name="TOptions"/> the project name when the configuration holds no value for
    /// <paramref name="key"/>. A configured value, blank or not, is left as bound.
    /// </summary>
    internal static IServiceCollection DefaultToProjectName<TOptions>(
        this IServiceCollection services, string key, Action<TOptions, string> assign) where TOptions : class
    {
        services.AddStruoProjectIdentity();
        services.AddOptions<TOptions>().PostConfigure<IConfiguration, ProjectIdentity>((options, configuration, identity) =>
        {
            if (configuration[key] is null) assign(options, identity.Name);
        });
        return services;
    }
}
