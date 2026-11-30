using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Data;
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
        Operation = operation;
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
    public PlannedOperation Operation { get; }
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

/// <summary>One status-filter choice shown in the preview toolbar.</summary>
public sealed record StatusOption(string Label, PreviewStatusFilter Value);

/// <summary>One category-filter choice. A null value means every category.</summary>
public sealed record CategoryOption(string Label, string? Value);

/// <summary>One appearance choice shown in the toolbar.</summary>
public sealed record ThemeOption(string Label, AppTheme Value);

/// <summary>Folder selection, preliminary validation, a read-only preview and explicitly confirmed execution.</summary>
public sealed class OrganizerViewModel : INotifyPropertyChanged
{
    private static readonly IReadOnlyList<FolderMode> Modes = Enum.GetValues<FolderMode>();
    private static readonly IReadOnlyList<ConflictPolicy> Conflicts = Enum.GetValues<ConflictPolicy>();
    private static readonly IReadOnlyList<StatusOption> StatusOptionsList =
    [
        new("All statuses", PreviewStatusFilter.All),
        new("Ready", PreviewStatusFilter.Ready),
        new("Unmatched", PreviewStatusFilter.Unmatched),
        new("Conflict", PreviewStatusFilter.Conflict),
        new("Invalid", PreviewStatusFilter.Invalid)
    ];
    private static readonly IReadOnlyList<ThemeOption> Themes =
    [
        new("System theme", AppTheme.System),
        new("Light", AppTheme.Light),
        new("Dark", AppTheme.Dark)
    ];

    private readonly RootValidator validator;
    private readonly PreviewService preview;
    private readonly PlanExecutor executor;

    private string source = string.Empty, destination = string.Empty;
    private string status = "Choose source and destination folders to check them.";
    private string notice = string.Empty;
    private string summary = string.Empty;
    private string searchText = string.Empty;
    private bool isBusy, recursive = true;
    private FolderMode selectedMode = FolderMode.Category;
    private ConflictPolicy selectedConflict = ConflictPolicy.Skip;
    private IReadOnlyList<OrganizationRule> rules = BuiltInRules.Create();
    private ExclusionRules exclusions = ExclusionRules.None;
    private StatusOption selectedStatus = StatusOptionsList[0];
    private CategoryOption selectedCategory = new("All categories", null);
    private AppTheme selectedTheme = AppTheme.System;
    private PlanReview? review;
    private Guid reviewRevision;
    private CancellationTokenSource? operation;

