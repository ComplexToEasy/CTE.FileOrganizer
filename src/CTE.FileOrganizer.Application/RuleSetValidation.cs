using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>
/// Pure validation for user-edited rules. It never touches the filesystem and never changes a plan:
/// an invalid draft is reported so the editor can keep the previous rule set.
/// </summary>
public static class RuleSetValidation
{
    /// <summary>
    /// Validates one rule and rejects a duplicate name. <paramref name="replacingIndex"/> is the row
    /// being edited, so a rule may keep its own name.
    /// </summary>
    public static string? Validate(OrganizationRule rule, IReadOnlyList<OrganizationRule> existing,
        int? replacingIndex = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(existing);

        var error = RuleMatcher.Validate(rule);
        if (error is not null) return error;
        if (!WindowsPathPolicy.IsSafeSegment(rule.Category))
            return "The category must be one safe folder name without path separators.";

        for (var index = 0; index < existing.Count; index++)
        {
            if (index == replacingIndex) continue;
            if (string.Equals(existing[index].Name, rule.Name, StringComparison.OrdinalIgnoreCase))
                return "Another rule already uses this name.";
        }
        return null;
    }

    /// <summary>Returns the first validation error in order, or null when every rule is usable.</summary>
    public static string? ValidateAll(IReadOnlyList<OrganizationRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        for (var index = 0; index < rules.Count; index++)
        {
            var error = Validate(rules[index], rules, index);
            if (error is not null) return $"Rule {index + 1} ('{rules[index].Name}'): {error}";
        }
        return null;
    }
}
