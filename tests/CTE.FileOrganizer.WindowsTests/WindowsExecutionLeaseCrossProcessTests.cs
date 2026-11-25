using System.Diagnostics;
using System.Globalization;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>
/// Real cross-process lease tests. Each test drives the built LeaseProbe executable so the
/// exclusive lock file and the named mutex are exercised across actual process boundaries.
/// Every test uses its own temporary lock directory and mutex name.
/// </summary>
public sealed class WindowsExecutionLeaseCrossProcessTests
{
    [Fact]
    public async Task A_second_process_is_rejected_by_the_exclusive_lock_file()
    {
        using var fixture = new LeaseFixture();
        using var held = fixture.Acquire();
        Assert.NotNull(held);

        // Same lock file, different mutex name isolates the lock-file guard.
        using var probe = StartProbe(fixture.LockFile, UniqueMutexName(), holdMilliseconds: 0);
        Assert.Equal("DENIED", await ReadLineAsync(probe));
        await WaitForExitAsync(probe);
    }

    [Fact]
    public async Task A_second_process_is_rejected_by_the_named_mutex()
    {
        using var fixture = new LeaseFixture();
        using var held = fixture.Acquire();
        Assert.NotNull(held);

        // Same mutex name, different lock file isolates the mutex guard.
        using var probe = StartProbe(Path.Combine(fixture.Root, "other", "execution.lease"),
            fixture.MutexName, holdMilliseconds: 0);
        Assert.Equal("DENIED", await ReadLineAsync(probe));
        await WaitForExitAsync(probe);
    }

    [Fact]
    public async Task A_process_holding_the_lease_blocks_this_process_until_it_exits()
    {
        using var fixture = new LeaseFixture();
        using var probe = StartProbe(fixture.LockFile, fixture.MutexName, holdMilliseconds: 60_000);
        Assert.Equal("ACQUIRED", await ReadLineAsync(probe));

        Assert.Null(fixture.Provider.TryAcquire());

        // Killing the probe simulates a crash: the operating system must release both guards.
        Kill(probe);
        await WaitForExitAsync(probe);

        IExecutionLease? reacquired = null;
        for (var attempt = 0; attempt < 50 && reacquired is null; attempt++)
        {
            reacquired = fixture.Acquire();
            if (reacquired is null) await Task.Delay(100);
        }
        using var lease = reacquired;
        Assert.NotNull(lease);
        Assert.True(lease.IsHeld);
    }

    [Fact]
    public async Task Concurrent_processes_allow_exactly_one_lease_holder()
    {
        using var fixture = new LeaseFixture();
        var probes = Enumerable.Range(0, 4)
            .Select(_ => StartProbe(fixture.LockFile, fixture.MutexName, holdMilliseconds: 20_000))
            .ToList();
        try
        {
            var results = new List<string>(probes.Count);
            foreach (var probe in probes) results.Add(await ReadLineAsync(probe));

            Assert.Equal(1, results.Count(result => result == "ACQUIRED"));
            Assert.Equal(probes.Count - 1, results.Count(result => result == "DENIED"));
        }
        finally
        {
            foreach (var probe in probes)
            {
                Kill(probe);
                probe.Dispose();
            }
        }
    }

    private static Process StartProbe(string lockFile, string mutexName, int holdMilliseconds)
    {
        var path = LeaseProbePath();
        Assert.True(File.Exists(path), $"The lease probe was not built at '{path}'.");
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(path)!
        };
        start.ArgumentList.Add(lockFile);
        start.ArgumentList.Add(mutexName);
        start.ArgumentList.Add(holdMilliseconds.ToString(CultureInfo.InvariantCulture));
        return Process.Start(start) ??
            throw new InvalidOperationException("Failed to start the lease probe process.");
    }

    private static async Task<string> ReadLineAsync(Process process)
    {
        var read = process.StandardOutput.ReadLineAsync();
        var completed = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(30)));
        if (!ReferenceEquals(completed, read))
        {
            Kill(process);
            throw new TimeoutException("The lease probe did not report a result within 30 seconds.");
        }

        var line = await read;
        Assert.False(string.IsNullOrWhiteSpace(line),
            "The lease probe closed its output before reporting a result.");
        return line!;
    }

    private static async Task WaitForExitAsync(Process process)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            throw new TimeoutException("The lease probe did not exit within 30 seconds.");
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private static string LeaseProbePath()
    {
        var testDirectory = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = testDirectory.Parent?.Name ?? "Release";
        var root = testDirectory;
        while (root is not null &&
               !File.Exists(Path.Combine(root.FullName, "CTE.FileOrganizer.sln")))
        {
            root = root.Parent;
        }
        Assert.NotNull(root);
        return Path.Combine(root!.FullName, "tests", "CTE.FileOrganizer.LeaseProbe", "bin",
            configuration, "net10.0", "CTE.FileOrganizer.LeaseProbe.exe");
    }

    private static string CreateFixture()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void DeleteFixture(string folder)
    {
        try { Directory.Delete(folder, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string UniqueMutexName() =>
        $@"Local\CTE.FileOrganizer.Tests.{Guid.NewGuid():N}";

    private sealed class LeaseFixture : IDisposable
    {
        private readonly string root = CreateFixture();

        public LeaseFixture()
        {
            LockFile = Path.Combine(root, "state", "execution.lease");
            MutexName = UniqueMutexName();
            Provider = new WindowsExecutionLeaseProvider(LockFile, MutexName);
        }

        public string Root => root;
        public string LockFile { get; }
        public string MutexName { get; }
        public WindowsExecutionLeaseProvider Provider { get; }

        public IExecutionLease? Acquire() => Provider.TryAcquire();

        public void Dispose() => DeleteFixture(root);
    }
}
