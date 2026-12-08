// tests/Struo.Tests/Query/PasswordFieldHarness.cs
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Application.Metadata;
using Struo.Application.Query;
using Struo.Domain.Auditing;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Domain.Metadata.Models;
using Struo.Infrastructure.Localization;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Infrastructure.Revisions;
using Struo.Tests.Support;
using Struo.Tests.Support.Seeding;

namespace Struo.Tests.Query;

// A collection that declares a Password-interface field in every place a field can sit (own field, translated
// field, many-to-one target, junction payload), next to a Hidden field of the same shape for comparison.

[SugarTable("pw_vaults")]
[CmsCollection("Pw vault", Revisions = true)]
public sealed class PwVault : AuditableEntity
{
    [SugarColumn(IsPrimaryKey = true)] public override Guid Id { get; set; }

    [CmsTranslations(typeof(PwVaultTranslation))]
    [SugarColumn(IsIgnore = true)]
    public List<PwVaultTranslation> Translations { get; set; } = [];

    [CmsField(Label = "Name", Interface = FieldInterface.Text, Required = true, Searchable = true)]
    public string Name { get; set; } = "";

    [CmsField(Label = "Pin", Interface = FieldInterface.Password, Required = true)]
    public string Pin { get; set; } = "";

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Api key", Interface = FieldInterface.Password, Sortable = true)]
    public string? ApiKey { get; set; }

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Note", Interface = FieldInterface.Text, Hidden = true, Sortable = true)]
    public string? Note { get; set; }

    [SugarColumn(IsNullable = true)]
    public Guid? PeerId { get; set; }

    [Navigate(NavigateType.OneToOne, nameof(PeerId))]
    [CmsRelation(Interface = RelationInterface.Dropdown, DisplayTemplate = "{Name}", OnDelete = OnDelete.SetNull)]
    [SugarColumn(IsIgnore = true)]
    public PwPeer? Peer { get; set; }

    [Navigate(typeof(PwLink), nameof(PwLink.PwVaultId), nameof(PwLink.PwPeerId))]
    [CmsRelation(Interface = RelationInterface.TagSelect, DisplayTemplate = "{Name}")]
    [SugarColumn(IsIgnore = true)]
    public List<PwPeer> Peers { get; set; } = [];
}

[SugarTable("pw_vault_translations")]
public sealed class PwVaultTranslation
{
    [SugarColumn(IsPrimaryKey = true, IsIdentity = true)] public long Id { get; set; }
    public Guid PwVaultId { get; set; }
    public string Locale { get; set; } = "";

    [CmsField(Label = "Title", Interface = FieldInterface.Text, Sort = 1)]
    public string Title { get; set; } = "";

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Phrase", Interface = FieldInterface.Password, Sort = 2)]
    public string? Phrase { get; set; }

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Aside", Interface = FieldInterface.Text, Hidden = true, Sort = 3)]
    public string? Aside { get; set; }
}

[SugarTable("pw_peers")]
[CmsCollection("Pw peer")]
public sealed class PwPeer : AuditableEntity
{
    [SugarColumn(IsPrimaryKey = true)] public override Guid Id { get; set; }

    [CmsField(Label = "Name", Interface = FieldInterface.Text, Required = true)]
    public string Name { get; set; } = "";

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Token", Interface = FieldInterface.Password)]
    public string? Token { get; set; }

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Internal", Interface = FieldInterface.Text, Hidden = true)]
    public string? Internal { get; set; }
}

[SugarTable("pw_links")]
[CmsCollection("Pw link", Hidden = true)]
public sealed class PwLink
{
    [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
    [CmsField(Label = "Vault", Interface = FieldInterface.Uuid)] public Guid PwVaultId { get; set; }
    [CmsField(Label = "Peer", Interface = FieldInterface.Uuid)] public Guid PwPeerId { get; set; }

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Label", Interface = FieldInterface.Text)]
    public string? Label { get; set; }

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Secret", Interface = FieldInterface.Password)]
    public string? Secret { get; set; }

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Memo", Interface = FieldInterface.Text, Hidden = true)]
    public string? Memo { get; set; }
}

/// <summary>A real <see cref="ItemService"/> over the selected test backend with the Password-interface collections above.
/// The stored rows are read back through <see cref="Db"/>, below the service.</summary>
public sealed class PasswordFieldHarness : IDisposable
{
    public const string Vault = "pwVault";

