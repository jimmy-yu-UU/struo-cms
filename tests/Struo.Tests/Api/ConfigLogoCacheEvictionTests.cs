using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Struo.Api.Controllers;
using Struo.Application.Settings;
using Struo.Infrastructure.Settings;
using Struo.Tests.Support;
using Xunit;
using File = Struo.Infrastructure.Files.File;

namespace Struo.Tests.Api;

// /api/config caches the brand logo URL for a short time. A change to the logo file itself (trash, purge, a
// status that is not public) shows in the next response; a change to another file leaves the cache alone.
[Collection("ApiIntegration")]
public class ConfigLogoCacheEvictionTests(ApiFactory factory)
{
    private async Task<Guid> SeedFileAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
        var id = Guid.NewGuid();
        await db.Insertable(new File
        {
            Id = id, StorageKey = $"key-{id}", FileName = "logo.png", ContentType = "image/png", Size = 1, Status = "published",
        }).ExecuteCommandAsync();
        return id;
    }

    private async Task SetLogoAsync(Guid? logo)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISiteSettingsStore>().UpsertAsync("Evict Brand", logo, null, default);
        scope.ServiceProvider.GetRequiredService<IMemoryCache>().Remove(ConfigController.CacheKey);
    }

    private async Task ClearAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
        await db.Deleteable<SiteSettings>().Where(s => s.Id == SiteSettings.SingletonId).ExecuteCommandAsync();
        var cache = scope.ServiceProvider.GetRequiredService<IMemoryCache>();
        cache.Remove(ConfigController.CacheKey);
        cache.Remove(ConfigController.LogoFileCacheKey);
    }

    private async Task<string?> LogoUrlAsync()
    {
        using var doc = JsonDocument.Parse(await (await factory.CreateClient().GetAsync("/api/config")).Content.ReadAsStringAsync());
        var url = doc.RootElement.GetProperty("data").GetProperty("brandLogoUrl");
        return url.ValueKind == JsonValueKind.Null ? null : url.GetString();
    }

    private bool ConfigIsCached()
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IMemoryCache>().TryGetValue(ConfigController.CacheKey, out _);
    }

    // Seeds a logo, fills the cache with it, runs the change, and returns the logo URL the next request sees.
    private async Task<(Guid Logo, string? Before, string? After)> ChangeLogoFileAsync(Func<HttpClient, Guid, Task> change)
    {
        var logo = await SeedFileAsync();
        await SetLogoAsync(logo);
        try
        {
            var before = await LogoUrlAsync();
            await change(await factory.CreateAuthenticatedClientAsync(), logo);
            return (logo, before, await LogoUrlAsync());
        }
        finally { await ClearAsync(); }
    }

    [Fact]
    public async Task Trashing_the_logo_file_shows_in_the_next_config()
    {
        var (logo, before, after) = await ChangeLogoFileAsync(async (c, id) =>
            (await c.DeleteAsync($"/api/files/{id}")).EnsureSuccessStatusCode());

        before.Should().Be($"/api/files/{logo}/content");
        after.Should().BeNull();
    }

    [Fact]
    public async Task Purging_the_logo_file_shows_in_the_next_config()
    {
        var (logo, before, after) = await ChangeLogoFileAsync(async (c, id) =>
            (await c.DeleteAsync($"/api/files/{id}?purge=true")).EnsureSuccessStatusCode());

        before.Should().Be($"/api/files/{logo}/content");
        after.Should().BeNull();
    }

    [Fact]
    public async Task Making_the_logo_file_non_public_shows_in_the_next_config()
    {
        var (logo, before, after) = await ChangeLogoFileAsync(async (c, id) =>
            (await c.PutAsJsonAsync($"/api/items/file/{id}", new { status = "draft" })).EnsureSuccessStatusCode());

        before.Should().Be($"/api/files/{logo}/content");
        after.Should().BeNull();
    }

    [Fact]
    public async Task Saving_the_branding_drops_the_cached_logo_file_id_with_the_config()
    {
        var logo = await SeedFileAsync();
        await SetLogoAsync(logo);
        try
        {
            await LogoUrlAsync();
            using var scope = factory.Services.CreateScope();
            var cache = scope.ServiceProvider.GetRequiredService<IMemoryCache>();
            cache.TryGetValue(ConfigController.LogoFileCacheKey, out _).Should().BeTrue();

            var response = await (await factory.CreateAuthenticatedClientAsync())
                .PutAsJsonAsync("/api/settings/branding", new { brandName = "Evict Brand", logoFileId = (Guid?)null });
            response.EnsureSuccessStatusCode();

            cache.TryGetValue(ConfigController.CacheKey, out _).Should().BeFalse();
            cache.TryGetValue(ConfigController.LogoFileCacheKey, out _).Should().BeFalse();
        }
        finally { await ClearAsync(); }
    }

    [Fact]
    public async Task Trashing_an_unrelated_file_keeps_the_cached_config()
    {
        var logo = await SeedFileAsync();
        var other = await SeedFileAsync();
        await SetLogoAsync(logo);
        try
        {
            await LogoUrlAsync();
            ConfigIsCached().Should().BeTrue();

            (await (await factory.CreateAuthenticatedClientAsync()).DeleteAsync($"/api/files/{other}")).EnsureSuccessStatusCode();

            ConfigIsCached().Should().BeTrue("another file's change does not touch the logo");
        }
        finally { await ClearAsync(); }
    }
}
