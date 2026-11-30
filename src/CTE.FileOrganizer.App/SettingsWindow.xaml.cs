using System.Windows;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Edits app-owned preferences in memory. The shell persists the returned settings after the dialog
/// closes. Reset requires confirmation, restores built-in rules and clears exclusions, and never
/// touches the journal, history or files.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings current;
    private bool resetRequested;

    public SettingsWindow(AppSettings current)
    {
        ArgumentNullException.ThrowIfNull(current);
        this.current = current;
        InitializeComponent();
        ThemeBox.ItemsSource = Enum.GetValues<AppTheme>();
        ModeBox.ItemsSource = Enum.GetValues<FolderMode>();
        ConflictBox.ItemsSource = Enum.GetValues<ConflictPolicy>();
        ShowSettings(current);
        SettingsPathBox.Text = JournalLocations.DefaultSettingsPath;
        JournalPathBox.Text = JournalLocations.DefaultDatabasePath;
        LeasePathBox.Text = JournalLocations.DefaultLeasePath;
    }

    /// <summary>The edited preferences, or null when the dialog was cancelled or not saved.</summary>
    public AppSettings? Result { get; private set; }

    private void ShowSettings(AppSettings settings)
    {
        ThemeBox.SelectedItem = settings.Theme;
        RecursiveBox.IsChecked = settings.Recursive;
        ModeBox.SelectedItem = settings.Mode;
        ConflictBox.SelectedItem = settings.ConflictPolicy;
        RulesSummary.Text = $"{settings.Rules.Count} rules · " +
                            $"{settings.Exclusions.Extensions.Count} excluded extensions · " +
                            $"{settings.Exclusions.FolderNames.Count} excluded folder names.";
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Reset the theme, scan defaults, rules and exclusions to their defaults?\n\n" +
            "The operation journal, history and files are not changed. Nothing is saved until you " +
            "choose Save settings.",
            "Reset all preferences", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        resetRequested = true;
        ShowSettings(AppSettings.CreateDefault());
        StatusText.Text = "Defaults are shown. Choose Save settings to apply them.";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ThemeBox.SelectedItem is not AppTheme theme ||
            ModeBox.SelectedItem is not FolderMode mode ||
            ConflictBox.SelectedItem is not ConflictPolicy conflict)
        {
            StatusText.Text = "Choose a valid value for each setting.";
            return;
        }

        var baseSettings = resetRequested ? AppSettings.CreateDefault() : current;
        Result = baseSettings with
        {
            Recursive = RecursiveBox.IsChecked == true,
            Mode = mode,
            ConflictPolicy = conflict,
            Theme = theme
        };
        DialogResult = true;
    }
}
