using Microsoft.Extensions.DependencyInjection;
using Struo.Application.Metadata;

namespace Struo.Infrastructure.Migrations.Commands;

/// <summary>
/// The types that travel with a collection's entity type: its translation sidecar, if any, and the many-to-many
/// junction types, sorted by full name. Empty for a type that is not a collection's entity type.
/// </summary>
internal sealed record EntityCompanions(Type? Sidecar, IReadOnlyList<Type> Junctions)
{
    public static readonly EntityCompanions None = new(null, []);

    public static EntityCompanions Find(IServiceProvider services, Type entityType)
    {
        var metadata = services.GetRequiredService<IMetadataProvider>();
        var registry = services.GetRequiredService<IEntityRegistry>();
        var junctions = services.GetRequiredService<IM2MDescriptorSource>();

        var collection = metadata.GetCollections()
            .FirstOrDefault(c => registry.Get(c.Name)?.EntityType == entityType);
        if (collection is null) return None;

        var junctionTypes = junctions.M2MDescriptors(collection.Name)
            .Select(d => d.JunctionType)
            .Distinct()
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
        return new EntityCompanions(collection.Translation?.TranslationEntityType, junctionTypes);
    }
}
