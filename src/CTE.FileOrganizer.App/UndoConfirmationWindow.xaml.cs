using System.Windows;
using CTE.FileOrganizer.Application;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Explicit confirmation for one reverse plan. Cancel is focused by default; no file is touched
/// until the user confirms. It shows the verified count and any rows that cannot be undone.
/// </summary>
public partial class UndoConfirmationWindow : Window
{
    public UndoConfirmationWindow(UndoPreparation preparation)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        InitializeComponent();
        RunText.Text = preparation.OriginalRunId.ToString("D");
        FromText.Text = preparation.SourceRoot;
        ToText.Text = preparation.DestinationRoot;
        CountText.Text = preparation.Skipped == 0
            ? $"{preparation.Eligible} verified file(s) will be moved back."
            : $"{preparation.Eligible} verified file(s) will be moved back; " +
              $"{preparation.Skipped} record(s) cannot be undone and will be left in place.";
        Loaded += (_, _) => CancelButton.Focus();
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