    public OrganizerViewModel(RootValidator validator, PreviewService preview, PlanExecutor executor)
    {
        this.validator = validator;
        this.preview = preview;
        this.executor = executor;
        PreviewView = CollectionViewSource.GetDefaultView(PreviewRows);
        PreviewView.Filter = item => item is PreviewRow row && CurrentFilter.Matches(row.Operation);
        CategoryOptions.Add(selectedCategory);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<PreviewRow> PreviewRows { get; } = [];
    public ICollectionView PreviewView { get; }
    public IReadOnlyList<StatusOption> StatusOptions => StatusOptionsList;
    public ObservableCollection<CategoryOption> CategoryOptions { get; } = [];

    public IReadOnlyList<FolderMode> AvailableModes => Modes;
    public IReadOnlyList<ConflictPolicy> AvailableConflicts => Conflicts;
    public IReadOnlyList<OrganizationRule> Rules => rules;
    public ExclusionRules Exclusions => exclusions;
    public IReadOnlyList<ThemeOption> ThemeOptions => Themes;

    /// <summary>The reviewed plan currently shown, or null when there is no fresh preview.</summary>
    public PlanReview? CurrentReview => review;
    public Guid CurrentReviewRevision => reviewRevision;
    public int IncludedCount => review?.IncludedCount ?? 0;
    public long IncludedBytes => review?.IncludedBytes ?? 0;

    /// <summary>Appearance only. Changing it never invalidates the preview or touches files.</summary>
    public AppTheme SelectedTheme
    {
        get => selectedTheme;
        set { if (selectedTheme == value) return; selectedTheme = value; Changed(); }
    }

    public string SearchText
    {
        get => searchText;
        set
        {
            var text = value ?? string.Empty;
            if (searchText == text) return;
            searchText = text;
            Changed();
            Changed(nameof(IsFilterActive));
            RefreshPreviewView();
        }
    }

    public StatusOption SelectedStatusOption
    {
        get => selectedStatus;
        set
        {
            if (value is null || selectedStatus == value) return;
            selectedStatus = value;
            Changed();
            Changed(nameof(IsFilterActive));
            RefreshPreviewView();
        }
    }

    public CategoryOption SelectedCategoryOption
    {
        get => selectedCategory;
        set
        {
            if (value is null || selectedCategory == value) return;
            selectedCategory = value;
            Changed();
            Changed(nameof(IsFilterActive));
            RefreshPreviewView();
        }
    }

    private PreviewFilter CurrentFilter => new(searchText, selectedStatus.Value, selectedCategory.Value);

    public void ClearFilters()
    {
        searchText = string.Empty;
        selectedStatus = StatusOptionsList[0];
        selectedCategory = CategoryOptions.Count > 0 ? CategoryOptions[0] : new("All categories", null);
        Changed(nameof(SearchText));
        Changed(nameof(SelectedStatusOption));
        Changed(nameof(SelectedCategoryOption));
        Changed(nameof(IsFilterActive));
        RefreshPreviewView();
    }

    private void RefreshPreviewView()
    {
        PreviewView.Refresh();
        Changed(nameof(CanSelectRows));
        UpdateSummary();
    }

    private void RebuildCategories()
    {
        var previous = selectedCategory.Value;
        var all = new CategoryOption("All categories", null);
        CategoryOptions.Clear();
        CategoryOptions.Add(all);
        if (review is not null)
        {
            foreach (var name in review.Plan.Operations
                         .Select(item => item.MatchedRule)
                         .Where(name => !string.IsNullOrWhiteSpace(name))
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
                CategoryOptions.Add(new CategoryOption(name!, name));
        }

        selectedCategory = CategoryOptions.FirstOrDefault(item =>
            string.Equals(item.Value, previous, StringComparison.OrdinalIgnoreCase)) ?? all;
        Changed(nameof(SelectedCategoryOption));
        Changed(nameof(IsFilterActive));
    }

    /// <summary>
    /// Applies loaded or edited preferences. Startup applies them before the first scan without
    /// clearing anything. A dialog save passes <paramref name="invalidatePreviewOnScanChange"/> so a
    /// changed rule, exclusion or scan option cannot leave an older preview actionable; a theme-only
    /// change keeps the review.
    /// </summary>
    public void ApplySettings(AppSettings settings, bool invalidatePreviewOnScanChange = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var scanChanged = recursive != settings.Recursive ||
                          selectedMode != settings.Mode ||
                          selectedConflict != settings.ConflictPolicy ||
                          !ReferenceEquals(rules, settings.Rules) ||
                          !ReferenceEquals(exclusions, settings.Exclusions);
        rules = settings.Rules;
        exclusions = settings.Exclusions;
        recursive = settings.Recursive;
        selectedMode = settings.Mode;
        selectedConflict = settings.ConflictPolicy;
        selectedTheme = settings.Theme;
        Changed(nameof(Rules));
        Changed(nameof(Exclusions));
        Changed(nameof(Recursive));
        Changed(nameof(SelectedMode));
        Changed(nameof(SelectedConflict));
        Changed(nameof(SelectedTheme));
        if (invalidatePreviewOnScanChange && scanChanged) Invalidate();
    }

    /// <summary>Replaces the rule list and invalidates any preview built with the previous rules.</summary>
    public void ApplyRules(IReadOnlyList<OrganizationRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        this.rules = rules;
        Changed(nameof(Rules));
        Invalidate();
    }

    /// <summary>Replaces scan-time exclusions and invalidates any preview built with the old set.</summary>
    public void ApplyExclusions(ExclusionRules exclusions)
    {
        ArgumentNullException.ThrowIfNull(exclusions);
        this.exclusions = exclusions;
        Changed(nameof(Exclusions));
        Invalidate();
    }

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

    /// <summary>A path-free local warning banner for recovery and preference problems. Empty when clear.</summary>
    public string Notice
    {
        get => notice;
        private set
        {
            if (notice == value) return;
            notice = value;
            Changed();
            Changed(nameof(HasNotice));
        }
    }

    public bool HasNotice => !string.IsNullOrWhiteSpace(Notice);

    public void ShowNotice(string notice) => Notice = notice;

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
            Changed(nameof(CanOrganize));
        }
    }

    public bool CanCheck => !IsBusy && !string.IsNullOrWhiteSpace(Source) && !string.IsNullOrWhiteSpace(Destination);
    public bool CanScan => CanCheck;
    public bool CanCancel => IsBusy;
    public bool CanSelectRows => !IsBusy && VisibleCount > 0;
    public bool CanOrganize => !IsBusy && review is not null && !review.IsStale(reviewRevision) &&
                               review.IncludedCount > 0;
    public int VisibleCount => PreviewRows.Count(row => CurrentFilter.Matches(row.Operation));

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
                    ? "Folders passed preliminary checks. Scan & Preview is available."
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
        var exclusionsAtStart = exclusions;

