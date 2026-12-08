using Microsoft.Extensions.Options;
using MySqlConnector;
using Struo.Application.Configuration;

namespace Struo.Infrastructure.Persistence;

/// <summary>
/// Fails startup for a MySQL or MariaDB connection string that turns on <c>UseAffectedRows</c>: an update
/// that changes no value must still count its row, which only the connector default (matched rows)
/// delivers. The string is parsed, never connected to, and the message names only keys. A string the
/// connector cannot parse is left to the connection itself, which reports it. The other database types
/// are not checked.
/// </summary>
internal sealed class DatabaseAffectedRowsValidator : IValidateOptions<DatabaseOptions>
{
    private const string ConnectionStringKey = $"{DatabaseOptions.SectionName}:{nameof(DatabaseOptions.ConnectionString)}";

    public ValidateOptionsResult Validate(string? name, DatabaseOptions options) =>
        options.DbType == StruoDbType.MySql && ReportsAffectedRows(options.ConnectionString)
            ? ValidateOptionsResult.Fail(
                $"{ConnectionStringKey} sets UseAffectedRows=true, but updates rely on the connector reporting " +
                "matched rows, so an update that changes no value is not mistaken for a missing row. Remove " +
                "UseAffectedRows or set it to false, for example with the environment variable " +
                $"{ConfigurationPlaceholders.EnvironmentVariable(ConnectionStringKey)}.")
            : ValidateOptionsResult.Success;

    private static bool ReportsAffectedRows(string connectionString)
    {
        try
        {
            return new MySqlConnectionStringBuilder(connectionString).UseAffectedRows;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return false;
        }
    }
}
