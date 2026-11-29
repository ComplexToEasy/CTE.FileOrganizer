using System.Collections.Frozen;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>
/// Scan-time exclusions. They only skip entries; they never delete or move anything. Both lists hold
/// single Windows path segments, so a saved exclusion cannot widen or redirect the scanned scope.
/// </summary>
public sealed record ExclusionRules(IReadOnlySet<string> Extensions, IReadOnlySet<string> FolderNames)
{
    /// <summary>No exclusions. Built-in noise folders are handled separately by the scanner.</summary>
    public static ExclusionRules None { get; } =
        new(FrozenSet<string>.Empty, FrozenSet<string>.Empty);

    /// <summary>Returns the first invalid entry, or null when every exclusion is a safe segment.</summary>
    public static string? Validate(IEnumerable<string>? extensions, IEnumerable<string>? folderNames)
    {
        foreach (var extension in extensions ?? [])
        {
            var normalized = NormalizeExtension(extension);
            if (normalized.Length == 0 || !WindowsPathPolicy.IsSafeSegment(normalized))
                return $"The excluded extension '{extension}' is not a safe extension.";
        }

        foreach (var name in folderNames ?? [])
            if (!WindowsPathPolicy.IsSafeSegment(name))
                return $"The excluded folder name '{name}' is not a safe folder name.";
        return null;
    }

    public string? Validate() => Validate(Extensions, FolderNames);

    /// <summary>Normalizes, deduplicates and freezes the lists. Throws on an unsafe entry.</summary>
    public static ExclusionRules Create(IEnumerable<string>? extensions, IEnumerable<string>? folderNames)
    {
        var error = Validate(extensions, folderNames);
        if (error is not null) throw new ArgumentException(error);
        return new(
            (extensions ?? []).Select(NormalizeExtension).ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            (folderNames ?? []).ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Splits a comma-, semicolon- or whitespace-separated list. Leading dots are preserved here
    /// because they are meaningful in folder names; extensions are normalized when the rules are built.
    /// </summary>
    public static IReadOnlyList<string> ParseList(string? text) => (text ?? string.Empty)
        .Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
        .Select(item => item.Trim())
        .Where(item => item.Length > 0)
        .ToArray();

    public bool ExcludesFile(string? extension)
    {
        var normalized = NormalizeExtension(extension);
        return normalized.Length > 0 && Extensions.Contains(normalized);
    }

    public bool ExcludesFolder(string? name) =>
        !string.IsNullOrWhiteSpace(name) && FolderNames.Contains(name.Trim());

    private static string NormalizeExtension(string? extension) =>
        (extension ?? string.Empty).Trim().TrimStart('.');
}
