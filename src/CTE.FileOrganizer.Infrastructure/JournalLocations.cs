namespace CTE.FileOrganizer.Infrastructure;

/// <summary>Application-owned journal location. It is never placed in a user-selected folder.</summary>
public static class JournalLocations
{
    public static string DefaultDatabasePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ComplexToEasy", "CTEFileOrganizer", "journal.db");

    /// <summary>Owner-only lease file next to the journal. Its presence is not proof that a lease is held.</summary>
    public static string DefaultLeasePath => DefaultDatabasePath + ".lease";

    /// <summary>App-owned preferences next to the journal. It is never placed in a user-selected folder.</summary>
    public static string DefaultSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ComplexToEasy", "CTEFileOrganizer", "settings.json");
}
