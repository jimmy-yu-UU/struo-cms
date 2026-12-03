using System.Text.RegularExpressions;

namespace Struo.Infrastructure.Files;

public static class StorageKey
{
    /// <summary>
    /// Builds a collision- and traversal-safe key: <c>{yyyy}/{MM}/{guid:N}{ext}</c>. The extension is kept
    /// only when it is a dot followed by 1-16 ASCII letters or digits; any other extension is left out.
    /// </summary>
    public static string Create(string originalFileName)
    {
        var ext = Path.GetExtension(originalFileName); // includes leading dot, may be empty
        if (!ExtensionShape.IsMatch(ext)) ext = "";
        var now = DateTime.UtcNow;
        return $"{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{ext}";
    }

    /// <summary>True when <paramref name="key"/> has the shape <see cref="Create"/> produces.</summary>
    public static bool IsStorageKey(string key) => KeyShape.IsMatch(key);

    private static readonly Regex ExtensionShape = new(
        @"^\.[A-Za-z0-9]{1,16}\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(100));

    private static readonly Regex KeyShape = new(
        @"^\d{4}/\d{2}/[0-9a-f]{32}(\.[^/\r\n]*)?\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(100));
}
