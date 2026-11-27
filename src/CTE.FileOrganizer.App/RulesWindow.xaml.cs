using System.Windows;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Modal rule editor. It only edits and validates in memory; the shell persists the returned list
/// after the dialog closes. No scan, move or undo happens here.
/// </summary>
public partial class RulesWindow : Window
{
    private readonly RulesViewModel viewModel;

    public RulesWindow(IReadOnlyList<OrganizationRule> rules)
    {
        InitializeComponent();
        viewModel = new RulesViewModel(rules);
        DataContext = viewModel;
    }

    /// <summary>The validated rules, or null when the dialog was cancelled or not saved.</summary>
    public IReadOnlyList<OrganizationRule>? Result => viewModel.Result;

    private void Add_Click(object sender, RoutedEventArgs e) => viewModel.AddRow();

    private void Remove_Click(object sender, RoutedEventArgs e) => viewModel.RemoveSelected();

    private void Up_Click(object sender, RoutedEventArgs e) => viewModel.MoveSelected(-1);

    private void Down_Click(object sender, RoutedEventArgs e) => viewModel.MoveSelected(1);

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Replace the current rule list with the built-in rules? Nothing is saved until you choose Save rules.",
            "Restore built-in rules", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes) viewModel.RestoreDefaults();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!viewModel.TryBuild()) return;
        DialogResult = true;
    }
}
