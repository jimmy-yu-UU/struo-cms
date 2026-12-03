using System.ComponentModel.DataAnnotations;

namespace Struo.Application.Configuration;

/// <summary>How the Console sink formats an event.</summary>
public enum ConsoleLogFormat
{
    /// <summary>One human-readable line per event.</summary>
    Text,

    /// <summary>One compact JSON object per event (<c>RenderedCompactJsonFormatter</c>).</summary>
    Json,
}

/// <summary>
/// The two built-in Serilog sinks, added in code from <c>Struo:Logging</c>. A sink a deployer adds under
/// <c>Serilog:WriteTo</c> loads on top of these.
/// </summary>
public sealed class LoggingOptions
{
    public const string SectionName = "Struo:Logging";

    /// <summary>
    /// Whether the Console sink is added. Default <c>true</c>; a fork that turns both built-in sinks off
    /// keeps its own under <c>Serilog:WriteTo</c>.
    /// </summary>
    public bool ConsoleEnabled { get; set; } = true;

    /// <summary><c>Text</c> (the default) or <c>Json</c>; matched ignoring case, any other value, an undefined number such as <c>5</c> included, fails startup.</summary>
    public ConsoleLogFormat ConsoleFormat { get; set; } = ConsoleLogFormat.Text;

    /// <summary>
    /// Whether the rolling file sink (<c>logs/struo-.log</c>, one file per day plus one per size limit reached, shared between processes)
    /// is added. Default <c>true</c>.
    /// </summary>
    public bool FileEnabled { get; set; } = true;

    /// <summary>
    /// Size in bytes at which the file sink starts a new file within the same day (<c>struo-20260101_001.log</c>
    /// and so on). Range 1048576 (1 MiB) to 10737418240 (10 GiB). Default 1073741824 (1 GiB).
    /// </summary>
    [Range(1048576L, 10737418240L,
        ErrorMessage = "Struo:Logging:FileSizeLimitBytes (env Struo__Logging__FileSizeLimitBytes) must be between 1048576 and 10737418240.")]
    public long FileSizeLimitBytes { get; set; } = 1073741824L;

    /// <summary>
    /// How many log files the sink keeps, the current one and the size-rolled ones of a day included; older
    /// files are deleted when a new file starts. Range 2-3650, so a second process appending to the shared
    /// sink never has its file deleted by the first. Default 31.
    /// </summary>
    [Range(2, 3650,
        ErrorMessage = "Struo:Logging:RetainedFileCountLimit (env Struo__Logging__RetainedFileCountLimit) must be between 2 and 3650.")]
    public int RetainedFileCountLimit { get; set; } = 31;
}
