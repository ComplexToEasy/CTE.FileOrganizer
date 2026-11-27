using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class PreviewFilterTests
{
    private static PlannedOperation Operation(string fileName = "photo.jpg", PlanStatus status = PlanStatus.Ready,
        string? category = "Images", string? destination = null,
        string reason = "Ready for review.", long size = 1_024) =>
        new(new FileSnapshot($@"C:\Source\{fileName}", fileName, Path.GetExtension(fileName), size,
            DateTimeOffset.UnixEpoch, "volume", "file"),
            destination ?? (category is null ? null : $@"C:\Dest\{category}\{fileName}"), category, status, reason);

    [Fact]
    public void Empty_filter_matches_everything()
    {
        Assert.True(PreviewFilter.None.Matches(Operation()));
        Assert.True(PreviewFilter.None.Matches(Operation(status: PlanStatus.Unmatched, category: null,
            destination: null, reason: "No enabled rule matched.")));
    }

    [Fact]
    public void Text_matches_file_name_destination_category_and_reason_case_insensitively()
    {
        var operation = Operation(fileName: "Holiday.JPG", category: "Images",
            destination: @"C:\Dest\Images\Holiday.JPG", reason: "Ready for review.");

        Assert.True(new PreviewFilter("holiday", PreviewStatusFilter.All, null).Matches(operation));
        Assert.True(new PreviewFilter("dest", PreviewStatusFilter.All, null).Matches(operation));
        Assert.True(new PreviewFilter("images", PreviewStatusFilter.All, null).Matches(operation));
        Assert.True(new PreviewFilter("REVIEW", PreviewStatusFilter.All, null).Matches(operation));
        Assert.False(new PreviewFilter("video", PreviewStatusFilter.All, null).Matches(operation));
    }

    [Fact]
    public void Status_filter_matches_only_the_selected_status()
    {
        var ready = Operation(status: PlanStatus.Ready);
        var conflict = Operation(fileName: "dup.jpg", status: PlanStatus.Conflict, reason: "Occupied.");

        Assert.True(new PreviewFilter("", PreviewStatusFilter.Ready, null).Matches(ready));
        Assert.False(new PreviewFilter("", PreviewStatusFilter.Ready, null).Matches(conflict));
        Assert.True(new PreviewFilter("", PreviewStatusFilter.Conflict, null).Matches(conflict));
    }

    [Fact]
    public void Category_filter_matches_the_rule_name_case_insensitively()
    {
        var images = Operation(category: "Images");
        Assert.True(new PreviewFilter("", PreviewStatusFilter.All, "images").Matches(images));
        Assert.False(new PreviewFilter("", PreviewStatusFilter.All, "Videos").Matches(images));
    }

    [Fact]
    public void Unmatched_operation_does_not_match_a_category_filter()
    {
        var unmatched = Operation(status: PlanStatus.Unmatched, category: null, destination: null);
        Assert.False(new PreviewFilter("", PreviewStatusFilter.All, "Images").Matches(unmatched));
    }

    [Fact]
    public void Conditions_are_combined()
    {
        var operation = Operation(fileName: "clip.mp4", category: "Videos", status: PlanStatus.Ready);
        var filter = new PreviewFilter("clip", PreviewStatusFilter.Ready, "Videos");

        Assert.True(filter.Matches(operation));
        Assert.False((filter with { Text = "photo" }).Matches(operation));
        Assert.False((filter with { Status = PreviewStatusFilter.Conflict }).Matches(operation));
        Assert.False((filter with { Category = "Images" }).Matches(operation));
    }

    [Fact]
    public void Whitespace_text_is_treated_as_no_text()
    {
        Assert.True(new PreviewFilter("   ", PreviewStatusFilter.All, null).Matches(Operation()));
    }

    [Fact]
    public void Undefined_status_filter_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PreviewFilter("", (PreviewStatusFilter)99, null).Matches(Operation()));
    }
}
