using FluentMigrator;

namespace Struo.Infrastructure.Migrations.Core;

/// <summary>Adds the non-null <c>sessiongeneration</c> column (default 0) to the users table: the counter
/// a cookie ticket carries and every cookie request compares with the stored one.</summary>
[Migration(Version, "AddUserSessionGeneration")]
public sealed class AddUserSessionGeneration : StruoMigration
{
    public const long Version = 202612090000;

    private const string Users = "users";
    private const string Column = "sessiongeneration";

    public override void Up() =>
        Alter.Table(FrameworkTable(Users))
            .AddColumn(Column).AsInt64().NotNullable().WithDefaultValue(0);

    public override void Down() =>
        Delete.Column(Column).FromTable(FrameworkTable(Users));
}
