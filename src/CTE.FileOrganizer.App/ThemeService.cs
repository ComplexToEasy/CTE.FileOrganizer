#pragma warning disable WPF0001 // ThemeMode is the supported .NET 10 Fluent-theme API but is still marked experimental.
using System.Windows;
using CTE.FileOrganizer.Application;

namespace CTE.FileOrganizer.App;

/// <summary>
/// Applies the persisted appearance choice through the WPF Fluent theme. This is cosmetic only: it
/// never scans, plans, moves or changes journal state.
/// </summary>
public static class ThemeService
{
    public static void Apply(AppTheme theme)
    {
        System.Windows.Application.Current.ThemeMode = theme switch
        {
            AppTheme.Light => ThemeMode.Light,
            AppTheme.Dark => ThemeMode.Dark,
            _ => ThemeMode.System
        };
    }
}
#pragma warning restore WPF0001
