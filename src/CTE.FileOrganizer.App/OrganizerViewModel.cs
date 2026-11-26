using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.App;

/// <summary>A preview row whose include state is constrained by the immutable plan review.</summary>
public sealed class PreviewRow : INotifyPropertyChanged
{
    private readonly Action<PreviewRow, bool> toggle;
    private bool isIncluded;

    public PreviewRow(int index, PlannedOperation operation, bool isIncluded, Action<PreviewRow, bool> toggle)
    {
        Index = index;
        this.toggle = toggle;
        this.isIncluded = isIncluded;
        FileName = operation.Source.FileName;
        Source = operation.Source.FullPath;
        Category = operation.MatchedRule ?? "—";
        Destination = operation.Destination ?? "—";
        Size = OrganizerViewModel.FormatSize(operation.Source.SizeBytes);
        Modified = operation.Source.LastModifiedLocal.ToString("g", CultureInfo.CurrentCulture);
        StatusCode = operation.Status;
        Status = OrganizerViewModel.DisplayStatus(operation.Status);
        Reason = operation.Reason;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public int Index { get; }
    public string FileName { get; }
    public string Source { get; }
    public string Category { get; }
    public string Destination { get; }
    public string Size { get; }
    public string Modified { get; }
    public PlanStatus StatusCode { get; }
    public string Status { get; }
    public string Reason { get; }
    public bool CanInclude => StatusCode == PlanStatus.Ready;

    public bool IsIncluded
    {
        get => isIncluded;
        set
        {
            if (isIncluded == value) return;
            if (!CanInclude)
            {
                // The grid still lets a disabled-looking cell be clicked; report the unchanged value.
                PropertyChanged?.Invoke(this, new(nameof(IsIncluded)));
                return;
            }
            isIncluded = value;
            PropertyChanged?.Invoke(this, new(nameof(IsIncluded)));
            toggle(this, value);
        }
    }

    internal void SetIncluded(bool value)
    {
        if (isIncluded == value) return;
        isIncluded = value;
        PropertyChanged?.Invoke(this, new(nameof(IsIncluded)));
    }
}

/// <summary>Folder selection, preliminary validation and a read-only preview. Execution is not implemented.</summary>
public sealed class OrganizerViewModel(RootValidator validator, PreviewService preview) : INotifyPropertyChanged
{
    private static readonly IReadOnlyList<FolderMode> Modes = Enum.GetValues<FolderMode>();
    private static readonly IReadOnlyList<ConflictPolicy> Conflicts = Enum.GetValues<ConflictPolicy>();

    private string source = string.Empty, destination = string.Empty;
    private string status = "Choose source and destination folders to check them.";
    private string recoveryNotice = string.Empty;
    private string summary = string.Empty;
    private string recoveryNotice = string.Empty;
    private bool isBusy, recursive = true;
    private FolderMode selectedMode = FolderMode.Category;
    private ConflictPolicy selectedConflict = ConflictPolicy.Skip;
    private PlanReview? review;
    private Guid reviewRevision;
    private CancellationTokenSource? operation;

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<PreviewRow> PreviewRows { get; } = [];

    public IReadOnlyList<FolderMode> AvailableModes => Modes;
    public IReadOnlyList<ConflictPolicy> AvailableConflicts => Conflicts;

    public string Source
    {
        get => source;
        set { if (source == value) return; source = value; Invalidate(); Changed(); }
    }

    public string Destination
    {
        get => destination;
        set { if (destination == value) return; destination = value; Invalidate(); Changed(); }
    }

    public bool Recursive
    {
        get => recursive;
        set { if (recursive == value) return; recursive = value; Invalidate(); Changed(); }
    }

    public FolderMode SelectedMode
    {
        get => selectedMode;
        set { if (selectedMode == value) return; selectedMode = value; Invalidate(); Changed(); }
    }

    public ConflictPolicy SelectedConflict
    {
        get => selectedConflict;
        set { if (selectedConflict == value) return; selectedConflict = value; Invalidate(); Changed(); }
    }

    public string Status
    {
        get => status;
        private set { if (status == value) return; status = value; Changed(); }
    }

    public string Summary
    {
        get => summary;
        private set { if (summary == value) return; summary = value; Changed(); }
    }

    /// <summary>A path-free startup recovery message. Empty when no unfinished run was found.</summary>
    public string RecoveryNotice
    {
        get => recoveryNotice;
        private set
        {
            if (recoveryNotice == value) return;
            recoveryNotice = value;
            Changed();
            Changed(nameof(HasRecoveryNotice));
        }
    }

    public bool HasRecoveryNotice => !string.IsNullOrWhiteSpace(RecoveryNotice);

