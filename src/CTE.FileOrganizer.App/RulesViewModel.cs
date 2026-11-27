using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.App;

/// <summary>
/// One editable rule. Values are kept as text so an invalid entry can be shown and corrected instead
/// of being silently dropped. <see cref="ToRule"/> parses and reports the first problem.
/// </summary>
public sealed class RuleRow : INotifyPropertyChanged
{
    private string name;
    private string category;
    private string extensions;
    private string nameContains;
    private string minBytes;
    private string maxBytes;
    private string modifiedFrom;
    private string modifiedTo;
    private bool enabled;
    private bool catchAll;

    public RuleRow(OrganizationRule rule)
    {
        name = rule.Name;
        category = rule.Category;
        enabled = rule.Enabled;
        extensions = string.Join(", ", rule.Extensions.OrderBy(item => item, StringComparer.OrdinalIgnoreCase));
        nameContains = rule.NameContains ?? string.Empty;
        minBytes = rule.MinBytes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        maxBytes = rule.MaxBytes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        modifiedFrom = rule.ModifiedFromUtc?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ?? string.Empty;
        modifiedTo = rule.ModifiedToUtc?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ?? string.Empty;
        catchAll = rule.CatchAll;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get => name; set => Set(ref name, value); }
    public string Category { get => category; set => Set(ref category, value); }
    public string Extensions { get => extensions; set => Set(ref extensions, value); }
    public string NameContains { get => nameContains; set => Set(ref nameContains, value); }
    public string MinBytes { get => minBytes; set => Set(ref minBytes, value); }
    public string MaxBytes { get => maxBytes; set => Set(ref maxBytes, value); }
    public string ModifiedFrom { get => modifiedFrom; set => Set(ref modifiedFrom, value); }
    public string ModifiedTo { get => modifiedTo; set => Set(ref modifiedTo, value); }
    public bool Enabled { get => enabled; set => Set(ref enabled, value); }
    public bool CatchAll { get => catchAll; set => Set(ref catchAll, value); }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "(unnamed rule)" : Name.Trim();

    /// <summary>Builds a rule from the current text, or returns a plain-language parse error.</summary>
    public string? ToRule(out OrganizationRule rule) => new RuleDraft(name, category, enabled, extensions,
        nameContains, minBytes, maxBytes, modifiedFrom, modifiedTo, catchAll).TryBuild(out rule);

    private void Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new(property));
        if (property is nameof(Name) or nameof(Category))
            PropertyChanged?.Invoke(this, new(nameof(DisplayName)));
    }
}

/// <summary>
/// Ordered rule editing. It never scans or moves files; a valid set is returned to the shell only
/// when the user saves, and the shell then persists it through <see cref="ISettingsStore"/>.
/// </summary>
public sealed class RulesViewModel : INotifyPropertyChanged
{
    private RuleRow? selectedRow;
    private string status = "Rules are evaluated in order; the first enabled match wins. " +
                            "Disabled rules are ignored.";
    private IReadOnlyList<OrganizationRule>? result;

    public RulesViewModel(IReadOnlyList<OrganizationRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        foreach (var rule in rules) Rows.Add(new RuleRow(rule));
        SelectedRow = Rows.FirstOrDefault();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<RuleRow> Rows { get; } = [];
    public IReadOnlyList<OrganizationRule>? Result => result;

    public RuleRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            if (ReferenceEquals(selectedRow, value)) return;
            selectedRow = value;
            Changed();
            Changed(nameof(HasSelection));
            Changed(nameof(CanMoveUp));
            Changed(nameof(CanMoveDown));
        }
    }

    public bool HasSelection => selectedRow is not null;

    public bool CanMoveUp
    {
        get
        {
            var index = selectedRow is null ? -1 : Rows.IndexOf(selectedRow);
            return index > 0;
        }
    }

    public bool CanMoveDown
    {
        get
        {
            var index = selectedRow is null ? -1 : Rows.IndexOf(selectedRow);
            return index >= 0 && index < Rows.Count - 1;
        }
    }

    public string Status
    {
        get => status;
        private set { if (status == value) return; status = value; Changed(); }
    }

    public void AddRow()
    {
        var row = new RuleRow(new OrganizationRule("New rule", "Other", true,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
        Rows.Add(row);
        SelectedRow = row;
        Status = "Edit the new rule. It needs an extension, another condition, or an explicit catch-all " +
                 "before it can be saved.";
        RefreshMoveState();
    }

    public void RemoveSelected()
    {
        if (selectedRow is null) return;
        var index = Rows.IndexOf(selectedRow);
        if (index < 0) return;
        Rows.RemoveAt(index);
        SelectedRow = Rows.Count == 0 ? null : Rows[Math.Min(index, Rows.Count - 1)];
        Status = "Rule removed. Save to keep the change.";
        RefreshMoveState();
    }

    public void MoveSelected(int offset)
    {
        if (selectedRow is null) return;
        var index = Rows.IndexOf(selectedRow);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= Rows.Count) return;
        Rows.Move(index, target);
        Status = "Rule order changed. Save to keep the change.";
        RefreshMoveState();
    }

    public void RestoreDefaults()
    {
        Rows.Clear();
        foreach (var rule in BuiltInRules.Create()) Rows.Add(new RuleRow(rule));
        SelectedRow = Rows.FirstOrDefault();
        Status = "Built-in rules restored. Save to keep the change.";
        RefreshMoveState();
    }

    /// <summary>Validates every row. Returns false and reports the first problem without closing.</summary>
    public bool TryBuild()
    {
        var rules = new List<OrganizationRule>(Rows.Count);
        foreach (var row in Rows)
        {
            var error = row.ToRule(out var rule);
            if (error is not null)
            {
                SelectedRow = row;
                Status = $"'{row.DisplayName}': {error}";
                return false;
            }
            rules.Add(rule);
        }

        var validation = RuleSetValidation.ValidateAll(rules);
        if (validation is not null)
        {
            Status = validation;
            return false;
        }

        result = rules;
        Status = "Rules are valid. Choose Save rules to keep them.";
        return true;
    }

    private void RefreshMoveState()
    {
        Changed(nameof(CanMoveUp));
        Changed(nameof(CanMoveDown));
    }

    private void Changed([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new(property));
}
