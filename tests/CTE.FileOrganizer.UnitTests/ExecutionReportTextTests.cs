using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class ExecutionReportTextTests
{
    [Fact]
    public void Completed_run_reports_exact_counts()
    {
        var text = ExecutionReportText.Describe(new(null, JournalRunStatus.Completed, 3, 2, 1, false, false));

        Assert.Equal("Finished: 3 moved, 2 skipped, 1 failed.", text);
    }

    [Fact]
    public void Recovery_required_never_claims_success()
    {
        var text = ExecutionReportText.Describe(new(null, JournalRunStatus.RecoveryRequired, 1, 0, 0, true, false));

        Assert.StartsWith("Stopped:", text, StringComparison.Ordinal);
        Assert.Contains("Manual recovery is required", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Finished", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Root_change_reports_the_stop_and_rescan_requirement()
    {
        var report = new ExecutionReport(null, JournalRunStatus.Failed, 1, 0, 0, false, false)
        {
            RootChanged = true
        };

        var text = ExecutionReportText.Describe(report);

        Assert.Contains("reviewed folders changed", text, StringComparison.Ordinal);
        Assert.Contains("Scan again", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancellation_reports_the_partial_counts()
    {
        var text = ExecutionReportText.Describe(new(null, JournalRunStatus.Cancelled, 2, 1, 0, false, true));

        Assert.Equal("Cancelled after 2 moved, 1 skipped, 0 failed. Scan again to continue.", text);
    }

    [Fact]
    public void Null_report_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => ExecutionReportText.Describe(null!));
    }
}
