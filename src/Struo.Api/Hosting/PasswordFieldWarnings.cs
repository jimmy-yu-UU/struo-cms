using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;

namespace Struo.Api.Hosting;

/// <summary>Startup warning for a collection field that uses the Password interface without
/// <c>Hidden = true</c>. The interface only changes the admin input box; the REST read endpoints return
/// the stored value to every caller with read permission on the collection (the GraphQL schema omits
/// Password-interface fields). One warning per field; startup is not blocked.</summary>
internal static class PasswordFieldWarnings
{
    internal static void Log(IReadOnlyList<CollectionMetadata> collections, ILogger logger)
    {
        foreach (var collection in collections)
        {
            foreach (var field in collection.Fields.Where(f => f.Interface == FieldInterface.Password && !f.Hidden))
            {
                logger.LogWarning(
                    "Field {Collection}.{Field} uses the Password interface without Hidden = true. The interface " +
                    "only changes the admin input box: the stored value is returned in clear text by the REST read " +
                    "endpoints to every caller with read permission on {ReadCollection}. Nothing hashes or hides it on " +
                    "the server. Declare the field with Hidden = true, or do not keep secrets in it.",
                    collection.Name, field.Name, collection.Name);
            }
        }
    }
}
