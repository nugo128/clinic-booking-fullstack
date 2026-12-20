using Microsoft.Extensions.Logging;

namespace Clinic.Infrastructure;

/// <summary>Source-generated log messages (no boxing, no work when the level is off).</summary>
internal static partial class Log
{
    [LoggerMessage(1001, LogLevel.Warning, "Data file {File} is unreadable; starting empty")]
    public static partial void DataFileUnreadable(ILogger logger, Exception ex, string file);

    [LoggerMessage(1002, LogLevel.Information, "Seeded sample clinic for {Today}")]
    public static partial void Seeded(ILogger logger, DateOnly today);
}
