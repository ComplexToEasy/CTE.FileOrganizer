using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Infrastructure;

// Test-only helper: a second process that tries the real Windows execution lease.
// Usage: CTE.FileOrganizer.LeaseProbe <lockFile> <mutexName> <holdMilliseconds>
if (args.Length != 3 || !int.TryParse(args[2], out var holdMilliseconds) || holdMilliseconds < 0)
{
    Console.Error.WriteLine("usage: CTE.FileOrganizer.LeaseProbe <lockFile> <mutexName> <holdMilliseconds>");
    return 2;
}

var provider = new WindowsExecutionLeaseProvider(args[0], args[1]);
using var lease = provider.TryAcquire();
if (lease is null)
{
    Console.Out.WriteLine("DENIED");
    Console.Out.Flush();
    return 0;
}

Console.Out.WriteLine("ACQUIRED");
Console.Out.Flush();

if (holdMilliseconds > 0)
{
    try
    {
        await Task.Delay(holdMilliseconds);
    }
    catch (OperationCanceledException)
    {
        // Ctrl+C or test teardown: fall through to release.
    }
}

Console.Out.WriteLine("RELEASED");
Console.Out.Flush();
return 0;
