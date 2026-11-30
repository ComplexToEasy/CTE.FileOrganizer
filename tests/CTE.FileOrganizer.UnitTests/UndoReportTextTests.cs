using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class UndoReportTextTests
{
    [Fact]
    public void Completed_undo_reports_exact_counts_and_leftovers()
    {
        var report = new UndoReport(Guid.NewGuid(),
            new(null, JournalRunStatus.Completed, 2, 1, 0, false, false), 2, 3);

        var text = UndoReportText.Describe(report);

        Assert.Equal("Undo finished: 2 moved back, 1 skipped, 0 failed. " +
                     "3 record(s) could not be undone and were left in place.", text);
    }

    [Fact]
    public void Recovery_required_never_claims_success()
    {
        var report = new UndoReport(null,
            new(null, JournalRunStatus.RecoveryRequired, 1, 0, 0, true, false), 1, 0);

        var text = UndoReportText.Describe(report);

        Assert.StartsWith("Stopped:", text, StringComparison.Ordinal);
        Assert.Contains("Manual recovery is required", text, StringComparison.Ordinal);
        Assert.DoesNotContain("finished", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Root_change_and_cancellation_are_reported_honestly()
    {
        var changed = new UndoReport(null,
            new(null, JournalRunStatus.Failed, 1, 0, 0, false, false) { RootChanged = true }, 1, 0);
        var cancelled = new UndoReport(null,
            new(null, JournalRunStatus.Cancelled, 1, 0, 0, false, true), 1, 0);

        Assert.Contains("folders changed", UndoReportText.Describe(changed), StringComparison.Ordinal);
        Assert.StartsWith("Undo was cancelled", UndoReportText.Describe(cancelled), StringComparison.Ordinal);
    }

    [Fact]
    public void Null_report_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => UndoReportText.Describe(null!));
    }
}
