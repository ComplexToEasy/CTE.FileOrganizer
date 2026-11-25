using System.Windows;
using System.Windows.Controls;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>Read-only local history. It never executes, moves or undoes anything.</summary>
public partial class HistoryWindow : Window
{
    private readonly HistoryViewModel viewModel;
    private readonly CancellationTokenSource cancellation = new();

    public HistoryWindow(SqliteJournal journal)
    {
        InitializeComponent();
        viewModel = new HistoryViewModel(journal);
        DataContext = viewModel;
        Loaded += async (_, _) => await viewModel.LoadAsync(cancellation.Token);
        Closed += (_, _) => { cancellation.Cancel(); cancellation.Dispose(); };
    }

    private async void Runs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        try
        {
            await viewModel.LoadOperationsAsync(viewModel.SelectedRun, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanExport) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export local history",
            Filter = "CSV files (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            OverwritePrompt = false,
            FileName = $"cte-file-organizer-history-{DateTime.Now:yyyyMMdd-HHmmss}.csv"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            await viewModel.ExportAsync(dialog.FileName, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
