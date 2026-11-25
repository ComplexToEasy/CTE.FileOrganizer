namespace CTE.FileOrganizer.Core;

/// <summary>Lexical checks only; callers must separately verify volume, ancestors and filesystem identity.</summary>
public static class WindowsPathPolicy
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³"
    };

    public static bool TryNormalize(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || path.Length < 4 ||
            !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\') return false;
        var parts = path[3..].Split('\\');
        if (parts.Length == 0 || parts.Any(p => !IsSafeSegment(p))) return false;
        normalized = char.ToUpperInvariant(path[0]) + @":\" + string.Join('\\', parts);
        return true;
    }

    public static bool IsSafeSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value is "." or ".." || value.EndsWith(' ') || value.EndsWith('.')) return false;
        if (value.Any(c => c < 32 || "<>:\"/\\|?*".Contains(c))) return false;
        return !ReservedNames.Contains(value.Split('.')[0].TrimEnd(' '));
    }

    public static bool IsSameOrDescendant(string candidate, string root) =>
        string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase) ||
        (candidate.Length > root.Length && candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
         candidate[root.Length] == '\\');

    /// <summary>Rejects a destination above the source and either path in a protected subtree.</summary>
    public static bool AreRootsAllowed(string source, string destination, IEnumerable<string> protectedRoots)
    {
        if (!TryNormalize(source, out var s) || !TryNormalize(destination, out var d)) return false;
        if (!string.Equals(s, d, StringComparison.OrdinalIgnoreCase) && IsSameOrDescendant(s, d)) return false;
        foreach (var root in protectedRoots)
        {
            if (!TryNormalize(root, out var protectedRoot)) return false;
            if (IsSameOrDescendant(s, protectedRoot) || IsSameOrDescendant(d, protectedRoot)) return false;
        }
        return true;
    }
}
