using System.Windows;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Explicit confirmation for the reviewed plan. It shows the exact roots, included count and
/// conflict policy. Cancel is the default focus; no file is touched until the user confirms.
/// </summary>
public partial class ExecutionConfirmationWindow : Window
{
    public ExecutionConfirmationWindow(OrganizationPlan plan, int includedCount, long includedBytes)
    {
        ArgumentNullException.ThrowIfNull(plan);
        InitializeComponent();
        SourceText.Text = plan.SourceRoot;
        DestinationText.Text = plan.DestinationRoot;
        CountText.Text = $"{includedCount} file(s), {OrganizerViewModel.FormatSize(includedBytes)}";
        ConflictText.Text = plan.ConflictPolicy == ConflictPolicy.Skip
            ? "Skip files whose destination already exists."
            : "Rename incoming files with a numbered suffix; never replace an existing file.";
        Loaded += (_, _) => CancelButton.Focus();
    }

    private void Organize_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
