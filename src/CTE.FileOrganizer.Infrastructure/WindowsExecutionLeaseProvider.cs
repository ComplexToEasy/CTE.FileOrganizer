using System.Security.Cryptography;
using System.Text;
using CTE.FileOrganizer.Application;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Per-user execution/undo lease. A user-scoped named mutex rejects same-session contention and an
/// exclusively opened app-owned lock file covers separate sessions. The mutex is owned by a
/// dedicated background thread for the lifetime of the lease, so it does not depend on the
/// lifetime of the thread that requested it. The operating system releases both guards on process
/// termination, including a crash. No lease is granted if either guard fails.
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
        Thread? owner = null;
        ManualResetEventSlim? ready = null;
        ManualResetEventSlim? stop = null;
        var state = new AcquisitionState();
        try
        {
            mutex = new Mutex(false, mutexName);
            ready = new ManualResetEventSlim(false);
            stop = new ManualResetEventSlim(false);
            var heldMutex = mutex;
            var acquisitionReady = ready;
            var releaseSignal = stop;
            owner = new Thread(() => HoldMutex(heldMutex, acquisitionReady, releaseSignal, state))
            {
                IsBackground = true,
                Name = "CTE.FileOrganizer execution lease"
            };
            owner.Start();
            ready.Wait();
            ready.Dispose();
            ready = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   WaitHandleCannotBeOpenedException or ThreadStateException or
                                   OutOfMemoryException)
        {
            ReleaseAndJoin(stop, owner);
            mutex?.Dispose();
            ready?.Dispose();
            stop?.Dispose();
            return null;
        }

        if (!state.Owns)
        {
            ReleaseAndJoin(stop, owner);
            mutex?.Dispose();
            stop?.Dispose();
            return null;
        }

        FileStream? stream = null;
        try
        {
            stream = new FileStream(lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1, FileOptions.None);
            stream.SetLength(0);
            var ownerText = Encoding.UTF8.GetBytes(
                $"pid={Environment.ProcessId}; utc={DateTimeOffset.UtcNow:O}\n");
            stream.Write(ownerText);
            stream.Flush(flushToDisk: true);
            return new Lease(mutex, stream, owner, stop);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   ArgumentException or NotSupportedException)
        {
            // The lock file is held by another process or session, or the app-owned path is
            // unusable. Fail closed: no lease is granted and no exception escapes.
            stream?.Dispose();
            ReleaseAndJoin(stop, owner);
            mutex?.Dispose();
            stop?.Dispose();
            return null;
        }
        catch
        {
            stream?.Dispose();
            ReleaseAndJoin(stop, owner);
            mutex?.Dispose();
            stop?.Dispose();
            throw;
        }
    }

    private static void HoldMutex(Mutex mutex, ManualResetEventSlim ready,
        ManualResetEventSlim stop, AcquisitionState state)
    {
        try
        {
            try
            {
                state.Owns = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                state.Owns = true;
            }
        }
        catch
        {
            state.Owns = false;
        }
        finally
        {
            ready.Set();
        }

        if (!state.Owns) return;

        stop.Wait();
        try
        {
            mutex.ReleaseMutex();
        }
        catch (ApplicationException) { }
        catch (ObjectDisposedException) { }
    }

    private static void ReleaseAndJoin(ManualResetEventSlim? stop, Thread? owner)
    {
        stop?.Set();
        if (owner is null || !owner.IsAlive) return;
        try { owner.Join(TimeSpan.FromSeconds(5)); }
        catch (ThreadStateException) { }
    }

    private static string DefaultMutexName()
    {
        var user = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName)));
        return $@"Local\CTE.FileOrganizer.Execution.{user[..16]}";
    }

    private sealed class AcquisitionState
    {
        public bool Owns;
    }

    private sealed class Lease(Mutex mutex, FileStream stream, Thread owner,
        ManualResetEventSlim stop) : IExecutionLease
    {
        private bool held = true;

        public bool IsHeld => held;

        public void Dispose()
        {
            if (!held) return;
            held = false;
            stream.Dispose();
            stop.Set();
            var joined = false;
            try { joined = owner.Join(TimeSpan.FromSeconds(5)); }
            catch (ThreadStateException) { }
            if (!joined) return;
            mutex.Dispose();
            stop.Dispose();
        }
    }
}
