using CTE.FileOrganizer.Application;

namespace CTE.FileOrganizer.UnitTests;

public sealed class RuleDraftTests
{
    private static RuleDraft Draft(string extensions = "jpg", string minBytes = "", string maxBytes = "",
        string modifiedFrom = "", string modifiedTo = "", bool catchAll = false,
        string name = "Images", string category = "Pictures") =>
        new(name, category, true, extensions, null, minBytes, maxBytes, modifiedFrom, modifiedTo, catchAll);

    [Fact]
    public void Extensions_are_split_on_separators_and_deduplicated_case_insensitively()
    {
        var extensions = RuleDraft.ParseExtensions(".jpg, PNG; jpg  gif");

        Assert.Equal(3, extensions.Count);
        Assert.Contains("jpg", extensions);
        Assert.Contains("png", extensions);
        Assert.Contains("gif", extensions);
    }

    [Fact]
    public void Empty_optional_fields_become_no_condition()
    {
        var draft = Draft(minBytes: " ", maxBytes: "", modifiedFrom: "", modifiedTo: "");

        Assert.Null(draft.TryBuild(out var rule));
        Assert.Null(rule.NameContains);
        Assert.Null(rule.MinBytes);
        Assert.Null(rule.MaxBytes);
        Assert.Null(rule.ModifiedFromUtc);
        Assert.Null(rule.ModifiedToUtc);
        Assert.True(rule.Enabled);
    }

    [Fact]
    public void Valid_sizes_and_dates_are_parsed()
    {
        var draft = Draft(minBytes: "100", maxBytes: "5000", modifiedFrom: "2025-01-31",
            modifiedTo: "2025-12-31");

        Assert.Null(draft.TryBuild(out var rule));
        Assert.Equal(100, rule.MinBytes);
        Assert.Equal(5_000, rule.MaxBytes);
        Assert.Equal("2025-01-31", rule.ModifiedFromUtc?.ToString("yyyy-MM-dd"));
        Assert.Equal("2025-12-31", rule.ModifiedToUtc?.ToString("yyyy-MM-dd"));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("abc")]
    public void Invalid_size_is_reported(string size)
    {
        var error = Draft(minBytes: size).TryBuild(out _);
        Assert.NotNull(error);
        Assert.Contains("Sizes", error);
    }

    [Fact]
    public void Invalid_date_is_reported()
    {
        var error = Draft(modifiedFrom: "not-a-date").TryBuild(out _);
        Assert.NotNull(error);
        Assert.Contains("Dates", error);
    }

    [Fact]
    public void Catch_all_needs_no_other_condition()
    {
        var draft = Draft(extensions: "", catchAll: true);

        Assert.Null(draft.TryBuild(out var rule));
        Assert.True(rule.CatchAll);
        Assert.Empty(rule.Extensions);
        Assert.Null(RuleSetValidation.Validate(rule, []));
    }

    [Fact]
    public void Name_and_category_are_trimmed()
    {
        var draft = Draft(name: "  Images  ", category: " Pictures ");

        Assert.Null(draft.TryBuild(out var rule));
        Assert.Equal("Images", rule.Name);
        Assert.Equal("Pictures", rule.Category);
    }
}
