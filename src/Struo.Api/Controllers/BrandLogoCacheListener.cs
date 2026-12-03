using Microsoft.Extensions.Caching.Memory;
using Struo.Application.Changes;
using Struo.Application.Files;

namespace Struo.Api.Controllers;

/// <summary>
/// Evicts the cached <c>/api/config</c> response when the file it names as the brand logo changes (trashed,
/// purged, restored or edited, for instance to a non-public status), so the login page does not
/// keep a dead logo URL until the cache expires. It runs after the write committed, like every
/// <see cref="IItemChangeListener"/>. The cache is the instance's own <see cref="IMemoryCache"/>: another
/// replica keeps its entry until the entry expires.
/// </summary>
internal sealed class BrandLogoCacheListener(IMemoryCache cache) : IItemChangeListener
{
    public Task OnChangedAsync(IReadOnlyList<ItemChange> changes, CancellationToken ct = default)
    {
        if (!cache.TryGetValue(ConfigController.LogoFileCacheKey, out Guid logo)) return Task.CompletedTask;

        var touched = changes.Any(c =>
            string.Equals(c.Collection, FileCollection.Name, StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(c.Id, out var id) && id == logo);
        if (touched)
        {
            cache.Remove(ConfigController.CacheKey);
            cache.Remove(ConfigController.LogoFileCacheKey);
        }
        return Task.CompletedTask;
    }
}
