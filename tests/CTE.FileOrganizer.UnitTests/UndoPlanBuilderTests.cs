using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class UndoPlanBuilderTests
{
    private static readonly DirectoryIdentity SourceIdentity = new("VOL1", "SRCROOT");
    private static readonly DirectoryIdentity DestinationIdentity = new("VOL1", "DESTROOT");
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    private const string Hash = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

    [Fact]
    public void Reverse_plan_uses_completed_rows_in_descending_sequence()
    {
        var run = CompletedRun();
        var operations = new[]
        {
            Operation(1, @"C:\Source\a.txt", @"C:\Destination\Images\a.txt", JournalOperationStatus.Completed),
            Operation(2, @"C:\Source\b.txt", @"C:\Destination\Images\b.txt", JournalOperationStatus.Completed)
        };

        var plan = UndoPlanBuilder.Build(run, operations, SourceIdentity, DestinationIdentity, Now);

        Assert.Equal(2, plan.Eligible);
        Assert.Equal(0, plan.Skipped);
        Assert.Equal(2, plan.Review.Plan.Operations.Count);
        Assert.Equal(@"C:\Destination\Images\b.txt", plan.Review.Plan.Operations[0].Source.FullPath);
        Assert.Equal(@"C:\Source\b.txt", plan.Review.Plan.Operations[0].Destination);
        Assert.Equal(Hash, plan.Review.Plan.Operations[0].ExpectedSha256);
        Assert.Equal(@"C:\Destination\Images\a.txt", plan.Review.Plan.Operations[1].Source.FullPath);
        Assert.Equal(@"C:\Destination", plan.Review.Plan.SourceRoot);
        Assert.Equal(@"C:\Source", plan.Review.Plan.DestinationRoot);
    }

    [Theory]
    [InlineData(JournalOperationStatus.Pending)]
    [InlineData(JournalOperationStatus.Skipped)]
    [InlineData(JournalOperationStatus.Failed)]
    [InlineData(JournalOperationStatus.Ambiguous)]
    [InlineData(JournalOperationStatus.NotExecuted)]
    [InlineData(JournalOperationStatus.RecoveredCompleted)]
    public void Only_completed_rows_are_eligible(JournalOperationStatus status)
    {
        var plan = UndoPlanBuilder.Build(CompletedRun(),
            new[] { Operation(1, @"C:\Source\a.txt", @"C:\Destination\Images\a.txt", status) },
            SourceIdentity, DestinationIdentity, Now);

        Assert.Equal(0, plan.Eligible);
        Assert.Empty(plan.Review.Plan.Operations);
    }

    [Fact]
    public void Missing_or_invalid_hash_is_never_guessed()
    {
        var missing = Operation(1, @"C:\Source\a.txt", @"C:\Destination\Images\a.txt",
            JournalOperationStatus.Completed) with { Sha256 = null };
        var invalid = Operation(2, @"C:\Source\b.txt", @"C:\Destination\Images\b.txt",
            JournalOperationStatus.Completed) with { Sha256 = "abc" };

        var plan = UndoPlanBuilder.Build(CompletedRun(), new[] { missing, invalid },
            SourceIdentity, DestinationIdentity, Now);

        Assert.Equal(0, plan.Eligible);
        Assert.Equal(2, plan.Skipped);
    }

    [Fact]
    public void Rows_outside_the_recorded_roots_are_excluded()
    {
        var outsideOriginal = Operation(1, @"C:\Elsewhere\a.txt", @"C:\Destination\Images\a.txt",
            JournalOperationStatus.Completed);
        var outsideOrganized = Operation(2, @"C:\Source\b.txt", @"C:\Other\b.txt",
            JournalOperationStatus.Completed);

        var plan = UndoPlanBuilder.Build(CompletedRun(), new[] { outsideOriginal, outsideOrganized },
            SourceIdentity, DestinationIdentity, Now);

        Assert.Equal(0, plan.Eligible);
        Assert.Equal(2, plan.Skipped);
    }

    [Fact]
    public void Volume_mismatch_is_excluded()
    {
        var operation = Operation(1, @"C:\Source\a.txt", @"C:\Destination\Images\a.txt",
            JournalOperationStatus.Completed) with { SourceVolumeId = "OTHER" };

        var plan = UndoPlanBuilder.Build(CompletedRun(), new[] { operation }, SourceIdentity,
            DestinationIdentity, Now);

        Assert.Equal(0, plan.Eligible);
        Assert.Equal(1, plan.Skipped);
    }

    [Fact]
    public void Already_reversed_paths_are_excluded_from_a_repeated_undo()
    {
        var first = Operation(1, @"C:\Source\a.txt", @"C:\Destination\Images\a.txt",
            JournalOperationStatus.Completed);
        var second = Operation(2, @"C:\Source\b.txt", @"C:\Destination\Images\b.txt",
            JournalOperationStatus.Completed);
        var reversed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { first.OriginalPath };

        var plan = UndoPlanBuilder.Build(CompletedRun(), new[] { first, second }, reversed,
            SourceIdentity, DestinationIdentity, Now);

        Assert.Equal(1, plan.Eligible);
        var operation = Assert.Single(plan.Review.Plan.Operations);
        Assert.Equal(second.OriginalPath, operation.Destination);
        Assert.Equal(1, plan.Skipped);
    }

    [Fact]
    public void Non_completed_run_cannot_be_undone()
    {
        var run = CompletedRun() with { Status = JournalRunStatus.Cancelled };

        Assert.Throws<InvalidOperationException>(() => UndoPlanBuilder.Build(run,
            Array.Empty<JournalOperation>(), SourceIdentity, DestinationIdentity, Now));
    }

    [Fact]
    public void Undo_run_cannot_itself_be_undone()
    {
        var run = CompletedRun() with { UndoOfRunId = Guid.NewGuid() };

        Assert.Throws<InvalidOperationException>(() => UndoPlanBuilder.Build(run,
            Array.Empty<JournalOperation>(), SourceIdentity, DestinationIdentity, Now));
    }

    private static JournalRun CompletedRun() => new(Guid.NewGuid(), @"C:\Source", @"C:\Destination",
        ConflictPolicy.Skip, JournalRunStatus.Completed, Now, Now, null, null);

    private static JournalOperation Operation(int sequence, string original, string destination,
        JournalOperationStatus status) => new(Guid.NewGuid(), Guid.NewGuid(), sequence, original,
        destination, "VOL1", "FILE" + sequence, 10, Now, Hash, "Images", status, Now, Now, null, null);
}
