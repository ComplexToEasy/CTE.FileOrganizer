using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Read-only scan source for the application. Each scan owns its own handle table, is driven from a
/// validated root and never mutates user files. It is not an execution capability.
/// </summary>
public sealed class WindowsSafeScanSource(RootValidator validator, IReadOnlyCollection<string>? outputDirectories = null)
    : IReadOnlyScanSource
{
    private readonly IReadOnlyCollection<string> outputs =
        outputDirectories ?? BuiltInRules.Create().Select(rule => rule.Category).ToArray();

    public Task<ScanResult> ScanAsync(string sourceRoot, string destinationRoot, bool recursive,
        IProgress<ScanProgress>? progress, CancellationToken cancellationToken,
        ExclusionRules? exclusions = null) =>
        Task.Run(async () =>
        {
            using var fileSystem = new WindowsSafeScanFileSystem();
            var scanner = new ReadOnlyScanner(validator, fileSystem, outputs);
            return await scanner.ScanAsync(sourceRoot, destinationRoot, recursive, progress, cancellationToken,
                exclusions).ConfigureAwait(false);
        }, cancellationToken);
}
