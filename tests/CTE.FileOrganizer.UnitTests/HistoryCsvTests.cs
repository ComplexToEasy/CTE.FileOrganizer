using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class HistoryCsvTests
{
    [Theory]
    [InlineData("=cmd", "\"'=cmd\"")]
    [InlineData("+1", "\"'+1\"")]
    [InlineData("-2", "\"'-2\"")]
    [InlineData("@name", "\"'@name\"")]
    [InlineData("\tformula", "\"'\tformula\"")]
    [InlineData("\rformula", "\"'\rformula\"")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    [InlineData("", "\"\"")]
    public void Cells_are_quoted_and_formula_prefixes_are_neutralized(string input, string expected) =>
        Assert.Equal(expected, HistoryCsv.Cell(input));

    [Fact]
    public void Format_writes_one_row_per_operation_and_one_row_for_an_empty_run()
    {
        var firstRun = NewRun(@"C:\Source", @"C:\Destination");
        var secondRun = NewRun(@"C:\Other", @"C:\Output");
        var operationOne = NewOperation(firstRun.Run.RunId, 1, @"C:\Source\a,b.txt",
            "=cmd|' /C calc'!A0");
        var operationTwo = NewOperation(firstRun.Run.RunId, 2, @"C:\Source\quote\""name"".txt",
            "plain");
        var csv = HistoryCsv.Format(new[]
        {
            new HistoryCsvRun(firstRun, new[] { operationTwo, operationOne }),
            new HistoryCsvRun(secondRun, Array.Empty<JournalOperation>())
        });

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(HistoryCsv.Header, lines[0]);
        Assert.Equal(4, lines.Length);
        Assert.Contains("\"C:\\Source\\a,b.txt\"", lines[1]);
        Assert.Contains("\"'=cmd|' /C calc'!A0\"", lines[1]);
        Assert.Contains("\"1\"", lines[1]);
        Assert.Contains("\"C:\\Source\\quote\\\"\"name\"\".txt\"", lines[2]);
        Assert.Contains("\"2\"", lines[2]);
        Assert.StartsWith("\"" + secondRun.Run.RunId.ToString("D") + "\"", lines[3]);
    }

    [Fact]
    public void Format_includes_utc_timestamps_and_error_metadata()
    {
        var run = NewRun(@"C:\Source", @"C:\Destination");
        var operation = NewOperation(run.Run.RunId, 1, @"C:\Source\a.txt", @"C:\Destination\a.txt");
        var csv = HistoryCsv.Format(new[] { new HistoryCsvRun(run, new[] { operation }) });

        Assert.Contains(run.Run.CreatedUtc.ToString("O"), csv);
        Assert.Contains(operation.CreatedUtc.ToString("O"), csv);
        Assert.Contains(operation.UpdatedUtc.ToString("O"), csv);
        Assert.Contains("RecoveryRequired", csv);
        Assert.Contains("Synthetic run error", csv);
    }

    private static JournalRunSummary NewRun(string source, string destination) => new(
        new JournalRun(Guid.NewGuid(), source, destination, ConflictPolicy.Skip,
            JournalRunStatus.RecoveryRequired, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            7, "Synthetic run error"), 2, 1, 0, 0, 1, 0, 0, 0);

    private static JournalOperation NewOperation(Guid runId, int sequence, string original,
        string destination) => new(Guid.NewGuid(), runId, sequence, original, destination,
        @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", "0000000100000002", 12,
        DateTimeOffset.UnixEpoch, null, "Documents", JournalOperationStatus.Pending,
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null);
}
