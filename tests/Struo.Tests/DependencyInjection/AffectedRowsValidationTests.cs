using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Struo.Application.Configuration;
using Struo.Infrastructure.DependencyInjection;
using Struo.Infrastructure.Persistence;
using Xunit;

namespace Struo.Tests.DependencyInjection;

// An update path relies on MySQL and MariaDB reporting matched rows, so a connection string that turns
// affected-rows reporting on stops startup. Only the string is parsed; nothing connects.
public sealed class AffectedRowsValidationTests
{
    private const string UserName = "app-user-77";

    private static ValidateOptionsResult Validate(StruoDbType dbType, string connectionString) =>
        new DatabaseAffectedRowsValidator().Validate(
            null, new DatabaseOptions { DbType = dbType, ConnectionString = connectionString });

    [Theory]
    [InlineData("Server=db.internal;Database=cms;User Id=app-user-77;UseAffectedRows=true")]
    [InlineData("Server=db.internal;Database=cms;User Id=app-user-77;Use Affected Rows=True")]
    [InlineData("server=db.internal;uid=app-user-77;useaffectedrows=true;database=cms")]
    public void MySql_or_MariaDB_with_affected_rows_on_fails_naming_keys_and_not_the_string(string connectionString)
    {
        var result = Validate(StruoDbType.MySql, connectionString);

        result.Failed.Should().BeTrue();
        var message = result.FailureMessage!;
        message.Should().Contain("Database:ConnectionString").And.Contain("UseAffectedRows")
            .And.Contain("Database__ConnectionString").And.Contain("matched");
        message.Should().NotContain("db.internal").And.NotContain(UserName).And.NotContain("cms");
    }

    [Theory]
    [InlineData("Server=db.internal;Database=cms;UseAffectedRows=false")]
    [InlineData("Server=db.internal;Database=cms")]
    [InlineData("Server=db.internal;Database=cms;SslMode=Required")]
    public void MySql_or_MariaDB_with_affected_rows_off_or_absent_passes(string connectionString) =>
        Validate(StruoDbType.MySql, connectionString).Succeeded.Should().BeTrue();

    [Theory]
    [InlineData(StruoDbType.PostgreSQL)]
    [InlineData(StruoDbType.SqlServer)]
    [InlineData(StruoDbType.Sqlite)]
    [InlineData(StruoDbType.Oracle)]
    public void Another_database_type_is_not_checked(StruoDbType dbType) =>
        Validate(dbType, "Host=db.internal;Database=cms;UseAffectedRows=true").Succeeded.Should().BeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("not a connection string")]
    [InlineData("UseAffectedRows=maybe;Server=x")]
    public void A_string_the_connector_cannot_parse_is_left_to_the_existing_failure_path(string connectionString) =>
        Validate(StruoDbType.MySql, connectionString).Succeeded.Should().BeTrue();

    [Fact]
    public void Materializing_the_registered_options_fails_for_MySql_with_affected_rows_on()
    {
        var settings = new Dictionary<string, string?>
        {
            ["Database:DbType"] = "MySql",
            ["Database:ConnectionString"] = "Server=db.internal;Database=cms;UseAffectedRows=true",
        };
        using var provider = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .AddStruoInfrastructure()
            .BuildServiceProvider();

        var act = () => provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle(f => f.Contains("UseAffectedRows"));
    }
}
