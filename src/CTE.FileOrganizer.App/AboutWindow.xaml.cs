using System.Windows;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Read-only product, privacy and build information. It has no file, network or journal action.
/// </summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        var version = typeof(AboutWindow).Assembly.GetName().Version;
        VersionText.Text = version is null
            ? "Version unknown · Windows 11 x64"
            : $"Version {version.ToString(3)} · Windows 11 x64";
    }
}
