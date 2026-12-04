using FluentMigrator;

namespace Struo.Infrastructure.Migrations.Core;

/// <summary>Adds a non-unique index on the file <c>storagekey</c>, the column <c>files:sweep</c> looks files up by.</summary>
[Migration(Version, "AddFileStorageKeyIndex")]
public sealed class AddFileStorageKeyIndex : StruoMigration
{
    public const long Version = 202612030000;

    private const string Files = "files";

    private string IndexName => $"ix_{FrameworkTable(Files)}_storagekey";

    public override void Up() =>
        Create.Index(IndexName).OnTable(FrameworkTable(Files))
            .OnColumn("storagekey").Ascending();

    public override void Down() =>
        Delete.Index(IndexName).OnTable(FrameworkTable(Files));
}
