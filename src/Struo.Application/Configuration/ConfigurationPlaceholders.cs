namespace Struo.Application.Configuration;

/// <summary>The placeholder values <c>appsettings.json</c> ships where a deployment must supply its own,
/// and the helpers that recognise them and name a key's environment-variable form.</summary>
public static class ConfigurationPlaceholders
{
    /// <summary>The value shipped for a setting that has no usable default.</summary>
    public const string Value = "REPLACE_ME";

    /// <summary>The marker shipped inside a Microsoft Entra tenant id.</summary>
    public const string TenantId = "REPLACE_TENANT_ID";

    /// <summary>True when <paramref name="value"/>, trimmed and compared without regard to case, is
    /// <see cref="Value"/>.</summary>
    public static bool IsPlaceholder(string? value) =>
        value is not null && string.Equals(value.Trim(), Value, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="value"/> is <see cref="Value"/> or contains
    /// <see cref="TenantId"/>.</summary>
    public static bool ContainsPlaceholder(string? value) =>
        IsPlaceholder(value) || value?.Contains(TenantId, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The environment variable that overrides a configuration key: each <c>:</c> becomes
    /// <c>__</c>.</summary>
    public static string EnvironmentVariable(string key) => key.Replace(":", "__", StringComparison.Ordinal);
}
