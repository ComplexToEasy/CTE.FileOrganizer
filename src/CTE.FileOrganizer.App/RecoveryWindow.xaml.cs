using System.Windows;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>Read-only recovery inspection. It never retries, moves, deletes or undoes anything.</summary>
public partial class RecoveryWindow : Window
{
    private readonly RecoveryViewModel viewModel;
    private readonly CancellationTokenSource cancellation = new();

    public RecoveryWindow(SqliteJournal journal)
    {
        InitializeComponent();
        viewModel = new RecoveryViewModel(journal);
        DataContext = viewModel;
        Loaded += async (_, _) => await viewModel.LoadAsync(cancellation.Token);
        Closed += (_, _) => { cancellation.Cancel(); cancellation.Dispose(); };
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await viewModel.LoadAsync(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }
}
