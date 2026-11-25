using CTE.FileOrganizer.Application;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>Local UTC clock for planning; no network or time-zone mutation.</summary>
public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
