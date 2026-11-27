using System.Globalization;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>
/// Text form of a rule while the user edits it. Parsing is kept here so the editor can show a precise
/// error and so it can be tested without WPF. Empty optional fields mean "no condition".
/// </summary>
public sealed record RuleDraft(
    string Name,
    string Category,
    bool Enabled,
    string Extensions,
    string? NameContains,
    string MinBytes,
    string MaxBytes,
    string ModifiedFrom,
    string ModifiedTo,
    bool CatchAll)
{
    /// <summary>Builds a rule, or returns a plain-language parse error.</summary>
    public string? TryBuild(out OrganizationRule rule)
    {
        rule = null!;
        var parsedExtensions = ParseExtensions(Extensions);
        if (!TryParseBytes(MinBytes, out var min, out var error)) return error;
        if (!TryParseBytes(MaxBytes, out var max, out error)) return error;
        if (!TryParseDate(ModifiedFrom, out var from, out error)) return error;
        if (!TryParseDate(ModifiedTo, out var to, out error)) return error;
        rule = new OrganizationRule((Name ?? string.Empty).Trim(), (Category ?? string.Empty).Trim(),
            Enabled, parsedExtensions,
            string.IsNullOrWhiteSpace(NameContains) ? null : NameContains.Trim(),
            min, max, from, to, CatchAll);
        return null;
    }

    /// <summary>Comma-, semicolon- or whitespace-separated; a leading dot and duplicates are removed.</summary>
    public static HashSet<string> ParseExtensions(string? text) => new(
        (text ?? string.Empty).Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Trim().TrimStart('.'))
            .Where(item => item.Length > 0),
        StringComparer.OrdinalIgnoreCase);

    private static bool TryParseBytes(string? text, out long? value, out string? error)
    {
        value = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ||
            parsed < 0)
        {
            error = "Sizes must be whole, non-negative byte counts.";
            return false;
        }
        value = parsed;
        return true;
    }

    private static bool TryParseDate(string? text, out DateTimeOffset? value, out string? error)
    {
        value = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!DateTimeOffset.TryParse(text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal,
                out var parsed))
        {
            error = "Dates must be valid local dates, for example 2025-01-31.";
            return false;
        }
        value = parsed;
        return true;
    }
}
