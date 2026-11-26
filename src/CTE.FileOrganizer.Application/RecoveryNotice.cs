namespace CTE.FileOrganizer.Application;

/// <summary>
/// Converts a read-only reconciliation report into a short, path-free user notice. It never reports
/// success as a file move: reconciliation only inspects and updates the journal.
/// </summary>
public static class RecoveryNotice
{
    public static string? From(ReconciliationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.RequiresManualInspection)
        {
            var unresolved = report.Runs.Sum(run => run.Pending + run.Ambiguous);
            return unresolved switch
            {
                0 => "Startup recovery found an unfinished run that requires manual inspection. Nothing was moved.",
                1 => "Startup recovery found 1 operation that requires manual inspection. Nothing was moved.",
                _ => $"Startup recovery found {unresolved} operations that require manual inspection. Nothing was moved."
            };
        }

        return report.Runs.Count switch
        {
            0 => null,
            1 => "Startup recovery reconciled 1 unfinished run. Nothing was moved.",
            _ => $"Startup recovery reconciled {report.Runs.Count} unfinished runs. Nothing was moved."
        };
    }
}
