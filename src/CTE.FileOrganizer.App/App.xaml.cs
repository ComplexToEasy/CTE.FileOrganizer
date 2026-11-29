using System.Windows;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Composition root for the application. Preferences are read only to apply the saved theme before
/// the first window is created; the main window loads the same file for its own settings.
/// </summary>
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ThemeService.Apply(new JsonSettingsStore().Load().Settings.Theme);
        base.OnStartup(e);
    }
}
