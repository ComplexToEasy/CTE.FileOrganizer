using CTE.FileOrganizer.Application;

namespace CTE.FileOrganizer.UnitTests;

public sealed class ExclusionRulesTests
{
    [Fact]
    public void None_excludes_nothing()
    {
        Assert.False(ExclusionRules.None.ExcludesFile(".tmp"));
        Assert.False(ExclusionRules.None.ExcludesFolder("Archive"));
        Assert.Null(ExclusionRules.None.Validate());
    }

    [Fact]
    public void Extensions_are_normalized_and_case_insensitive()
    {
        var rules = ExclusionRules.Create([".TMP"], []);

        Assert.True(rules.ExcludesFile("tmp"));
        Assert.True(rules.ExcludesFile(".TMP"));
        Assert.False(rules.ExcludesFile("jpg"));
        Assert.False(rules.ExcludesFile(string.Empty));
        Assert.False(rules.ExcludesFile(null));
    }

    [Fact]
    public void Folder_names_are_case_insensitive()
    {
        var rules = ExclusionRules.Create([], ["Archive"]);

        Assert.True(rules.ExcludesFolder("archive"));
        Assert.True(rules.ExcludesFolder(" ARCHIVE "));
        Assert.False(rules.ExcludesFolder("Other"));
        Assert.False(rules.ExcludesFolder(null));
        Assert.False(rules.ExcludesFolder("   "));
    }

    [Fact]
    public void Parse_list_splits_on_separators_and_keeps_leading_dots()
    {
        Assert.Equal([".tmp", "node_modules", "Archive"],
            ExclusionRules.ParseList(" .tmp, node_modules;Archive  "));
        Assert.Empty(ExclusionRules.ParseList(null));
        Assert.Empty(ExclusionRules.ParseList(" , ; "));
    }

    [Fact]
    public void Create_deduplicates_case_insensitively()
    {
        var rules = ExclusionRules.Create(["tmp", ".TMP", "Tmp"], ["Archive", "archive"]);

        Assert.Single(rules.Extensions);
        Assert.Single(rules.FolderNames);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData("a*b")]
    [InlineData("CON")]
    [InlineData("tmp.")]
    public void Unsafe_extensions_are_rejected(string extension)
    {
        Assert.NotNull(ExclusionRules.Validate([extension], []));
        Assert.Throws<ArgumentException>(() => ExclusionRules.Create([extension], []));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData("CON")]
    [InlineData("name ")]
    public void Unsafe_folder_names_are_rejected(string name)
    {
        Assert.NotNull(ExclusionRules.Validate([], [name]));
        Assert.Throws<ArgumentException>(() => ExclusionRules.Create([], [name]));
    }

    [Fact]
    public void Null_lists_are_treated_as_empty()
    {
        Assert.Null(ExclusionRules.Validate(null, null));
        var rules = ExclusionRules.Create(null, null);
        Assert.Empty(rules.Extensions);
        Assert.Empty(rules.FolderNames);
    }
}
