using System.Windows;
using CTE.FileOrganizer.Application;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Edits scan-time exclusions in memory. The shell persists the returned set after the dialog closes;
/// no scan, move or delete happens here.
/// </summary>
public partial class ExclusionsWindow : Window
{
    public ExclusionsWindow(ExclusionRules current)
    {
        ArgumentNullException.ThrowIfNull(current);
        InitializeComponent();
        ExtensionsBox.Text = string.Join(", ",
            current.Extensions.OrderBy(item => item, StringComparer.OrdinalIgnoreCase));
        FoldersBox.Text = string.Join(", ",
            current.FolderNames.OrderBy(item => item, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The validated exclusions, or null when the dialog was cancelled or not saved.</summary>
    public ExclusionRules? Result { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var extensions = ExclusionRules.ParseList(ExtensionsBox.Text);
        var folders = ExclusionRules.ParseList(FoldersBox.Text);
        var error = ExclusionRules.Validate(extensions, folders);
        if (error is not null)
        {
            StatusText.Text = error;
            return;
        }

        Result = ExclusionRules.Create(extensions, folders);
        DialogResult = true;
    }
}