    private readonly ITestDatabase _database = TestBackend.CreateUnitDatabase();
    private readonly StruoQueryOptions _options = new();

    public ISqlSugarClient Db { get; }
    public ItemService Service { get; }
    public RelationshipGraph Graph { get; }
    public IMetadataProvider Metadata { get; }

    public PasswordFieldHarness()
    {
        var currentUser = new TestCurrentUserAccessor(Guid.Empty);
        Db = SqlSugarClientFactory.Create(_database.Options(), currentUser);
        Db.CodeFirst.InitTables<Language>();
        Db.CodeFirst.InitTables<Revision>();
        Db.CodeFirst.InitTables<PwVault>();
        Db.CodeFirst.InitTables<PwVaultTranslation>();
        Db.CodeFirst.InitTables<PwPeer>();
        Db.CodeFirst.InitTables<PwLink>();
        LanguageSeeder.SeedAsync(Db, TestLocalization.Default).GetAwaiter().GetResult();

        var types = new[] { typeof(PwVault), typeof(PwPeer), typeof(PwLink) };
        var collections = MetadataScanner.ScanTypes(types);
        Metadata = new CachedMetadataProvider(collections);
        var registry = new EntityRegistry(MetadataScanner.ScanDescriptors(types));
        var collectionTypes = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            ["pwVault"] = typeof(PwVault), ["pwPeer"] = typeof(PwPeer), ["pwLink"] = typeof(PwLink),
        };
        Graph = new RelationshipGraph(collections, collectionTypes);
        var repo = new SqlSugarItemRepository(Db, registry, Graph, Metadata, _options, NullLogger<SqlSugarItemRepository>.Instance);
        var expander = new RelationExpander(repo, Graph, _options);
        var revisionStore = new SqlSugarRevisionStore(Db, currentUser);
        var snapshotBuilder = new RevisionSnapshotBuilder(repo, Metadata, registry, Graph);
        Service = TestItemService.Create(
            repo, Metadata, registry, Graph, expander, Graph, new LanguageProvider(Db), currentUser,
            revisionStore, snapshotBuilder, options: _options);
    }

    public CollectionMetadata VaultMeta => Metadata.GetCollection(Vault)!;

    public StruoQueryOptions Options => _options;

    public static JsonElement Body(object obj)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(obj));
        return doc.RootElement.Clone();
    }

    public static string IdOf(IReadOnlyDictionary<string, object?> row) => row["id"]!.ToString()!;

    /// <summary>Creates a peer holding a token and returns its id.</summary>
    public async Task<Guid> CreatePeerAsync(string token = "peer-token") =>
        Guid.Parse(IdOf(await Service.CreateAsync("pwPeer", Body(new { name = "peer", token, @internal = "x" }))));

    /// <summary>Creates a vault with every Password and Hidden field set, linked to <paramref name="peer"/> by both relations.</summary>
    public async Task<Guid> CreateVaultAsync(Guid peer, string pin = "1234", string apiKey = "key-1") =>
        Guid.Parse(IdOf(await Service.CreateAsync(Vault, Body(new
        {
            name = "vault",
            pin,
            apiKey,
            note = "hidden-note",
            peerId = peer,
            peers = new object[] { new { id = peer, label = "L", secret = "link-secret", memo = "link-memo" } },
            translations = new { en = new { title = "T", phrase = "en-phrase", aside = "en-aside" } },
        }))));

    public PwVault StoredVault(Guid id) => Db.Queryable<PwVault>().First(v => v.Id == id);

    public PwVaultTranslation StoredTranslation(Guid id) =>
        Db.Queryable<PwVaultTranslation>().First(t => t.PwVaultId == id);

    public PwPeer StoredPeer(Guid id) => Db.Queryable<PwPeer>().First(p => p.Id == id);

    public PwLink StoredLink(Guid vault) => Db.Queryable<PwLink>().First(l => l.PwVaultId == vault);

    public void Dispose() => _database.Dispose();
}
