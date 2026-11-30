using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.IntegrationTests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "CTE.FileOrganizer.Tests",
        Guid.NewGuid().ToString("N"));

    public SettingsStoreTests() => Directory.CreateDirectory(root);

    private string SettingsPath => Path.Combine(root, "state", "settings.json");
    private string JournalPath => Path.Combine(root, "state", "journal.db");

    public void Dispose()
    {
        try { Directory.Delete(root, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Missing_file_returns_defaults_without_a_warning()
    {
        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.Null(result.Warning);
        Assert.Equal(AppSettings.CurrentSchemaVersion, result.Settings.SchemaVersion);
        Assert.True(result.Settings.Recursive);
        Assert.Equal(FolderMode.Category, result.Settings.Mode);
        Assert.Equal(ConflictPolicy.Skip, result.Settings.ConflictPolicy);
        Assert.Equal(AppTheme.System, result.Settings.Theme);
        Assert.Equal(BuiltInRules.Create().Select(rule => rule.Name),
            result.Settings.Rules.Select(rule => rule.Name));
    }

    [Fact]
    public void Preferences_round_trip_including_a_custom_rule()
    {
        var from = new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var to = from.AddDays(30);
        var rule = new OrganizationRule("Big clips", "Videos", true,
            new HashSet<string>(new[] { "mp4", "mkv" }, StringComparer.OrdinalIgnoreCase),
            "clip", 100, 5_000, from, to);
        var settings = AppSettings.CreateDefault() with
        {
            Recursive = false,
            Mode = FolderMode.CategoryYearMonth,
            ConflictPolicy = ConflictPolicy.RenameIncoming,
            Theme = AppTheme.Dark,
            Exclusions = ExclusionRules.Create(["tmp", ".bak"], ["Archive"]),
            Rules = [rule]
        };
        var store = new JsonSettingsStore(SettingsPath);

        store.Save(settings);
        var result = store.Load();

        Assert.Null(result.Warning);
        Assert.False(result.Settings.Recursive);
        Assert.Equal(FolderMode.CategoryYearMonth, result.Settings.Mode);
        Assert.Equal(ConflictPolicy.RenameIncoming, result.Settings.ConflictPolicy);
        Assert.Equal(AppTheme.Dark, result.Settings.Theme);
        Assert.Equal(["bak", "tmp"],
            result.Settings.Exclusions.Extensions.OrderBy(item => item, StringComparer.Ordinal));
        Assert.Equal(["Archive"], result.Settings.Exclusions.FolderNames);
        var saved = Assert.Single(result.Settings.Rules);
        Assert.Equal(rule.Name, saved.Name);
        Assert.Equal(rule.Category, saved.Category);
        Assert.True(saved.Enabled);
        Assert.Equal(rule.Extensions.OrderBy(item => item), saved.Extensions.OrderBy(item => item));
        Assert.Equal(rule.NameContains, saved.NameContains);
        Assert.Equal(rule.MinBytes, saved.MinBytes);
        Assert.Equal(rule.MaxBytes, saved.MaxBytes);
        Assert.Equal(rule.ModifiedFromUtc, saved.ModifiedFromUtc);
        Assert.Equal(rule.ModifiedToUtc, saved.ModifiedToUtc);
        Assert.Equal(rule.CatchAll, saved.CatchAll);
    }

    [Fact]
    public void Save_creates_the_app_owned_directory_and_leaves_no_temporary_file()
    {
        var store = new JsonSettingsStore(SettingsPath);

        store.Save(AppSettings.CreateDefault());

        Assert.True(File.Exists(SettingsPath));
        Assert.False(File.Exists(SettingsPath + ".tmp"));
        Assert.True(Directory.Exists(Path.GetDirectoryName(SettingsPath)));
    }

    [Fact]
    public void Saving_defaults_resets_preferences_and_leaves_the_journal_intact()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var journalBytes = new byte[] { 9, 8, 7, 6 };
        File.WriteAllBytes(JournalPath, journalBytes);
        var store = new JsonSettingsStore(SettingsPath);
        store.Save(AppSettings.CreateDefault() with
        {
            Recursive = false,
            Mode = FolderMode.CategoryYearMonth,
            ConflictPolicy = ConflictPolicy.RenameIncoming,
            Theme = AppTheme.Dark,
            Exclusions = ExclusionRules.Create(["tmp"], ["Archive"])
        });

        store.Save(AppSettings.CreateDefault());
        var result = store.Load();

        Assert.Null(result.Warning);
        Assert.True(result.Settings.Recursive);
        Assert.Equal(FolderMode.Category, result.Settings.Mode);
        Assert.Equal(ConflictPolicy.Skip, result.Settings.ConflictPolicy);
        Assert.Equal(AppTheme.System, result.Settings.Theme);
        Assert.Empty(result.Settings.Exclusions.Extensions);
        Assert.Empty(result.Settings.Exclusions.FolderNames);
        Assert.Equal(BuiltInRules.Create().Select(rule => rule.Name),
            result.Settings.Rules.Select(rule => rule.Name));
        Assert.Equal(journalBytes, File.ReadAllBytes(JournalPath));
    }

    [Fact]
    public void Corrupt_settings_use_defaults_and_do_not_touch_the_journal()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var journalBytes = new byte[] { 1, 2, 3, 4 };
        File.WriteAllBytes(JournalPath, journalBytes);
        File.WriteAllText(SettingsPath, "{ this is not json");

        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.NotNull(result.Warning);
        Assert.Equal(AppSettings.CreateDefault().Rules.Count, result.Settings.Rules.Count);
        Assert.Equal(journalBytes, File.ReadAllBytes(JournalPath));
    }

    [Fact]
    public void Unsupported_schema_uses_defaults_with_a_warning()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """{ "schemaVersion": 99, "recursive": false }""");

        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.NotNull(result.Warning);
        Assert.True(result.Settings.Recursive);
        Assert.Equal(AppSettings.CurrentSchemaVersion, result.Settings.SchemaVersion);
    }

    [Fact]
    public void Invalid_saved_rule_uses_defaults_instead_of_silently_changing_the_plan()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """
            {
              "schemaVersion": 1,
              "recursive": true,
              "mode": "Category",
              "conflictPolicy": "Skip",
              "rules": [ { "name": "Empty", "category": "Docs", "enabled": true, "extensions": [] } ]
            }
            """);

        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.NotNull(result.Warning);
        Assert.Contains("Empty", result.Warning);
        Assert.Equal(BuiltInRules.Create().Count, result.Settings.Rules.Count);
    }

    [Fact]
    public void Null_rule_entry_uses_defaults_with_a_warning()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """
            {
              "schemaVersion": 1,
              "recursive": true,
              "mode": "Category",
              "conflictPolicy": "Skip",
              "rules": [ null ]
            }
            """);

        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.NotNull(result.Warning);
        Assert.Equal(BuiltInRules.Create().Count, result.Settings.Rules.Count);
    }

    [Fact]
    public void Unknown_enum_value_uses_defaults_with_a_warning()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """
            { "schemaVersion": 1, "recursive": true, "mode": "NotAMode", "conflictPolicy": "Skip", "rules": [] }
            """);

        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.NotNull(result.Warning);
        Assert.Equal(FolderMode.Category, result.Settings.Mode);
    }

    [Fact]
    public void Version_one_preferences_migrate_to_the_current_schema_with_the_system_theme()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """
            {
              "schemaVersion": 1,
              "recursive": false,
              "mode": "CategoryYearMonth",
              "conflictPolicy": "Skip",
              "rules": []
            }
            """);

        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.Null(result.Warning);
        Assert.Equal(AppSettings.CurrentSchemaVersion, result.Settings.SchemaVersion);
        Assert.Equal(AppTheme.System, result.Settings.Theme);
        Assert.False(result.Settings.Recursive);
        Assert.Equal(FolderMode.CategoryYearMonth, result.Settings.Mode);
        Assert.Empty(result.Settings.Rules);
        Assert.Empty(result.Settings.Exclusions.Extensions);
        Assert.Empty(result.Settings.Exclusions.FolderNames);
    }

    [Fact]
    public void Version_two_preferences_gain_empty_exclusions_without_a_warning()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """
            {
              "schemaVersion": 2,
              "recursive": false,
              "mode": "Category",
              "conflictPolicy": "Skip",
              "theme": "Dark",
              "rules": []
            }
            """);

        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.Null(result.Warning);
        Assert.Equal(AppSettings.CurrentSchemaVersion, result.Settings.SchemaVersion);
        Assert.Equal(AppTheme.Dark, result.Settings.Theme);
        Assert.False(result.Settings.Recursive);
        Assert.Empty(result.Settings.Exclusions.Extensions);
        Assert.Empty(result.Settings.Exclusions.FolderNames);
    }

    [Fact]
    public void Invalid_exclusion_uses_defaults_with_a_warning()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """
            {
              "schemaVersion": 3,
              "recursive": false,
              "mode": "Category",
              "conflictPolicy": "Skip",
              "theme": "Dark",
              "excludedExtensions": [ ".." ],
              "excludedFolderNames": [],
              "rules": []
            }
            """);

        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.NotNull(result.Warning);
        Assert.Equal(AppTheme.System, result.Settings.Theme);
        Assert.True(result.Settings.Recursive);
        Assert.Empty(result.Settings.Exclusions.Extensions);
    }

    [Fact]
    public void Unknown_theme_uses_defaults_with_a_warning()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """
            {
              "schemaVersion": 2,
              "recursive": false,
              "mode": "Category",
              "conflictPolicy": "Skip",
              "theme": "NotATheme",
              "rules": []
            }
            """);

        var result = new JsonSettingsStore(SettingsPath).Load();

        Assert.NotNull(result.Warning);
        Assert.Equal(AppTheme.System, result.Settings.Theme);
        Assert.True(result.Settings.Recursive);
    }

    [Fact]
    public void Invalid_settings_are_rejected_and_the_previous_file_is_kept()
    {
        var store = new JsonSettingsStore(SettingsPath);
        var valid = AppSettings.CreateDefault() with { Recursive = false };
        store.Save(valid);
        var invalid = valid with
        {
            Rules = [new OrganizationRule("Empty", "Docs", true,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase))]
        };

        Assert.Throws<ArgumentException>(() => store.Save(invalid));

        var result = store.Load();
        Assert.Null(result.Warning);
        Assert.False(result.Settings.Recursive);
    }

    [Fact]
    public void Default_settings_path_is_app_owned_and_absolute()
    {
        var path = JournalLocations.DefaultSettingsPath;
        Assert.True(Path.IsPathFullyQualified(path));
        Assert.Contains("ComplexToEasy", path);
        Assert.Contains("CTEFileOrganizer", path);
        Assert.EndsWith("settings.json", path, StringComparison.OrdinalIgnoreCase);
    }
}
