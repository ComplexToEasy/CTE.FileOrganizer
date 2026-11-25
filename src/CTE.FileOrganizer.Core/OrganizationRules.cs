using System.Collections.Frozen;

namespace CTE.FileOrganizer.Core;

/// <summary>A rule is evaluated using snapshot metadata, without accessing the filesystem.</summary>
public sealed record OrganizationRule(string Name, string Category, bool Enabled, IReadOnlySet<string> Extensions,
    string? NameContains = null, long? MinBytes = null, long? MaxBytes = null,
    DateTimeOffset? ModifiedFromUtc = null, DateTimeOffset? ModifiedToUtc = null, bool CatchAll = false);

public static class BuiltInRules
{
    public static IReadOnlyList<OrganizationRule> Create() => Array.AsReadOnly(new[]
    {
        Rule("Images", "jpg jpeg png gif bmp webp tiff heic svg"),
        Rule("Videos", "mp4 mkv mov avi webm"),
        Rule("Audio", "mp3 wav flac m4a aac ogg"),
        Rule("Documents", "pdf doc docx xls xlsx ppt pptx txt rtf odt csv"),
        Rule("Archives", "zip 7z rar tar gz"),
        Rule("Installers", "exe msi msix"),
        Rule("Code", "cs js ts py java html css json xml sql")
    });

    private static OrganizationRule Rule(string name, string extensions) =>
        new(name, name, true, extensions.Split(' ').ToFrozenSet(StringComparer.OrdinalIgnoreCase));
}

public static class RuleMatcher
{
    public static string? Validate(OrganizationRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Name) || string.IsNullOrWhiteSpace(rule.Category)) return "A name and category are required.";
        if (rule.MinBytes < 0 || rule.MaxBytes < 0 || rule.MinBytes > rule.MaxBytes) return "The size range is invalid.";
        if (rule.ModifiedFromUtc > rule.ModifiedToUtc) return "The modified date range is invalid.";
        if (rule.Extensions.Any(string.IsNullOrWhiteSpace)) return "Extensions cannot be empty.";
        if (!rule.CatchAll && rule.Extensions.Count == 0 && string.IsNullOrWhiteSpace(rule.NameContains) &&
            rule.MinBytes is null && rule.MaxBytes is null && rule.ModifiedFromUtc is null && rule.ModifiedToUtc is null)
            return "A condition or an explicit catch-all is required.";
        return null;
    }

    public static OrganizationRule? Match(FileSnapshot file, IEnumerable<OrganizationRule> rules)
    {
        foreach (var rule in rules)
        {
            if (!rule.Enabled || Validate(rule) is not null) continue;
            var extension = file.Extension.TrimStart('.');
            if (rule.Extensions.Count > 0 && !rule.Extensions.Any(item => string.Equals(item.TrimStart('.'), extension, StringComparison.OrdinalIgnoreCase))) continue;
            if (!string.IsNullOrWhiteSpace(rule.NameContains) && !file.FileName.Contains(rule.NameContains, StringComparison.OrdinalIgnoreCase)) continue;
            if (rule.MinBytes is long min && file.SizeBytes < min || rule.MaxBytes is long max && file.SizeBytes > max) continue;
            var modified = file.LastModifiedLocal.ToUniversalTime();
            if (rule.ModifiedFromUtc is DateTimeOffset from && modified < from.ToUniversalTime() ||
                rule.ModifiedToUtc is DateTimeOffset to && modified > to.ToUniversalTime()) continue;
            return rule;
        }
        return null;
    }
    /// <summary>Returns the first enabled extension match; unknown and extensionless files remain unmatched.</summary>
    public static OrganizationRule? MatchExtension(string? extension, IEnumerable<OrganizationRule> rules)
    {
        if (string.IsNullOrWhiteSpace(extension)) return null;
        var normalized = extension.StartsWith('.') ? extension[1..] : extension;
        return rules.FirstOrDefault(rule => rule.Enabled &&
            rule.Extensions.Any(item => string.Equals(item.TrimStart('.'), normalized, StringComparison.OrdinalIgnoreCase)));
    }
}
