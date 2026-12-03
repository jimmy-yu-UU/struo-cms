using FluentMigrator;
using Struo.Infrastructure.Migrations;

namespace Struo.Tests.Fixtures.Migrations;

/// <summary>Creates the gauge tables, whose Required fields are non-nullable value types.</summary>
[Migration(202612030100, "CreateFixtureGauge")]
public sealed class CreateFixtureGauge : StruoMigration
{
    private const string Gauges = "fx_gauges";
    private const string Stamps = "fx_gauge_stamps";

    public override void Up()
    {
        Create.Table(Gauges)
            .WithColumn("id").AsGuid().PrimaryKey()
            .WithColumn("name").AsString(255).NotNullable()
            .WithColumn("weight").AsInt32().NotNullable()
            .WithColumn("active").AsBoolean().NotNullable()
            .WithColumn("measured").AsTimestamp(Db).NotNullable()
            .WithColumn("price").AsDecimal(18, 2).NotNullable()
            .WithColumn("spare").AsInt32().NotNullable()
            .WithColumn("token").AsGuid().NotNullable()
            .WithColumn("edition").AsInt32().NotNullable()
            .WithColumn("createdat").AsTimestamp(Db).NotNullable()
            .WithColumn("createdby").AsGuid().Nullable()
            .WithColumn("updatedat").AsTimestamp(Db).NotNullable()
            .WithColumn("updatedby").AsGuid().Nullable()
            .WithColumn("version").AsInt64().NotNullable();

        Create.Table(Stamps)
            .WithColumn("id").AsGuid().PrimaryKey()
            .WithColumn("name").AsString(255).NotNullable()
            .WithColumn("serial").AsInt32().NotNullable()
            .WithColumn("createdat").AsTimestamp(Db).NotNullable()
            .WithColumn("createdby").AsGuid().Nullable()
            .WithColumn("updatedat").AsTimestamp(Db).NotNullable()
            .WithColumn("updatedby").AsGuid().Nullable()
            .WithColumn("version").AsInt64().NotNullable();
    }

    public override void Down()
    {
        Delete.Table(Stamps);
        Delete.Table(Gauges);
    }
}
