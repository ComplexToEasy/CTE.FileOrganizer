using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>Display-only recovery operation row. Paths are shown because inspection needs them.</summary>
public sealed class RecoveryOperationRow(RecoveryOperationView view)
{
    public int Sequence => view.Sequence;
    public string Status => view.StatusText;
    public string Original => view.OriginalPath;
    public string Destination => view.DestinationPath;
    public string Rule => view.MatchedRule ?? "—";
    public string Updated => view.UpdatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public string Error => view.ErrorMessage ?? string.Empty;
    public bool NeedsAttention => view.NeedsAttention;
}

/// <summary>Display-only recovery run row.</summary>
public sealed class RecoveryRunRow(RecoveryRunView view)
{
    public RecoveryRunView View { get; } = view;
    public Guid RunId => View.RunId;
    public string Created => View.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public string Status => View.StatusText;
    public string Attention => View.NeedsAttention ? "Needs inspection" : "No action needed";
    public string Headline => View.Headline;
    public string Source => View.SourceRoot;
    public string Destination => View.DestinationRoot;
    public string Error => View.ErrorMessage ?? string.Empty;
    public int Unresolved => View.Unresolved;
    public int Recovered => View.Recovered;
    public int NotExecuted => View.NotExecuted;
    public IReadOnlyList<RecoveryOperationRow> Operations { get; } =
        view.Operations.Select(item => new RecoveryOperationRow(item)).ToArray();
}

/// <summary>
/// Read-only recovery inspection. It reads unfinished journal runs and never retries, moves, deletes
/// or undoes anything.
/// </summary>
public sealed class RecoveryViewModel(SqliteJournal journal) : INotifyPropertyChanged
{
    private RecoveryRunRow? selectedRun;
    private string status = "Reading unfinished journal runs…";
    private bool isBusy;

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<RecoveryRunRow> Runs { get; } = [];

    public RecoveryRunRow? SelectedRun
    {
        get => selectedRun;
        set
        {
            if (ReferenceEquals(selectedRun, value)) return;
            selectedRun = value;
            Changed();
            Changed(nameof(HasSelection));
        }
    }

    public bool HasSelection => selectedRun is not null;

    public string Status
    {
        get => status;
        private set { if (status == value) return; status = value; Changed(); }
    }

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (isBusy == value) return;
            isBusy = value;
            Changed();
            Changed(nameof(CanRefresh));
        }
    }

    public bool CanRefresh => !IsBusy;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = "Reading unfinished journal runs…";
        try
        {
            await journal.InitializeAsync(cancellationToken).ConfigureAwait(true);
            var runs = await journal.GetUnfinishedRunsAsync(cancellationToken).ConfigureAwait(true);
            SelectedRun = null;
            Runs.Clear();
            foreach (var run in runs)
            {
                var operations = await journal.GetOperationsAsync(run.RunId, cancellationToken)
                    .ConfigureAwait(true);
                Runs.Add(new(RecoveryInspection.Build(run, operations)));
            }

            SelectedRun = Runs.FirstOrDefault();
            Status = Runs.Count == 0
                ? "No unfinished or recovery-required runs were found. No files were changed."
                : $"{Runs.Count} unfinished run(s). This view only reads the journal; it does not " +
                  "retry, move, delete or undo anything.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Status = "Recovery inspection was cancelled.";
        }
        catch (JournalUnavailableException)
        {
            Status = "The operation journal is unavailable, so recovery cannot be inspected.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException)
        {
            Status = "Recovery details could not be read. No files were changed.";
        }
        finally { IsBusy = false; }
    }

    private void Changed([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new(property));
}
