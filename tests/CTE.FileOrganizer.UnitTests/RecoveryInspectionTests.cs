using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class RecoveryInspectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private static JournalRun Run(JournalRunStatus status = JournalRunStatus.RecoveryRequired,
        string? error = "Unresolved operations require manual inspection.") =>
        new(Guid.NewGuid(), @"C:\Source", @"C:\Destination", ConflictPolicy.Skip, status, Now, Now,
            status == JournalRunStatus.RecoveryRequired ? JournalErrorCodes.RecoveryIncomplete : null, error);

    private static JournalOperation Operation(Guid runId, int sequence,
        JournalOperationStatus status = JournalOperationStatus.Pending, string? error = null) =>
        new(Guid.NewGuid(), runId, sequence, $@"C:\Source\file{sequence}.txt",
            $@"C:\Destination\Docs\file{sequence}.txt", "volume", $"file{sequence}", 10, Now, null,
            "Docs", status, Now, Now.AddMinutes(sequence), null, error);

    [Fact]
    public void Operations_are_ordered_by_sequence_and_statuses_are_counted()
    {
        var run = Run();
        var operations = new[]
        {
            Operation(run.RunId, 3, JournalOperationStatus.NotExecuted),
            Operation(run.RunId, 1, JournalOperationStatus.RecoveredCompleted),
            Operation(run.RunId, 2, JournalOperationStatus.Ambiguous, "Could not classify.")
        };

        var view = RecoveryInspection.Build(run, operations);

        Assert.Equal([1, 2, 3], view.Operations.Select(item => item.Sequence));
        Assert.Equal(1, view.Unresolved);
        Assert.Equal(1, view.Recovered);
        Assert.Equal(1, view.NotExecuted);
        Assert.True(view.NeedsAttention);
        Assert.Contains("1 operation(s)", view.Headline);
        Assert.Equal("Ambiguous — inspect manually", view.Operations[1].StatusText);
        Assert.Equal("Could not classify.", view.Operations[1].ErrorMessage);
        Assert.True(view.Operations[1].NeedsAttention);
        Assert.False(view.Operations[0].NeedsAttention);
    }

    [Fact]
    public void Pending_operations_are_unresolved()
    {
        var run = Run();
        var view = RecoveryInspection.Build(run, [Operation(run.RunId, 1)]);

        Assert.Equal(1, view.Unresolved);
        Assert.True(view.NeedsAttention);
    }

    [Fact]
    public void Reconciled_run_without_unresolved_operations_needs_no_attention()
    {
        var run = Run(JournalRunStatus.Reconciled, null);
        var view = RecoveryInspection.Build(run, [Operation(run.RunId, 1, JournalOperationStatus.NotExecuted)]);

        Assert.Equal(0, view.Unresolved);
        Assert.False(view.NeedsAttention);
        Assert.DoesNotContain("need manual inspection", view.Headline);
    }

    [Fact]
    public void Interrupted_run_needs_attention_even_without_unresolved_operations()
    {
        var run = Run(JournalRunStatus.Running, null);
        var view = RecoveryInspection.Build(run, []);

        Assert.True(view.NeedsAttention);
        Assert.Contains("interrupted", view.Headline, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Run_error_message_and_paths_are_preserved()
    {
        var run = Run();
        var view = RecoveryInspection.Build(run, []);

        Assert.Equal(run.ErrorMessage, view.ErrorMessage);
        Assert.Equal(run.SourceRoot, view.SourceRoot);
        Assert.Equal(run.DestinationRoot, view.DestinationRoot);
        Assert.Equal("Recovery required", view.StatusText);
    }

    [Theory]
    [InlineData(JournalRunStatus.Running, "Interrupted")]
    [InlineData(JournalRunStatus.Completed, "Completed")]
    [InlineData(JournalRunStatus.Cancelled, "Cancelled")]
    [InlineData(JournalRunStatus.Failed, "Failed")]
    [InlineData(JournalRunStatus.RecoveryRequired, "Recovery required")]
    [InlineData(JournalRunStatus.Reconciled, "Reconciled")]
    public void Run_statuses_have_plain_language_text(JournalRunStatus status, string expected) =>
        Assert.Equal(expected, RecoveryInspection.Describe(status));

    [Theory]
    [InlineData(JournalOperationStatus.Pending, "Pending")]
    [InlineData(JournalOperationStatus.Completed, "Completed")]
    [InlineData(JournalOperationStatus.Skipped, "Skipped")]
    [InlineData(JournalOperationStatus.Failed, "Failed")]
    [InlineData(JournalOperationStatus.NotExecuted, "Not executed")]
    [InlineData(JournalOperationStatus.RecoveredCompleted, "Recovered (destination present)")]
    [InlineData(JournalOperationStatus.Ambiguous, "Ambiguous — inspect manually")]
    public void Operation_statuses_have_plain_language_text(JournalOperationStatus status, string expected) =>
        Assert.Equal(expected, RecoveryInspection.Describe(status));

    [Fact]
    public void Undefined_status_falls_back_to_the_enum_name()
    {
        Assert.Equal("99", RecoveryInspection.Describe((JournalRunStatus)99));
        Assert.Equal("99", RecoveryInspection.Describe((JournalOperationStatus)99));
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => RecoveryInspection.Build(null!, []));
        Assert.Throws<ArgumentNullException>(() => RecoveryInspection.Build(Run(), null!));
    }
}
