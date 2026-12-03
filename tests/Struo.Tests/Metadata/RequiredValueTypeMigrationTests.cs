using AwesomeAssertions;
using FluentMigrator.Expressions;
using FluentMigrator.Model;
using FluentMigrator.Runner.Generators.SQLite;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Domain.Metadata;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Migrations.Schema;
using Struo.Infrastructure.Persistence;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Metadata;

// What declaring a Required value-type field nullable does to its column: the column is nullable, a database
// whose column is still NOT NULL is a schema error until a migration makes it nullable, and the declaration
// cannot keep the column NOT NULL.
public sealed class RequiredValueTypeMigrationTests : IDisposable
{
    [SugarTable("rvm_weight")]
    [CmsCollection("Weight before", Name = "rvmWeightBefore")]
    public sealed class WeightBefore
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Weight", Interface = FieldInterface.Number)] public int Weight { get; set; }
    }

    [SugarTable("rvm_weight")]
    [CmsCollection("Weight after", Name = "rvmWeightAfter")]
    public sealed class WeightAfter
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [CmsField(Label = "Weight", Interface = FieldInterface.Number, Required = true)] public int? Weight { get; set; }
    }

    [CmsCollection("Weight kept not null", Name = "rvmWeightKept")]
    public sealed class WeightKeptNotNull
    {
        [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }
        [SugarColumn(IsNullable = false)]
        [CmsField(Label = "Weight", Interface = FieldInterface.Number, Required = true)] public int? Weight { get; set; }
    }

    private readonly ITestDatabase _database = TestBackend.CreateUnitDatabase();

    public void Dispose() => _database.Dispose();

    private ISqlSugarClient Client(string prefix) => SqlSugarClientFactory.Create(
        _database.Options(prefix), new TestCurrentUserAccessor(Guid.Empty));

    [Fact]
    public void A_nullable_required_field_expects_a_nullable_column_and_a_non_nullable_one_a_not_null_column()
    {
        var db = Client("rvma_");

        var after = EntitySchemaReader.Read(db, typeof(WeightAfter)).Columns.Single(c => c.Name == "weight");
        var before = EntitySchemaReader.Read(db, typeof(WeightBefore)).Columns.Single(c => c.Name == "weight");

        after.IsNullable.Should().BeTrue();
        before.IsNullable.Should().BeFalse();
    }

    [Fact]
    public void A_database_whose_column_is_still_not_null_is_a_schema_error_after_the_declaration_changes()
    {
        var db = Client("rvmb_");
        db.CodeFirst.InitTables<WeightBefore>();

        var report = SchemaChecker.Check(db, _database.DbType, [typeof(WeightAfter)]);

        report.GetErrors().Should().ContainSingle(f => f.Kind == FindingKind.NullabilityMismatch && f.Column == "weight");
    }

    [Fact]
    public void The_declaration_cannot_keep_the_column_not_null()
    {
        var act = () => MetadataScanner.ScanTypes([typeof(WeightKeptNotNull)]);

        act.Should().Throw<MetadataException>().Which.Message.Should().Contain(
            "is nullable but declares [SugarColumn(IsNullable = false)], and a nullable property always gets a nullable column");
    }

    [Fact]
    public void The_sqlite_migration_generator_refuses_to_alter_a_column()
    {
        var expression = new AlterColumnExpression
        {
            TableName = "rvm_weight",
            Column = new ColumnDefinition { Name = "weight", Type = System.Data.DbType.Int32, IsNullable = true, ModificationType = ColumnModificationType.Alter },
        };

        var act = () => new SQLiteGenerator().Generate(expression);

        act.Should().Throw<Exception>().Which.Message.Should().Be("SQLite does not support alter column");
    }
}
