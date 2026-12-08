using Microsoft.Extensions.Configuration;

namespace Struo.Tests.Support;

internal static class ConfigurationKeys
{
    /// <summary>
    /// Replaces the sources added so far with one in-memory snapshot that lacks <paramref name="keys"/>, so a test
    /// of a default does not depend on which of those keys the application's configuration files set. A key set
    /// to <c>null</c> would bind as <c>null</c> and not as unset.
    /// </summary>
    internal static IConfigurationBuilder WithoutKeys(this IConfigurationBuilder builder, params string[] keys)
    {
        var snapshot = builder.Build().AsEnumerable()
            .Where(pair => !keys.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
            .ToList();
        builder.Sources.Clear();
        return builder.AddInMemoryCollection(snapshot);
    }
}
