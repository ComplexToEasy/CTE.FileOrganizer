using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

public enum PreviewStatusFilter { All, Ready, Unmatched, Conflict, Invalid }

/// <summary>
/// A display-only preview filter. It never changes include state, the plan or the filesystem. Text is
/// matched case-insensitively against the file name, destination, category and reason.
/// </summary>
public sealed record PreviewFilter(string Text, PreviewStatusFilter Status, string? Category)
{
    public static PreviewFilter None { get; } = new(string.Empty, PreviewStatusFilter.All, null);

    public bool Matches(PlannedOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (Status != PreviewStatusFilter.All && operation.Status != ToPlanStatus(Status)) return false;
        if (!string.IsNullOrWhiteSpace(Category) &&
            !string.Equals(operation.MatchedRule, Category, StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.IsNullOrWhiteSpace(Text)) return true;

        var text = Text.Trim();
        return Contains(operation.Source.FileName) || Contains(operation.Destination) ||
               Contains(operation.MatchedRule) || Contains(operation.Reason);

        bool Contains(string? value) =>
            value is not null && value.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private static PlanStatus ToPlanStatus(PreviewStatusFilter filter) => filter switch
    {
        PreviewStatusFilter.Ready => PlanStatus.Ready,
        PreviewStatusFilter.Unmatched => PlanStatus.Unmatched,
        PreviewStatusFilter.Conflict => PlanStatus.Conflict,
        PreviewStatusFilter.Invalid => PlanStatus.Invalid,
        _ => throw new ArgumentOutOfRangeException(nameof(filter), filter, "Not a status filter.")
    };
}
