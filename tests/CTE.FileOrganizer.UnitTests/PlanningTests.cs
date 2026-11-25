using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public class PlanningTests
{
    private static readonly DateTimeOffset Timestamp = new(2025, 2, 3, 10, 0, 0, TimeSpan.Zero);
    private static FileSnapshot File(string name, long size = 10) =>
        new($@"C:\source\{name}", name, Path.GetExtension(name), size, Timestamp, "volume", name);

    [Fact]
    public void Matches_extensions_case_insensitively_and_leaves_unknown_unmatched()
    {
        Assert.Equal("Images", RuleMatcher.Match(File("IMAGE.JPG"), BuiltInRules.Create())?.Category);
        Assert.Null(RuleMatcher.Match(File("unknown.abc"), BuiltInRules.Create()));
        Assert.Null(RuleMatcher.Match(File("noextension"), BuiltInRules.Create()));
    }

    [Fact]
    public void Conditions_are_combined_and_first_enabled_match_wins()
    {
        var ext = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "txt" };
        var disabled = new OrganizationRule("disabled", "Ignored", false, ext);
        var specific = new OrganizationRule("specific", "Text", true, ext, "report", 5, 20, Timestamp, Timestamp);
        var fallback = new OrganizationRule("fallback", "Other", true, new HashSet<string>(), CatchAll: true);
        Assert.Equal("specific", RuleMatcher.Match(File("REPORT.TXT"), new[] { disabled, specific, fallback })?.Name);
        Assert.Equal("fallback", RuleMatcher.Match(File("report.txt", 21), new[] { disabled, specific, fallback })?.Name);
    }

    [Fact]
    public void Planner_reserves_names_case_insensitively_and_uses_reviewable_suffixes()
    {
        var files = new[] { File("photo.JPG"), File("PHOTO.jpg") };
        var occupied = new[] { @"C:\destination\Images\photo.jpg" };
        var plan = OrganizationPlanner.Create(@"C:\source", @"C:\destination", files, BuiltInRules.Create(), occupied,
            FolderMode.Category, ConflictPolicy.RenameIncoming, Timestamp);
        Assert.Equal(@"C:\destination\Images\photo (1).JPG", plan.Operations[0].Destination);
        Assert.Equal(@"C:\destination\Images\PHOTO (2).jpg", plan.Operations[1].Destination);
    }

    [Fact]
    public void Invalid_rule_is_rejected_instead_of_silently_changing_the_plan()
    {
        var invalid = new OrganizationRule("empty", "Other", true, new HashSet<string>());
        Assert.Throws<ArgumentException>(() => OrganizationPlanner.Create(@"C:\source", @"C:\destination", new[] { File("x.txt") },
            new[] { invalid }, Array.Empty<string>(), FolderMode.Category, ConflictPolicy.Skip, Timestamp));
    }

    [Fact]
    public void Unknown_destination_is_never_treated_as_free_even_during_rename()
    {
        var file = File("photo.jpg");
        var calls = 0;
        var plan = OrganizationPlanner.Create(@"C:\source", @"C:\destination", new[] { file }, BuiltInRules.Create(),
            _ => ++calls == 1 ? DestinationOccupancy.Occupied : DestinationOccupancy.Unknown,
            FolderMode.Category, ConflictPolicy.RenameIncoming, Timestamp);
        Assert.Equal(PlanStatus.Conflict, Assert.Single(plan.Operations).Status);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Cancellation_is_observed_before_planning_an_item()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => OrganizationPlanner.Create(@"C:\source", @"C:\destination", new[] { File("x.txt") },
            BuiltInRules.Create(), Array.Empty<string>(), FolderMode.Category, ConflictPolicy.Skip, Timestamp, cancellation.Token));
    }
}
