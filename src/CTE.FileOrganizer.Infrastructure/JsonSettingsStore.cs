using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Stores preferences as app-owned JSON next to the journal. Load never throws: a missing, corrupt or
/// unsupported file yields safe defaults plus a warning. Save writes a temporary file and replaces
/// the previous settings only after the new content is flushed, so a failure cannot leave partial
/// preferences. The journal is a separate file and is never read, rewritten or deleted here.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string path;

    public JsonSettingsStore(string? path = null) =>
        this.path = path ?? JournalLocations.DefaultSettingsPath;

    public SettingsLoadResult Load()
    {
        if (!File.Exists(path)) return new(AppSettings.CreateDefault(), null);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var dto = JsonSerializer.Deserialize<SettingsDto>(stream, Options);
            if (dto is null) return Default("Saved preferences were empty; safe defaults were used.");
            var error = dto.Validate();
            return error is null
                ? new(dto.ToSettings(), null)
                : Default(error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                                   NotSupportedException or ArgumentException)
        {
            return Default("Saved preferences could not be read; safe defaults were used. " +
                           "The journal was not changed.");
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var error = settings.Validate();
        if (error is not null) throw new ArgumentException(error, nameof(settings));

        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
            throw new IOException("The preferences path has no directory.");
        Directory.CreateDirectory(directory);

        var temporary = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, SettingsDto.From(settings), Options);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static SettingsLoadResult Default(string warning) =>
        new(AppSettings.CreateDefault(), warning);

    private sealed class SettingsDto
    {
        public int SchemaVersion { get; set; }
        public bool Recursive { get; set; }
        public FolderMode Mode { get; set; }
        public ConflictPolicy ConflictPolicy { get; set; }
        public AppTheme Theme { get; set; }
        public string[] ExcludedExtensions { get; set; } = [];
        public string[] ExcludedFolderNames { get; set; } = [];
        public List<RuleDto> Rules { get; set; } = [];

        public string? Validate()
        {
            // Versions 1 and 2 predate the theme and exclusion fields; missing values deserialize
            // as System and empty lists, so they migrate without a warning.
            if (SchemaVersion is < 1 or > AppSettings.CurrentSchemaVersion)
                return "Saved preferences use an unsupported version; safe defaults were used.";
            if (!Enum.IsDefined(Mode) || !Enum.IsDefined(ConflictPolicy) || !Enum.IsDefined(Theme))
                return "A saved preference is not valid; safe defaults were used.";
            var exclusionError = ExclusionRules.Validate(ExcludedExtensions, ExcludedFolderNames);
            if (exclusionError is not null) return exclusionError;
            if (Rules is null) return "No rules were saved; safe defaults were used.";
            if (Rules.Any(rule => rule is null))
                return "A saved rule is empty; safe defaults were used.";
            var settings = ToSettings();
            return settings.Validate();
        }

        public AppSettings ToSettings() => new(AppSettings.CurrentSchemaVersion, Recursive, Mode,
            ConflictPolicy, Theme, ExclusionRules.Create(ExcludedExtensions, ExcludedFolderNames),
            (Rules ?? []).OfType<RuleDto>().Select(rule => rule.ToRule()).ToArray());

        public static SettingsDto From(AppSettings settings) => new()
        {
            SchemaVersion = settings.SchemaVersion,
            Recursive = settings.Recursive,
            Mode = settings.Mode,
            ConflictPolicy = settings.ConflictPolicy,
            Theme = settings.Theme,
            ExcludedExtensions = settings.Exclusions.Extensions.ToArray(),
            ExcludedFolderNames = settings.Exclusions.FolderNames.ToArray(),
            Rules = settings.Rules.Select(RuleDto.From).ToList()
        };
    }

    private sealed class RuleDto
    {
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public string[] Extensions { get; set; } = [];
        public string? NameContains { get; set; }
        public long? MinBytes { get; set; }
        public long? MaxBytes { get; set; }
        public DateTimeOffset? ModifiedFromUtc { get; set; }
        public DateTimeOffset? ModifiedToUtc { get; set; }
        public bool CatchAll { get; set; }

        public OrganizationRule ToRule() => new(Name ?? string.Empty, Category ?? string.Empty, Enabled,
            (Extensions ?? []).ToFrozenSet(StringComparer.OrdinalIgnoreCase), NameContains,
            MinBytes, MaxBytes, ModifiedFromUtc, ModifiedToUtc, CatchAll);

        public static RuleDto From(OrganizationRule rule) => new()
        {
            Name = rule.Name,
            Category = rule.Category,
            Enabled = rule.Enabled,
            Extensions = rule.Extensions.ToArray(),
            NameContains = rule.NameContains,
            MinBytes = rule.MinBytes,
            MaxBytes = rule.MaxBytes,
            ModifiedFromUtc = rule.ModifiedFromUtc,
            ModifiedToUtc = rule.ModifiedToUtc,
            CatchAll = rule.CatchAll
        };
    }
}
