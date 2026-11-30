using System.IO;
using System.Windows;
using System.Windows.Controls;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Local history with an explicit, confirmed undo for one completed run. Viewing and exporting never
/// change files; undo requires a separate confirmation and re-verifies every file before moving it.
/// </summary>
public partial class HistoryWindow : Window
{
    private readonly HistoryViewModel viewModel;
    private readonly UndoService undoService;
    private readonly CancellationTokenSource cancellation = new();

    public HistoryWindow(SqliteJournal journal, UndoService undoService)
    {
        InitializeComponent();
        this.undoService = undoService;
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

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        var row = viewModel.SelectedRun;
        if (row is null || !viewModel.CanUndo) return;
        try
        {
            var preparation = await undoService.PrepareAsync(row.RunId, cancellation.Token);
            var confirmation = new UndoConfirmationWindow(preparation) { Owner = this };
            if (confirmation.ShowDialog() != true) return;

            viewModel.BeginUndo();
            var progress = new Progress<ExecutionProgress>(viewModel.ShowUndoProgress);
            var report = await undoService.ExecuteAsync(preparation, true, progress,
                cancellation.Token);
            var message = UndoReportText.Describe(report);
            await viewModel.LoadAsync(cancellation.Token);
            viewModel.ReportStatus(message);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (InvalidOperationException ex)
        {
            viewModel.ReportStatus(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException or JournalUnavailableException)
        {
            viewModel.ReportStatus(
                "Undo could not start safely. No files were changed; open Recovery… if a run may be unfinished.");
        }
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
