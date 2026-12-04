using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Formatting.Compact;
using Struo.Application.Configuration;

namespace Struo.Api.Hosting;

/// <summary>
/// Builds the host's Serilog configuration: levels and any extra sink from <c>Serilog:*</c>, the
/// Console and File sinks from <c>Struo:Logging</c> (<see cref="LoggingOptions"/>).
/// </summary>
internal static class StruoCmsLogging
{
    internal const string ConsoleOutputTemplate =
        "[{Timestamp:HH:mm:ss} {Level:u3}] {TraceId} {Message:lj} <s:{SourceContext}>{NewLine}{Exception}";

    internal const string FileOutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {TraceId} {Message:lj}{NewLine}{Exception}";

    internal const string DefaultLogDirectory = "logs";

    private const string FileName = "struo-.log";

    /// <summary>
    /// Applies <c>Serilog:*</c> and the services' enrichers first, so a sink under <c>Serilog:WriteTo</c>
    /// loads, then adds the Console and File sinks the options ask for. <paramref name="logDirectory"/> is
    /// the directory the File sink writes into; the host passes <see cref="ResolveLogDirectory"/>.
    /// </summary>
    internal static LoggerConfiguration Configure(
        LoggerConfiguration logger,
        IConfiguration configuration,
        IServiceProvider services,
        string logDirectory)
    {
        var options = configuration.GetSection(LoggingOptions.SectionName).Get<LoggingOptions>() ?? new LoggingOptions();

        // The binder turns a number into an enum value without checking it is a member.
        if (!Enum.IsDefined(options.ConsoleFormat))
            throw new InvalidOperationException(
                $"{LoggingOptions.SectionName}:ConsoleFormat must be one of: {string.Join(", ", Enum.GetNames<ConsoleLogFormat>())}.");

        ValidateRollingKeys(options);

        logger.ReadFrom.Configuration(configuration).ReadFrom.Services(services);

        if (options.ConsoleEnabled)
        {
            if (options.ConsoleFormat == ConsoleLogFormat.Json)
                logger.WriteTo.Console(new RenderedCompactJsonFormatter());
            else
                logger.WriteTo.Console(outputTemplate: ConsoleOutputTemplate);
        }

        if (options.FileEnabled)
        {
            logger.WriteTo.File(
                System.IO.Path.Combine(logDirectory, FileName),
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: options.FileSizeLimitBytes,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: options.RetainedFileCountLimit,
                shared: true,
                outputTemplate: FileOutputTemplate);
        }

        return logger;
    }

    /// <summary>The directory of the file sink: <see cref="DefaultLogDirectory"/> under the content root.</summary>
    internal static string ResolveLogDirectory(string contentRootPath) =>
        ContentRootPaths.Resolve(DefaultLogDirectory, contentRootPath);

    private static void ValidateRollingKeys(LoggingOptions options)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true))
            throw new InvalidOperationException(string.Join(" ", results.Select(r => r.ErrorMessage)));
    }
}
