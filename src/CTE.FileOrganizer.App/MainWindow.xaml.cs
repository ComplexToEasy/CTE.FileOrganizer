using System.IO;
using System.Windows;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Composition root for the read-only preview and startup reconciliation. No executor is created in
/// this build, so Organize remains disabled.
/// </summary>
public partial class MainWindow : Window
{
    private readonly OrganizerViewModel viewModel;
    private readonly SqliteJournal journal;
    private readonly CancellationTokenSource cancellation = new();

    public MainWindow()
    {
        InitializeComponent();
        var validator = new RootValidator(new WindowsRootInspection());
        viewModel = new OrganizerViewModel(validator,
            new PreviewService(new WindowsSafeScanSource(validator), new SystemClock()));
        journal = new SqliteJournal(JournalLocations.DefaultDatabasePath, new SystemClock());
        DataContext = viewModel;
        Loaded += async (_, _) => await RunStartupRecoveryAsync();
        Closed += (_, _) =>
        {
            cancellation.Cancel();
            cancellation.Dispose();
            journal.Dispose();
        };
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
                viewModel.ShowRecoveryNotice(result.Message);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException)
        {
            viewModel.ShowRecoveryNotice(
                "Startup recovery could not run. No files were changed; file changes remain disabled.");
        }
        catch (Exception)
        {
            viewModel.ShowRecoveryNotice(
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

    private void SelectAll_Click(object sender, RoutedEventArgs e) => viewModel.SelectAllRows();

    private void SelectNone_Click(object sender, RoutedEventArgs e) => viewModel.SelectNoRows();

    private void History_Click(object sender, RoutedEventArgs e)
    {
        var window = new HistoryWindow(journal) { Owner = this };
        window.ShowDialog();
    }
}
