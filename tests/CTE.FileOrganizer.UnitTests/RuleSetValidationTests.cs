using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class RuleSetValidationTests
{
    private static OrganizationRule Rule(string name = "Custom", string category = "Docs",
        params string[] extensions) => new(name, category, true,
        new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void Built_in_rules_are_valid()
    {
        Assert.Null(RuleSetValidation.ValidateAll(BuiltInRules.Create()));
    }

    [Fact]
    public void Rule_without_a_condition_is_rejected()
    {
        var error = RuleSetValidation.Validate(Rule(), []);
        Assert.NotNull(error);
        Assert.Contains("condition", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Explicit_catch_all_is_accepted()
    {
        var catchAll = new OrganizationRule("Everything", "Other", true,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), CatchAll: true);
        Assert.Null(RuleSetValidation.Validate(catchAll, []));
    }

    [Theory]
    [InlineData("Images/2025")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("C:\\Temp")]
    [InlineData("Name.")]
    [InlineData("Name ")]
    [InlineData("CON")]
    public void Unsafe_category_is_rejected(string category)
    {
        var error = RuleSetValidation.Validate(Rule(category: category, extensions: "jpg"), []);
        Assert.NotNull(error);
    }

    [Fact]
    public void Duplicate_names_are_rejected_case_insensitively()
    {
        var existing = new[] { Rule("Images", "Pictures", "jpg") };
        var error = RuleSetValidation.Validate(Rule("images", "Photos", "png"), existing);
        Assert.NotNull(error);
        Assert.Contains("name", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_rule_may_keep_its_own_name_while_editing()
    {
        var existing = new[] { Rule("Images", "Pictures", "jpg") };
        Assert.Null(RuleSetValidation.Validate(Rule("Images", "Photos", "png"), existing, 0));
    }

    [Fact]
    public void Invalid_size_or_date_ranges_are_rejected()
    {
        var size = new OrganizationRule("Size", "Docs", true,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase), MinBytes: 10, MaxBytes: 5);
        var dates = new OrganizationRule("Dates", "Docs", true,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            ModifiedFromUtc: DateTimeOffset.UnixEpoch.AddDays(2),
            ModifiedToUtc: DateTimeOffset.UnixEpoch);

        Assert.NotNull(RuleSetValidation.Validate(size, []));
        Assert.NotNull(RuleSetValidation.Validate(dates, []));
    }

    [Fact]
    public void Validate_all_reports_the_first_invalid_rule_with_its_position()
    {
        var rules = new[] { Rule("Images", "Pictures", "jpg"), Rule("Empty") };
        var error = RuleSetValidation.ValidateAll(rules);
        Assert.NotNull(error);
        Assert.Contains("Rule 2", error);
        Assert.Contains("Empty", error);
    }
}
