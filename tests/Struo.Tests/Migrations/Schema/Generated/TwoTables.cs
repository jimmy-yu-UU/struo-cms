using FluentMigrator;
using Struo.Infrastructure.Migrations;

namespace Struo.Tests.Migrations.Schema.Generated.TwoTables;

[Migration(202610071004, "CreatePairParent")]
public sealed class CreatePairParent : StruoMigration
{
    public override void Up()
    {
        Create.Table("pair_parent")
            .WithColumn("id").AsInt64().PrimaryKey().Identity()
            .WithColumn("code").AsString(80).NotNullable();

        Create.Table("pair_parent_translations")
            .WithColumn("id").AsInt64().PrimaryKey().Identity()
            .WithColumn("pairparentid").AsInt64().NotNullable()
            .WithColumn("locale").AsString(255).NotNullable()
            .WithColumn("title").AsString(255).Nullable();

        CreateTranslationUniqueIndex("pair_parent_translations", "pairparentid", "locale");
    }

    public override void Down()
    {
        Delete.Table("pair_parent_translations");
        Delete.Table("pair_parent");
    }
}
