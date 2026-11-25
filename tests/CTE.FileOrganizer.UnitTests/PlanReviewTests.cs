using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class PlanReviewTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static FileSnapshot Snapshot(string name, long size) => new(@"C:\source\" + name, name, ".txt", size, Now, "volume", name);

    [Fact]
    public void Selection_includes_only_ready_rows_and_tracks_bytes_without_mutating_original()
    {
        var operations = new[]
        {
            new PlannedOperation(Snapshot("one.txt", 4), @"C:\dest\one.txt", "rule", PlanStatus.Ready, "ready"),
            new PlannedOperation(Snapshot("two.txt", 7), @"C:\dest\two.txt", "rule", PlanStatus.Conflict, "conflict")
        };
        var plan = new OrganizationPlan(Guid.NewGuid(), Now, @"C:\source", @"C:\dest", ConflictPolicy.Skip, operations);
        var revision = Guid.NewGuid();
        var review = PlanReview.Create(plan, revision);
        var excluded = review.WithIncluded(0, false);
        operations[0] = operations[1];
        Assert.Equal(1, review.IncludedCount);
        Assert.Equal(4, review.IncludedBytes);
        Assert.Equal(PlanStatus.Ready, review.Plan.Operations[0].Status);
        Assert.Equal(0, excluded.IncludedCount);
        Assert.Throws<InvalidOperationException>(() => review.WithIncluded(1, true));
        Assert.False(review.IsStale(revision));
        Assert.True(review.IsStale(Guid.NewGuid()));
        Assert.True(review.IsStale(Guid.Empty));
    }
}
