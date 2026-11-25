using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Runtime.Versioning;
using CTE.FileOrganizer.Application;
using Microsoft.Win32;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>Preliminary Windows facts; directory sync status remains unknown until verified separately.</summary>
public sealed class WindowsRootInspection : IRootInspection
{
    public Task<ProtectedLocations?> GetProtectedLocationsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var required = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppContext.BaseDirectory.TrimEnd('\\')
        };
        if (string.IsNullOrWhiteSpace(profile) || required.Any(string.IsNullOrWhiteSpace))
            return Task.FromResult<ProtectedLocations?>(null);
        var subtrees = new List<string>(required);
        var registeredRoots = ReadRegisteredSyncRoots(cancellationToken);
        if (registeredRoots is null) return Task.FromResult<ProtectedLocations?>(null);
        subtrees.AddRange(registeredRoots);
        // Known locations are excluded even if the cloud-files API does not identify their provider.
        // Missing environment values are not evidence that a path is not synchronized.
        foreach (var variable in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            var syncRoot = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(syncRoot)) subtrees.Add(syncRoot.TrimEnd('\\'));
        }
        foreach (var name in new[] { "Dropbox", "Google Drive", "iCloudDrive" })
            subtrees.Add(Path.Combine(profile, name));
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            // Include protected names even when they currently do not exist.
            subtrees.Add(Path.Combine(drive.Name, "System Volume Information"));
            subtrees.Add(Path.Combine(drive.Name, "$Recycle.Bin"));
            subtrees.Add(Path.Combine(drive.Name, "Recovery"));
        }
        return Task.FromResult<ProtectedLocations?>(new(subtrees.AsReadOnly(), Array.AsReadOnly(new[] { profile })));
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<string>? ReadRegisteredSyncRoots(CancellationToken cancellationToken)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var manager = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager", false);
        // Windows creates this key only when a provider registers. Absence means no registered
        // roots, not an unverifiable state; known-provider paths and cloud attributes still apply.
        if (manager is null) return Array.AsReadOnly(Array.Empty<string>());
        var roots = new List<string>();
        foreach (var providerName in manager.GetSubKeyNames())
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var provider = manager.OpenSubKey(providerName, false);
            if (provider is null) return null;
            using var users = provider.OpenSubKey("UserSyncRoots", false);
            if (users is null) continue;
            foreach (var valueName in users.GetValueNames())
            {
                if (users.GetValue(valueName) is not string root || string.IsNullOrWhiteSpace(root)) return null;
                roots.Add(root.TrimEnd('\\'));
            }
        }
        return roots.AsReadOnly();
    }

    public Task<VolumeFacts?> GetVolumeAsync(string driveRoot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var drive = new DriveInfo(driveRoot);
        if (!drive.IsReady) return Task.FromResult<VolumeFacts?>(null);
        return Task.FromResult<VolumeFacts?>(new(drive.DriveType == DriveType.Fixed,
            string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase), GetVolumeIdentity(driveRoot)));
    }

    /// <summary>Returns the volume GUID path (for example <c>\\?\Volume{...}\</c>) for a mounted drive root.</summary>
    public static string GetVolumeIdentity(string driveRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(driveRoot);
        var identity = new StringBuilder(128);
        if (!GetVolumeNameForVolumeMountPoint(driveRoot, identity, identity.Capacity))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return identity.ToString();
    }

    public Task<DirectoryFacts?> GetDirectoryAsync(string absolutePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<DirectoryFacts?>(WindowsDirectoryInspection.Inspect(absolutePath));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumeNameForVolumeMountPointW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, StringBuilder volumeName, int length);
}
