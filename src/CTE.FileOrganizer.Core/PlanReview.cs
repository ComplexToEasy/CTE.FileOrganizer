using System.Collections.Frozen;

namespace CTE.FileOrganizer.Core;

/// <summary>
/// Immutable preview selection. This is not an execution authorization: a future executor must
/// require a separate confirmation and revalidate the plan and filesystem.
/// </summary>
public sealed class PlanReview
{
    private readonly FrozenSet<int> included;
    public OrganizationPlan Plan { get; }
    public Guid SettingsRevision { get; }
    public IReadOnlySet<int> IncludedIndexes => included;
    public int IncludedCount => included.Count;
    public long IncludedBytes { get; }

    private PlanReview(OrganizationPlan plan, Guid settingsRevision, IEnumerable<int> includedIndexes)
    {
        if (settingsRevision == Guid.Empty) throw new ArgumentException("A settings revision is required.", nameof(settingsRevision));
        var copy = plan.Operations.ToArray();
        Plan = plan with { Operations = Array.AsReadOnly(copy) };
        SettingsRevision = settingsRevision;
        included = includedIndexes.ToFrozenSet();
        long bytes = 0;
        foreach (var index in included)
        {
            if (index < 0 || index >= copy.Length || copy[index].Status != PlanStatus.Ready ||
                string.IsNullOrWhiteSpace(copy[index].Destination) || copy[index].Source.SizeBytes < 0)
                throw new ArgumentException("Only valid, ready rows may be included.", nameof(includedIndexes));
            bytes = checked(bytes + copy[index].Source.SizeBytes);
        }
        IncludedBytes = bytes;
    }

    public static PlanReview Create(OrganizationPlan plan, Guid settingsRevision)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var eligible = Enumerable.Range(0, plan.Operations.Count)
            .Where(i => plan.Operations[i].Status == PlanStatus.Ready &&
                        !string.IsNullOrWhiteSpace(plan.Operations[i].Destination) && plan.Operations[i].Source.SizeBytes >= 0);
        return new(plan, settingsRevision, eligible);
    }

    public bool IsStale(Guid currentSettingsRevision) => currentSettingsRevision == Guid.Empty || currentSettingsRevision != SettingsRevision;

    public PlanReview WithIncluded(int index, bool include)
    {
        if (index < 0 || index >= Plan.Operations.Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (include && Plan.Operations[index].Status != PlanStatus.Ready)
            throw new InvalidOperationException("Only ready rows may be included.");
        var indexes = included.ToHashSet();
        if (include) indexes.Add(index); else indexes.Remove(index);
        return new(Plan, SettingsRevision, indexes);
    }
}
