using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Read-only root identity source for undo. It creates a short-lived scan provider so directory
/// handles are never shared with an execution in progress, and it never creates or writes a path.
/// </summary>
public sealed class WindowsUndoRootIdentitySource : IUndoRootIdentitySource
{
    public async Task<DirectoryIdentity?> GetDirectoryIdentityAsync(string directory,
        CancellationToken cancellationToken)
    {
        using var fileSystem = new WindowsSafeScanFileSystem();
        return await fileSystem.GetDirectoryIdentityAsync(directory, cancellationToken)
            .ConfigureAwait(false);
    }
}
