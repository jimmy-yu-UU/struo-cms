using AwesomeAssertions;
using Microsoft.Extensions.Caching.Memory;
using Struo.Api.Controllers;
using Struo.Application.Changes;
using Struo.Application.Files;
using Xunit;

namespace Struo.Tests.Api;

// The logo-id entry goes first: a config read between the two removals then rebuilds both entries instead of
// leaving a cached config whose logo id is not tracked.
public class BrandLogoCacheListenerTests
{
    private sealed class RecordingCache : IMemoryCache
    {
        private readonly MemoryCache inner = new(new MemoryCacheOptions());

        public List<object> Removed { get; } = [];

        public ICacheEntry CreateEntry(object key) => inner.CreateEntry(key);

        public void Remove(object key)
        {
            Removed.Add(key);
            inner.Remove(key);
        }

        public bool TryGetValue(object key, out object? value) => inner.TryGetValue(key, out value);

        public void Dispose() => inner.Dispose();
    }

    [Fact]
    public async Task A_change_to_the_logo_file_removes_the_logo_id_before_the_config()
    {
        var logo = Guid.NewGuid();
        using var cache = new RecordingCache();
        cache.Set(ConfigController.LogoFileCacheKey, logo);
        cache.Set(ConfigController.CacheKey, new object());

        await new BrandLogoCacheListener(cache).OnChangedAsync([new ItemChange(FileCollection.Name, logo.ToString(), ItemChangeKind.Trashed)]);

        cache.Removed.Should().Equal(ConfigController.LogoFileCacheKey, ConfigController.CacheKey);
    }
}
