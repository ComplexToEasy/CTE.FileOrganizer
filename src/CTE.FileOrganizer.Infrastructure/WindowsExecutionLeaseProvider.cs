using System.Security.Cryptography;
using System.Text;
using CTE.FileOrganizer.Application;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Per-user execution/undo lease. A user-scoped named mutex rejects same-session contention and an
/// exclusively opened app-owned lock file covers separate sessions. The operating system releases
/// both on process termination, including a crash. No lease is granted if either step fails.
/// </summary>
public sealed class WindowsExecutionLeaseProvider : IExecutionLeaseProvider
{
    private readonly string lockFilePath;
    private readonly string mutexName;

    public WindowsExecutionLeaseProvider(string? lockFilePath = null, string? mutexName = null)
    {
        this.lockFilePath = lockFilePath ?? JournalLocations.DefaultLeasePath;
        this.mutexName = mutexName ?? DefaultMutexName();
    }

    public IExecutionLease? TryAcquire()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        string? directory;
        try
        {
            directory = Path.GetDirectoryName(lockFilePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(directory)) return null;
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   ArgumentException or NotSupportedException)
        {
            return null;
        }

        Mutex? mutex = null;
        var acquiredMutex = false;
        try
        {
            mutex = new Mutex(false, mutexName);
            try
            {
                acquiredMutex = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                acquiredMutex = true;
            }

            if (!acquiredMutex)
            {
                mutex.Dispose();
                return null;
            }

            FileStream? stream = null;
            try
            {
                stream = new FileStream(lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.None, 1, FileOptions.None);
                stream.SetLength(0);
                var owner = Encoding.UTF8.GetBytes(
                    $"pid={Environment.ProcessId}; utc={DateTimeOffset.UtcNow:O}\n");
                stream.Write(owner);
                stream.Flush(flushToDisk: true);
                return new Lease(mutex, stream);
            }
            catch
            {
                stream?.Dispose();
                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   WaitHandleCannotBeOpenedException or AbandonedMutexException)
        {
            if (acquiredMutex)
            {
                try { mutex?.ReleaseMutex(); }
                catch (ApplicationException) { }
            }
            mutex?.Dispose();
            return null;
        }
    }

    private static string DefaultMutexName()
    {
        var user = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName)));
        return $@"Local\CTE.FileOrganizer.Execution.{user[..16]}";
    }

    private sealed class Lease(Mutex mutex, FileStream stream) : IExecutionLease
    {
        private bool held = true;

        public bool IsHeld => held;

        public void Dispose()
        {
            if (!held) return;
            held = false;
            stream.Dispose();
            try { mutex.ReleaseMutex(); }
            catch (ApplicationException) { }
            mutex.Dispose();
        }
    }
}