        IsBusy = true;
        var token = BeginOperation(cancellationToken);
        Summary = string.Empty;
        Status = "Scanning…";
        try
        {
            var progress = new Progress<ScanProgress>(item =>
                Status = $"Scanning… {item.ScannedFiles} files, {FormatSize(item.ScannedBytes)}.");
            var result = await preview.CreateAsync(sourceAtStart, destinationAtStart, recursiveAtStart,
                Rules, modeAtStart, conflictAtStart, progress, token, exclusionsAtStart);

            if (Source != sourceAtStart || Destination != destinationAtStart || Recursive != recursiveAtStart ||
                SelectedMode != modeAtStart || SelectedConflict != conflictAtStart ||
                !ReferenceEquals(exclusions, exclusionsAtStart))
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
            RebuildCategories();
            RefreshPreviewView();
            Status = "Preview is ready. Choose files to include, then Organize files.";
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

    /// <summary>
    /// Executes the reviewed plan after the shell has shown and accepted an explicit confirmation.
    /// The preview is always cleared afterwards because files may have moved, even on cancellation.
    /// </summary>
    public async Task<ExecutionReport?> ExecuteAsync(IProgress<ExecutionProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (review is null || review.IsStale(reviewRevision) || review.IncludedCount == 0 || IsBusy)
            return null;
        var reviewed = review;
        var revision = reviewRevision;
        IsBusy = true;
        var token = BeginOperation(cancellationToken);
        Status = "Organizing selected files…";
        try
        {
            var report = await executor.ExecuteAsync(reviewed, revision, true, progress, token);
            ClearAfterExecution(ExecutionReportText.Describe(report));
            if (report.RecoveryRequired)
                Notice = "An operation outcome is uncertain. Open Recovery… to inspect the journal; " +
                         "no automatic retry will run.";
            else if (report.RootChanged)
                Notice = "The reviewed folders changed during organizing. Scan again before continuing.";
            return report;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            ClearAfterExecution("Organizing was cancelled. Some files may have moved; scan again before continuing.");
            return null;
        }
        catch (JournalUnavailableException)
        {
            ClearAfterExecution("The operation journal became unavailable. File changes stopped; " +
                                "open Recovery… before continuing.");
            Notice = "The journal is unavailable. No further files will be moved in this session.";
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException or InvalidOperationException)
        {
            ClearAfterExecution("Organizing could not start safely. No files were changed.");
            return null;
        }
        finally
        {
            EndOperation();
            IsBusy = false;
        }
    }

    public void ShowExecutionProgress(ExecutionProgress progress) =>
        Status = $"Organizing… {progress.Completed}/{progress.Total} · {progress.Moved} moved · " +
                 $"{progress.Skipped} skipped · {progress.Failed} failed · " +
                 $"{progress.CurrentFile ?? "finishing"}";

    public void Cancel() => operation?.Cancel();

    private void ClearAfterExecution(string message)
    {
        review = null;
        reviewRevision = Guid.Empty;
        PreviewRows.Clear();
        Summary = string.Empty;
        RebuildCategories();
        Changed(nameof(CanCheck));
        Changed(nameof(CanScan));
        Changed(nameof(CanSelectRows));
        Changed(nameof(VisibleCount));
        Changed(nameof(CanOrganize));
        Changed(nameof(IncludedCount));
        Changed(nameof(IncludedBytes));
        Status = message;
    }

    /// <summary>
    /// Selects only rows that pass the current filter, so a filter can never silently include hidden
    /// files. With no filter this is every ready file.
    /// </summary>
    public void SelectAllRows()
    {
        if (review is null || IsBusy) return;
        foreach (var row in PreviewRows)
            if (CurrentFilter.Matches(row.Operation)) row.SetIncluded(row.CanInclude);
        UpdateSummary();
        if (IsFilterActive)
            Status = $"Selected only the {VisibleCount} files that match the filter. Clear the filter to select everything.";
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
        if (review is null)
        {
            Summary = string.Empty;
            Changed(nameof(VisibleCount));
            Changed(nameof(CanOrganize));
            Changed(nameof(IncludedCount));
            Changed(nameof(IncludedBytes));
            return;
        }
        var operations = review.Plan.Operations;
        var ready = operations.Count(item => item.Status == PlanStatus.Ready);
        var unmatched = operations.Count(item => item.Status == PlanStatus.Unmatched);
        var conflicts = operations.Count(item => item.Status == PlanStatus.Conflict);
        var invalid = operations.Count(item => item.Status == PlanStatus.Invalid);
        var totalBytes = operations.Sum(item => Math.Max(0, item.Source.SizeBytes));
        Summary = operations.Count == 0
            ? "No files were found in the selected folder."
            : $"{operations.Count} files scanned ({FormatSize(totalBytes)}) · {ready} ready · " +
              $"{review.IncludedCount} included ({FormatSize(review.IncludedBytes)}) · " +
              $"{unmatched} unmatched · {conflicts} conflicts · {invalid} invalid";
        if (IsFilterActive)
            Summary = $"{VisibleCount} of {operations.Count} shown · {Summary}";
        Changed(nameof(VisibleCount));
        Changed(nameof(CanOrganize));
        Changed(nameof(IncludedCount));
        Changed(nameof(IncludedBytes));
    }

    public bool IsFilterActive => !string.IsNullOrWhiteSpace(searchText) ||
                                  selectedStatus.Value != PreviewStatusFilter.All ||
                                  selectedCategory.Value is not null;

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
        RebuildCategories();
        Changed(nameof(CanCheck));
        Changed(nameof(CanScan));
        Changed(nameof(CanSelectRows));
        Changed(nameof(VisibleCount));
        Changed(nameof(CanOrganize));
        Changed(nameof(IncludedCount));
        Changed(nameof(IncludedBytes));
    }

    private void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new(property));
}
