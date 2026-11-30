using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>Display-only history row. Paths are shown in full because recovery needs them.</summary>
public sealed class HistoryRunRow(JournalRunSummary summary)
{
    public JournalRunSummary Summary { get; } = summary;
    public Guid RunId => Summary.Run.RunId;
    public string Created => Summary.Run.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public string Status => Summary.Run.Status switch
    {
        JournalRunStatus.Running => "Running",
        JournalRunStatus.Completed => "Completed",
        JournalRunStatus.Cancelled => "Cancelled",
        JournalRunStatus.Failed => "Failed",
        JournalRunStatus.RecoveryRequired => "Recovery required",
        JournalRunStatus.Reconciled => "Reconciled",
        _ => Summary.Run.Status.ToString()
    };
    public int Total => Summary.Total;
    public int Completed => Summary.Completed;
    public int Skipped => Summary.Skipped;
    public int Failed => Summary.Failed;
    public string Attention => Summary.RequiresAttention ? "Needs attention" : "—";
    public string Source => Summary.Run.SourceRoot;
    public string Destination => Summary.Run.DestinationRoot;
    public string Error => Summary.Run.ErrorMessage ?? string.Empty;
    public Guid? UndoOfRunId => Summary.Run.UndoOfRunId;
    public bool IsUndoRun => UndoOfRunId is not null;
}

public sealed class HistoryOperationRow(JournalOperation operation)
{
    public int Sequence => operation.Sequence;
    public string Status => operation.Status.ToString();
    public string Original => operation.OriginalPath;
    public string Destination => operation.DestinationPath;
    public string Updated => operation.UpdatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public string Error => operation.ErrorMessage ?? string.Empty;
}

/// <summary>Read-only history view model. It never executes, moves or undoes anything.</summary>
public sealed class HistoryViewModel(SqliteJournal journal) : INotifyPropertyChanged
{
    private const int RunLimit = 200;
    private HistoryRunRow? selectedRun;
    private string status = "Loading local history…";
    private bool isBusy;

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<HistoryRunRow> Runs { get; } = [];
    public ObservableCollection<HistoryOperationRow> Operations { get; } = [];

    public HistoryRunRow? SelectedRun
    {
        get => selectedRun;
        set
        {
            if (ReferenceEquals(selectedRun, value)) return;
            selectedRun = value;
            Changed();
            Changed(nameof(CanUndo));
        }
    }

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
            Changed(nameof(CanExport));
            Changed(nameof(CanUndo));
        }
    }

    public bool CanExport => Runs.Count > 0 && !IsBusy;

    /// <summary>
    /// Undo is offered for any completed, non-undo run. The service re-reads the journal, refuses an
    /// unfinished or ambiguous earlier undo, and builds a plan only for files not already reversed.
    /// </summary>
    public bool CanUndo => !IsBusy && SelectedRun is { IsUndoRun: false } row &&
        row.Summary.Run.Status == JournalRunStatus.Completed;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        Status = "Loading local history…";
        try
        {
            await journal.InitializeAsync(cancellationToken).ConfigureAwait(true);
            var runs = await journal.GetRecentRunsAsync(RunLimit, cancellationToken).ConfigureAwait(true);
            Runs.Clear();
            Operations.Clear();
            foreach (var run in runs) Runs.Add(new(run));
            Changed(nameof(CanUndo));
            if (Runs.Count == 0)
            {
                Status = "No runs have been recorded yet.";
                return;
            }
            Status = $"{Runs.Count} run(s), newest first. Paths are shown for local recovery only.";
            SelectedRun = Runs[0];
            await LoadOperationsAsync(SelectedRun, cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Status = "History loading was cancelled.";
        }
        catch (JournalUnavailableException)
        {
            Status = "The operation journal is unavailable, so history cannot be shown.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException)
        {
            Status = "History could not be read. No files were changed.";
        }
        finally { IsBusy = false; }
    }

    /// <summary>Writes the displayed runs to a new file. It never overwrites an existing file.</summary>
    public async Task ExportAsync(string path, CancellationToken cancellationToken)
    {
        if (Runs.Count == 0)
        {
            Status = "There is nothing to export.";
            return;
        }
        var created = false;
        try
        {
            var entries = new List<HistoryCsvRun>(Runs.Count);
            foreach (var run in Runs)
            {
                var operations = await journal.GetOperationsAsync(run.RunId, cancellationToken)
                    .ConfigureAwait(true);
                entries.Add(new(run.Summary, operations));
            }
            var csv = HistoryCsv.Format(entries);
            var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                16 * 1024, FileOptions.Asynchronous);
            created = true;
            await using var writer = new StreamWriter(stream,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            await writer.WriteAsync(csv.AsMemory(), cancellationToken).ConfigureAwait(true);
            Status = $"Exported {Runs.Count} run(s) to {Path.GetFileName(path)}.";
        }
        catch (IOException) when (!created && File.Exists(path))
        {
            Status = "A file with that name already exists. Choose a new name; nothing was overwritten.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (created) TryDelete(path);
            Status = "History export was cancelled.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException)
        {
            if (created) TryDelete(path);
            Status = "History could not be exported. Existing files were not changed.";
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void BeginUndo()
    {
        IsBusy = true;
        Status = "Undoing the selected run…";
    }

    public void ShowUndoProgress(ExecutionProgress progress) =>
        Status = $"Undoing… {progress.Completed}/{progress.Total} · {progress.Moved} moved back · " +
                 $"{progress.Skipped} skipped · {progress.Failed} failed · " +
                 $"{progress.CurrentFile ?? "finishing"}";

    public void ReportStatus(string message) => Status = message;

    public async Task LoadOperationsAsync(HistoryRunRow? run, CancellationToken cancellationToken)
    {
        Operations.Clear();
        if (run is null) return;
        try
        {
            var operations = await journal.GetOperationsAsync(run.RunId, cancellationToken)
                .ConfigureAwait(true);
            foreach (var operation in operations) Operations.Add(new(operation));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (JournalUnavailableException)
        {
            Status = "Operations for this run could not be read from the journal.";
        }
    }

    private void Changed([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new(property));
}
