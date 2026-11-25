using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>
/// Isolated tests for the single execution/undo lease. Every test uses its own temporary lock file
/// and its own mutex name so tests cannot interfere with each other or with a running application.
/// </summary>
public sealed class WindowsExecutionLeaseProviderTests
{
    [Fact]
    public void A_second_lease_on_the_same_thread_is_rejected()
    {
        using var fixture = new LeaseFixture();
        using var first = fixture.Acquire();
        Assert.NotNull(first);
        Assert.True(first.IsHeld);

        Assert.Null(fixture.Provider.TryAcquire());
        Assert.True(first.IsHeld);
    }

    [Fact]
    public async Task A_second_lease_from_another_thread_and_provider_is_rejected()
    {
        using var fixture = new LeaseFixture();
        using var first = fixture.Acquire();
        Assert.NotNull(first);

        var second = await Task.Run(() => new WindowsExecutionLeaseProvider(fixture.LockFile,
            fixture.MutexName + ".other").TryAcquire());

        Assert.Null(second);
    }

    [Fact]
    public void Releasing_the_lease_allows_a_new_acquisition()
    {
        using var fixture = new LeaseFixture();
        var first = fixture.Acquire();
        Assert.NotNull(first);
        first.Dispose();
        Assert.False(first.IsHeld);

        using var second = fixture.Acquire();
        Assert.NotNull(second);
        Assert.True(second.IsHeld);
    }

    [Fact]
    public void Dispose_is_idempotent()
    {
        using var fixture = new LeaseFixture();
        var lease = fixture.Acquire();
        Assert.NotNull(lease);
        lease.Dispose();
        lease.Dispose();
        Assert.False(lease.IsHeld);
        using var again = fixture.Acquire();
        Assert.NotNull(again);
    }

    [Fact]
    public void Acquisition_creates_the_lock_directory_and_file()
    {
        using var fixture = new LeaseFixture();
        Assert.False(Directory.Exists(fixture.LockDirectory));
        using var lease = fixture.Acquire();
        Assert.NotNull(lease);
        Assert.True(File.Exists(fixture.LockFile));
    }

    [Fact]
    public void An_unusable_lock_directory_fails_closed()
    {
        var root = CreateFixture();
        try
        {
            var file = Path.Combine(root, "not-a-directory.txt");
            File.WriteAllText(file, "synthetic");
            var provider = new WindowsExecutionLeaseProvider(Path.Combine(file, "lease.lock"),
                UniqueMutexName());
            Assert.Null(provider.TryAcquire());
        }
        finally { DeleteFixture(root); }
    }

    [Fact]
    public void A_lock_path_without_a_directory_fails_closed()
    {
        var provider = new WindowsExecutionLeaseProvider("lease.lock", UniqueMutexName());
        Assert.Null(provider.TryAcquire());
    }

    [Fact]
    public void The_default_lease_path_is_app_owned_and_next_to_the_journal()
    {
        var expected = JournalLocations.DefaultLeasePath;
        Assert.Equal(JournalLocations.DefaultDatabasePath + ".lease", expected);
        Assert.True(Path.IsPathFullyQualified(expected));
        Assert.Contains("ComplexToEasy", expected);
        Assert.Contains("CTEFileOrganizer", expected);
        Assert.EndsWith("journal.db.lease", expected, StringComparison.OrdinalIgnoreCase);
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

    private static string UniqueMutexName() => $@"Local\CTE.FileOrganizer.Tests.{Guid.NewGuid():N}";

    private sealed class LeaseFixture : IDisposable
    {
        private readonly string root = CreateFixture();

        public LeaseFixture()
        {
            LockDirectory = Path.Combine(root, "state");
            LockFile = Path.Combine(LockDirectory, "execution.lease");
            MutexName = UniqueMutexName();
            Provider = new WindowsExecutionLeaseProvider(LockFile, MutexName);
        }

        public string LockDirectory { get; }
        public string LockFile { get; }
        public string MutexName { get; }
        public WindowsExecutionLeaseProvider Provider { get; }

        public IExecutionLease? Acquire() => Provider.TryAcquire();

        public void Dispose() => DeleteFixture(root);
    }
}
