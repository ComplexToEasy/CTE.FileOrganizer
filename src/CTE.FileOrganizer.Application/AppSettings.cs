using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>Persisted appearance choice. It only affects rendering, never planning or execution.</summary>
public enum AppTheme { System, Light, Dark }

/// <summary>
/// App-owned user preferences. It contains no file contents and no journal records; the journal is a
/// separate database and must never be erased by a settings reset.
/// </summary>
public sealed record AppSettings(
    int SchemaVersion,
    bool Recursive,
    FolderMode Mode,
    ConflictPolicy ConflictPolicy,
    AppTheme Theme,
    ExclusionRules Exclusions,
    IReadOnlyList<OrganizationRule> Rules)
{
    public const int CurrentSchemaVersion = 3;

    /// <summary>Safe defaults used for a first run, a corrupt file or an unsupported schema.</summary>
    public static AppSettings CreateDefault() => new(
        CurrentSchemaVersion,
        Recursive: true,
        FolderMode.Category,
        ConflictPolicy.Skip,
        AppTheme.System,
        ExclusionRules.None,
        BuiltInRules.Create());

    /// <summary>Returns a reason when the settings must not be used, or null when they are valid.</summary>
    public string? Validate()
    {
        if (SchemaVersion != CurrentSchemaVersion)
            return "The settings version is not supported; safe defaults were used.";
        if (!Enum.IsDefined(Mode) || !Enum.IsDefined(ConflictPolicy) || !Enum.IsDefined(Theme))
            return "A saved preference is not valid; safe defaults were used.";
        if (Exclusions is null) return "Saved exclusions were empty; safe defaults were used.";
        var exclusionError = Exclusions.Validate();
        if (exclusionError is not null) return exclusionError;
        if (Rules is null) return "No rules were saved; safe defaults were used.";
        foreach (var rule in Rules)
        {
            if (rule is null) return "A saved rule is empty; safe defaults were used.";
            var error = RuleMatcher.Validate(rule);
            if (error is not null) return $"A saved rule ('{rule.Name}') is invalid: {error}";
        }
        return null;
    }
}

/// <summary>The outcome of loading preferences. A warning means safe defaults were used.</summary>
public sealed record SettingsLoadResult(AppSettings Settings, string? Warning);

/// <summary>
/// Persists app-owned preferences. Implementations must never touch the journal, must write
/// atomically and must fail closed instead of returning partial data.
/// </summary>
public interface ISettingsStore
{
    SettingsLoadResult Load();

    /// <summary>Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> on failure.</summary>
    void Save(AppSettings settings);
}