    public void SetRecoveryNotice(string notice) => RecoveryNotice = notice;

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (isBusy == value) return;
            isBusy = value;
            Changed();
            Changed(nameof(CanCheck));
            Changed(nameof(CanScan));
            Changed(nameof(CanCancel));
            Changed(nameof(CanSelectRows));
        }
    }

    public bool CanCheck => !IsBusy && !string.IsNullOrWhiteSpace(Source) && !string.IsNullOrWhiteSpace(Destination);
    public bool CanScan => CanCheck;
    public bool CanCancel => IsBusy;
    public bool CanSelectRows => !IsBusy && PreviewRows.Count > 0;

    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (!CanCheck) return;
        var sourceAtStart = Source;
        var destinationAtStart = Destination;
        IsBusy = true;
        var token = BeginOperation(cancellationToken);
        Status = "Checking selected folders…";
        try
        {
            var result = await Task.Run(() => validator.ValidateAsync(sourceAtStart, destinationAtStart, token), token);
            if (Source != sourceAtStart || Destination != destinationAtStart)
                Status = "Folder selection changed; check the folders again.";
            else
                Status = result.IsValid
                    ? "Folders passed preliminary checks. Scan & Preview is available; execution is not implemented."
                    : result.Reason;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Status = "Folder check cancelled."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        { Status = "The selected folders could not be checked."; }
        finally { EndOperation(); IsBusy = false; }
    }

    public async Task ScanAsync(CancellationToken cancellationToken)
    {
        if (!CanScan) return;
        var sourceAtStart = Source;
        var destinationAtStart = Destination;
        var recursiveAtStart = Recursive;
        var modeAtStart = SelectedMode;
        var conflictAtStart = SelectedConflict;

        IsBusy = true;
        var token = BeginOperation(cancellationToken);
        Summary = string.Empty;
        Status = "Scanning…";
        try
        {
            var progress = new Progress<ScanProgress>(item =>
                Status = $"Scanning… {item.ScannedFiles} files, {FormatSize(item.ScannedBytes)}.");
            var result = await preview.CreateAsync(sourceAtStart, destinationAtStart, recursiveAtStart,
                BuiltInRules.Create(), modeAtStart, conflictAtStart, progress, token);

            if (Source != sourceAtStart || Destination != destinationAtStart || Recursive != recursiveAtStart ||
                SelectedMode != modeAtStart || SelectedConflict != conflictAtStart)
            {
                Status = "Settings changed during the scan; scan again to refresh the preview.";
                return;
            }

            reviewRevision = Guid.NewGuid();
            review = PlanReview.Create(result.Plan, reviewRevision);
            PreviewRows.Clear();
            for (var index = 0; index < review.Plan.Operations.Count; index++)
            {
                var operation = review.Plan.Operations[index];
                PreviewRows.Add(new(index, operation, review.IncludedIndexes.Contains(index), ToggleInclude));
            }
            Changed(nameof(CanSelectRows));
            UpdateSummary();
            Status = "Preview is read-only. Choose files to include; organizing is not implemented in this build.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = "Scan cancelled.";
        }
        catch (InvalidOperationException ex)
        {
            Status = ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or
                                   System.Security.SecurityException)
        {
            Status = "The selected folders could not be scanned safely. No files were changed.";
        }
        finally { EndOperation(); IsBusy = false; }
    }

    public void Cancel() => operation?.Cancel();

    public void SelectAllRows()
    {
        if (review is null || IsBusy) return;
        review = PlanReview.Create(review.Plan, review.SettingsRevision);
        foreach (var row in PreviewRows) row.SetIncluded(row.CanInclude);
        UpdateSummary();
    }

    public void SelectNoRows()
    {
        if (review is null || IsBusy) return;
        foreach (var index in review.IncludedIndexes.ToArray())
            review = review.WithIncluded(index, false);
        foreach (var row in PreviewRows) row.SetIncluded(false);
        UpdateSummary();
    }

    private void ToggleInclude(PreviewRow row, bool include)
    {
        if (review is null || review.IsStale(reviewRevision)) { row.SetIncluded(!include); return; }
        try
        {
            review = review.WithIncluded(row.Index, include);
            UpdateSummary();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            row.SetIncluded(!include);
        }
    }

    internal static string DisplayStatus(PlanStatus status) => status switch
    {
        PlanStatus.Ready => "Ready",
        PlanStatus.Unmatched => "Unmatched",
        PlanStatus.Conflict => "Conflict",
        PlanStatus.Invalid => "Invalid",
        _ => "Unknown"
    };

    internal static string FormatSize(long bytes)
    {
        if (bytes < 0) return "—";
        if (bytes < 1024) return $"{bytes} B";
        double value = bytes;
        foreach (var unit in new[] { "KB", "MB", "GB", "TB" })
        {
            value /= 1024;
            if (value < 1024) return $"{value:0.#} {unit}";
        }
        return $"{value:0.#} PB";
    }

    private void UpdateSummary()
    {
        if (review is null) { Summary = string.Empty; return; }
        var operations = review.Plan.Operations;
        var ready = operations.Count(item => item.Status == PlanStatus.Ready);
        var unmatched = operations.Count(item => item.Status == PlanStatus.Unmatched);
        var conflicts = operations.Count(item => item.Status == PlanStatus.Conflict);
        var invalid = operations.Count(item => item.Status == PlanStatus.Invalid);
        Summary = operations.Count == 0
            ? "No files were found in the selected folder."
            : $"{operations.Count} files scanned · {ready} ready · {review.IncludedCount} included " +
              $"({FormatSize(review.IncludedBytes)}) · {unmatched} unmatched · {conflicts} conflicts · {invalid} invalid";
    }

    private CancellationToken BeginOperation(CancellationToken external)
    {
        operation?.Dispose();
        operation = CancellationTokenSource.CreateLinkedTokenSource(external);
        return operation.Token;
    }

    private void EndOperation()
    {
        operation?.Dispose();
        operation = null;
    }

    private void Invalidate()
    {
        review = null;
        reviewRevision = Guid.Empty;
        if (PreviewRows.Count > 0) PreviewRows.Clear();
        Summary = string.Empty;
        Status = "Settings changed; check or scan again.";
        Changed(nameof(CanCheck));
        Changed(nameof(CanScan));
        Changed(nameof(CanSelectRows));
    }

    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}
