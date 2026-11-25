using System.Windows;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Composition root for the read-only preview. No executor or journal is created in this build.
/// </summary>
public partial class MainWindow : Window
{
    private readonly OrganizerViewModel viewModel;
    private readonly CancellationTokenSource cancellation = new();

    public MainWindow()
    {
        InitializeComponent();
        var validator = new RootValidator(new WindowsRootInspection());
        viewModel = new OrganizerViewModel(validator,
            new PreviewService(new WindowsSafeScanSource(validator), new SystemClock()));
        DataContext = viewModel;
        Closed += (_, _) => { cancellation.Cancel(); cancellation.Dispose(); };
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
}
