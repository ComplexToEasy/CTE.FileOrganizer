using System.ComponentModel;
using System.IO;
using System.Windows;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Composition root for preview, explicit execution and startup reconciliation. Execution is only
/// reachable after the user reviews a plan and confirms a separate dialog; there is no automatic run.
/// </summary>
public partial class MainWindow : Window
{
    private readonly OrganizerViewModel viewModel;
    private readonly SqliteJournal journal;
    private readonly PlanExecutor executor;
    private readonly UndoService undoService;
    private readonly ISettingsStore settingsStore;
    private readonly CancellationTokenSource cancellation = new();
    private AppSettings settings;
    private bool applyingSettings;

    public MainWindow()
    {
        InitializeComponent();
        var inspection = new WindowsRootInspection();
        var validator = new RootValidator(inspection);
        journal = new SqliteJournal(JournalLocations.DefaultDatabasePath, new SystemClock());
        executor = new PlanExecutor(journal, new WindowsExecutionLeaseProvider(),
            new WindowsPreparedMoveFactory(validator, inspection));
        // Undo never creates a folder and may legitimately move a file back above its current
        // folder when the original run organized into a subfolder of the source.
        var undoExecutor = new PlanExecutor(journal, new WindowsExecutionLeaseProvider(),
            new WindowsPreparedMoveFactory(validator, inspection, createDestinationDirectories: false,
                allowDestinationAboveSource: true));
        undoService = new UndoService(journal, undoExecutor, new WindowsUndoRootIdentitySource(),
            new SystemClock());
        viewModel = new OrganizerViewModel(validator,
            new PreviewService(new WindowsSafeScanSource(validator), new SystemClock()), executor);
        settingsStore = new JsonSettingsStore();
        var loaded = settingsStore.Load();
        settings = loaded.Settings;
        viewModel.ApplySettings(settings);
        ThemeService.Apply(settings.Theme);
        if (loaded.Warning is not null) viewModel.ShowNotice(loaded.Warning);
        DataContext = viewModel;
        viewModel.PropertyChanged += OnPreferenceChanged;
        Loaded += async (_, _) => await RunStartupRecoveryAsync();
        Closed += (_, _) =>
        {
            viewModel.PropertyChanged -= OnPreferenceChanged;
            cancellation.Cancel();
            cancellation.Dispose();
            journal.Dispose();
        };
    }

    private void OnPreferenceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (applyingSettings) return;
        if (e.PropertyName is nameof(OrganizerViewModel.SelectedTheme))
            ThemeService.Apply(viewModel.SelectedTheme);

        if (e.PropertyName is not (nameof(OrganizerViewModel.Recursive)
            or nameof(OrganizerViewModel.SelectedMode)
            or nameof(OrganizerViewModel.SelectedConflict)
            or nameof(OrganizerViewModel.SelectedTheme)))
            return;
        SavePreferences();
    }

    private void SavePreferences()
    {
        try
        {
            settings = settings with
            {
                Recursive = viewModel.Recursive,
                Mode = viewModel.SelectedMode,
                ConflictPolicy = viewModel.SelectedConflict,
                Theme = viewModel.SelectedTheme,
                Exclusions = viewModel.Exclusions,
                Rules = viewModel.Rules
            };
            settingsStore.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            viewModel.ShowNotice("Preferences could not be saved. The current session still works, " +
                                 "and the journal was not changed.");
        }
    }

    private async Task RunStartupRecoveryAsync()
    {
        try
        {
            var recovery = new StartupRecoveryService(journal, new WindowsExecutionLeaseProvider(),
                new JournalReconciliationService(journal, new WindowsRecoveryEvidenceSource()));
            var result = await recovery.RunAsync(cancellation.Token);
            if (result.Status is StartupRecoveryStatus.ManualInspectionRequired
                or StartupRecoveryStatus.JournalUnavailable or StartupRecoveryStatus.LeaseUnavailable)
                viewModel.ShowNotice(result.Status == StartupRecoveryStatus.ManualInspectionRequired
                    ? result.Message + " Open Recovery… to inspect the journal; no files will be moved."
                    : result.Message);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException)
        {
            viewModel.ShowNotice(
                "Startup recovery could not run. No files were changed; file changes remain disabled.");
        }
        catch (Exception)
        {
            viewModel.ShowNotice(
                "Startup recovery could not run. No files were changed; file changes remain disabled.");
        }
    }

    private void BrowseSource_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a source folder" };
        if (dialog.ShowDialog(this) != true) return;
        viewModel.Source = dialog.FolderName;
        viewModel.Destination = dialog.FolderName;
    }

    private void BrowseDestination_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a destination folder" };
        if (dialog.ShowDialog(this) == true) viewModel.Destination = dialog.FolderName;
    }

    private async void CheckFolders_Click(object sender, RoutedEventArgs e) =>
        await viewModel.CheckAsync(cancellation.Token);

    private async void Scan_Click(object sender, RoutedEventArgs e) =>
        await viewModel.ScanAsync(cancellation.Token);

    private void Cancel_Click(object sender, RoutedEventArgs e) => viewModel.Cancel();

    private async void Organize_Click(object sender, RoutedEventArgs e)
    {
        var review = viewModel.CurrentReview;
        if (review is null || viewModel.IncludedCount == 0) return;
        var confirmation = new ExecutionConfirmationWindow(review.Plan, viewModel.IncludedCount,
            viewModel.IncludedBytes) { Owner = this };
        if (confirmation.ShowDialog() != true) return;

        var progress = new Progress<ExecutionProgress>(viewModel.ShowExecutionProgress);
        await viewModel.ExecuteAsync(progress, cancellation.Token);
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => viewModel.SelectAllRows();

    private void SelectNone_Click(object sender, RoutedEventArgs e) => viewModel.SelectNoRows();

    private void ClearFilters_Click(object sender, RoutedEventArgs e) => viewModel.ClearFilters();

    private void History_Click(object sender, RoutedEventArgs e)
    {
        var window = new HistoryWindow(journal, undoService) { Owner = this };
        window.ShowDialog();
    }

    private void Recovery_Click(object sender, RoutedEventArgs e)
    {
        var window = new RecoveryWindow(journal) { Owner = this };
        window.ShowDialog();
    }

    private void Rules_Click(object sender, RoutedEventArgs e)
    {
        var window = new RulesWindow(viewModel.Rules) { Owner = this };
        if (window.ShowDialog() != true || window.Result is null) return;
        viewModel.ApplyRules(window.Result);
        SavePreferences();
    }

    private void Exclusions_Click(object sender, RoutedEventArgs e)
    {
        var window = new ExclusionsWindow(viewModel.Exclusions) { Owner = this };
        if (window.ShowDialog() != true || window.Result is null) return;
        viewModel.ApplyExclusions(window.Result);
        SavePreferences();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(settings) { Owner = this };
        if (window.ShowDialog() != true || window.Result is null) return;
        settings = window.Result;
        applyingSettings = true;
        try { viewModel.ApplySettings(settings, invalidatePreviewOnScanChange: true); }
        finally { applyingSettings = false; }
        ThemeService.Apply(settings.Theme);
        SavePreferences();
    }

    private void About_Click(object sender, RoutedEventArgs e) =>
        new AboutWindow { Owner = this }.ShowDialog();
}
