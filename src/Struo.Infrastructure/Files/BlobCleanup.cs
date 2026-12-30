using Microsoft.Extensions.Logging;
using Struo.Application.Files;

namespace Struo.Infrastructure.Files;

/// <summary>
/// Best-effort removal of a blob no row points at: one a committed write released, or one a failed
/// upload or replace saved.
/// </summary>
internal static class BlobCleanup
{
    /// <summary>
    /// Deletes the blob with <see cref="CancellationToken.None"/>, so a disconnecting caller cannot strand
    /// the bytes. A failure is logged as a Warning with the storage key and never thrown.
    /// </summary>
    public static async Task TryDeleteAsync(IFileStorage storage, string key, ILogger logger)
    {
        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Deleting the stored blob {StorageKey} failed; the bytes are orphaned.", key);
        }
    }
}
