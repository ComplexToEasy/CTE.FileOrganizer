using System.Globalization;
using System.Text;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>One run and its operation rows for CSV export. Export is user-initiated only.</summary>
public sealed record HistoryCsvRun(JournalRunSummary Run, IReadOnlyList<JournalOperation> Operations);

/// <summary>
/// Pure CSV formatter for local journal history. Every field is quoted, and spreadsheet formula
/// prefixes are neutralized. The caller is responsible for warning that paths are personal data.
/// </summary>
public static class HistoryCsv
{
    public static readonly string Header = string.Join(',', new[]
    {
        "RunId", "RunCreatedUtc", "RunStatus", "SourceRoot", "DestinationRoot", "RunErrorCode",
        "RunErrorMessage", "OperationId", "Sequence", "OperationStatus", "OriginalPath",
        "DestinationPath", "Sha256", "OperationErrorCode", "OperationErrorMessage",
        "OperationCreatedUtc", "OperationUpdatedUtc"
    }.Select(Cell));

    public static string Format(IEnumerable<HistoryCsvRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var builder = new StringBuilder();
        builder.Append(Header).Append("\r\n");
        foreach (var entry in runs)
        {
            var run = entry.Run.Run;
            if (entry.Operations.Count == 0)
            {
                AppendRow(builder, run, null);
                continue;
            }
            foreach (var operation in entry.Operations.OrderBy(item => item.Sequence))
                AppendRow(builder, run, operation);
        }
        return builder.ToString();
    }

    /// <summary>Quotes one cell and defuses values a spreadsheet could treat as a formula.</summary>
    public static string Cell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static void AppendRow(StringBuilder builder, JournalRun run, JournalOperation? operation)
    {
        var fields = new[]
        {
            run.RunId.ToString("D"),
            Format(run.CreatedUtc),
            run.Status.ToString(),
            run.SourceRoot,
            run.DestinationRoot,
            run.ErrorCode?.ToString(CultureInfo.InvariantCulture),
            run.ErrorMessage,
            operation?.OperationId.ToString("D"),
            operation?.Sequence.ToString(CultureInfo.InvariantCulture),
            operation?.Status.ToString(),
            operation?.OriginalPath,
            operation?.DestinationPath,
            operation?.Sha256,
            operation?.ErrorCode?.ToString(CultureInfo.InvariantCulture),
            operation?.ErrorMessage,
            operation is null ? null : Format(operation.CreatedUtc),
            operation is null ? null : Format(operation.UpdatedUtc)
        };
        builder.AppendJoin(',', fields.Select(Cell)).Append("\r\n");
    }

    private static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
