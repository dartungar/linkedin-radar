using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;
using Radar.Core.Discovery;
using Radar.Web.Storage;

namespace Radar.Web.Pages;

public sealed class SettingsModel(IConfiguration configuration, IRadarSettingsStore? store = null) : PageModel
{
    [BindProperty]
    public SettingsInput Input { get; set; } = new();

    public bool CanSave => store is not null;
    public bool HarvestConfigured => ProviderConfiguration.HasApify(configuration);
    public bool OpenAiConfigured => ProviderConfiguration.HasOpenAi(configuration);

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var settings = store is null ? new RadarSettings() : await store.ReadAsync(cancellationToken);
        Input = SettingsInput.From(settings);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (store is null)
        {
            return NotFound();
        }

        var topicNames = BackendTopics.Presets.Select(topic => topic.Name).ToArray();
        var topics = topicNames.Where(Input.Topics.Contains).ToArray();
        if (Input.Topics.Except(topicNames).Any())
        {
            ModelState.AddModelError("Input.Topics", "Choose topics from the list.");
        }

        var customTopics = ReadLines(Input.CustomTopics, nameof(Input.CustomTopics), 4, 60);
        if (customTopics.Any(phrase => phrase.Contains('"') || phrase.Contains('\\')))
        {
            ModelState.AddModelError("Input.CustomTopics", "Enter search phrases without quotation marks or backslashes.");
        }

        if (topics.Length == 0 && customTopics.Length == 0)
        {
            ModelState.AddModelError("Input.Topics", "Select a topic or add a search phrase.");
        }

        var exclusions = ReadLines(Input.ExcludedPhrases, nameof(Input.ExcludedPhrases), 30, 100);
        var locations = (Input.ExcludedProfileLocations ?? "")
            .Split([',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ProfileLocations.Normalize).Distinct().ToArray();
        if (locations.Contains(null))
        {
            ModelState.AddModelError("Input.ExcludedProfileLocations",
                "Enter two-letter country codes, Africa or Arab League, separated by commas or new lines.");
        }
        var roles = ReadLines(Input.Roles, nameof(Input.Roles), 15, 100);
        var regions = ReadLines(Input.Regions, nameof(Input.Regions), 15, 100);
        var profiles = ReadLines(Input.Watchlist, nameof(Input.Watchlist), RadarSettings.MaximumWatchlistSize, 500)
            .Select(LinkedInLinks.GetProfileUrl).ToArray();
        if (profiles.Any(profile => profile is null))
        {
            ModelState.AddModelError("Input.Watchlist", "Enter a valid HTTPS LinkedIn profile URL on each line.");
        }

        var timeZoneId = Input.TimeZoneId?.Trim() ?? "";
        if (timeZoneId.Length != 0 && !TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _))
        {
            ModelState.AddModelError("Input.TimeZoneId", "Enter a time zone such as Asia/Tbilisi or UTC.");
        }

        if (Input.ExperienceNotes?.Any(character => char.IsControl(character) && !char.IsWhiteSpace(character)) == true)
        {
            ModelState.AddModelError("Input.ExperienceNotes", "Use plain text for experience notes.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var settings = new RadarSettings
        {
            Topics = topics,
            CustomTopics = customTopics,
            ExcludedPhrases = exclusions,
            ExcludedProfileLocations = locations.OfType<string>().ToArray(),
            Roles = roles,
            Regions = regions,
            Watchlist = profiles.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            ExperienceNotes = Input.ExperienceNotes?.Trim() ?? "",
            TimeZoneId = timeZoneId,
            AutomaticImports = Input.AutomaticImports,
            CollectionIntervalHours = Input.CollectionIntervalHours!.Value,
            PeopleSearchTime = Input.PeopleSearchTime!.Value,
            DigestTime = Input.DigestTime!.Value,
            MondayIdeasTime = Input.MondayIdeasTime!.Value,
            ApifyLimitCents = Input.ApifyLimitCents!.Value,
            NewSummariesPerImport = Input.NewSummariesPerImport!.Value,
        };
        if (!await store.TrySaveAsync(settings, Input.OriginalWatchlist, cancellationToken))
        {
            ModelState.AddModelError("Input.Watchlist", "Your watchlist changed in another tab. Reload Settings before editing it again.");
            return Page();
        }
        TempData["SettingsSaved"] = true;
        return RedirectToPage();
    }

    private string[] ReadLines(string? text, string field, int maxLines, int maxLength)
    {
        var lines = (text ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Where(line => line.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (lines.Length > maxLines || lines.Any(line => line.Length > maxLength || line.Any(char.IsControl)))
        {
            ModelState.AddModelError($"Input.{field}", $"Use up to {maxLines} lines of {maxLength} characters each.");
        }

        return lines;
    }

    public sealed class SettingsInput
    {
        public string[] Topics { get; set; } = [];

        [StringLength(300)] public string? CustomTopics { get; set; }
        [StringLength(3_100)] public string? ExcludedPhrases { get; set; }
        [StringLength(1_550)] public string? ExcludedProfileLocations { get; set; }
        [StringLength(1_550)] public string? Roles { get; set; }
        [StringLength(1_550)] public string? Regions { get; set; }
        [StringLength(12_550)] public string? Watchlist { get; set; }
        public string[] OriginalWatchlist { get; set; } = [];
        [StringLength(6_000)] public string? ExperienceNotes { get; set; }
        [Required, StringLength(100)] public string? TimeZoneId { get; set; }
        public bool AutomaticImports { get; set; }
        [Required, Range(1, 24)] public int? CollectionIntervalHours { get; set; }
        [Required, DataType(DataType.Time)] public TimeOnly? PeopleSearchTime { get; set; }
        [Required, DataType(DataType.Time)] public TimeOnly? DigestTime { get; set; }
        [Required, DataType(DataType.Time)] public TimeOnly? MondayIdeasTime { get; set; }
        [Required, Range(0, 100)] public int? ApifyLimitCents { get; set; }
        [Required, Range(0, RadarSettings.MaximumNewSummaries)] public int? NewSummariesPerImport { get; set; }

        public static SettingsInput From(RadarSettings settings) => new()
        {
            Topics = settings.Topics,
            CustomTopics = string.Join('\n', settings.CustomTopics),
            ExcludedPhrases = string.Join('\n', settings.ExcludedPhrases),
            ExcludedProfileLocations = string.Join(", ", settings.ExcludedProfileLocations),
            Roles = string.Join('\n', settings.Roles),
            Regions = string.Join('\n', settings.Regions),
            Watchlist = string.Join('\n', settings.Watchlist),
            OriginalWatchlist = settings.Watchlist,
            ExperienceNotes = settings.ExperienceNotes,
            TimeZoneId = settings.TimeZoneId,
            AutomaticImports = settings.AutomaticImports,
            CollectionIntervalHours = settings.CollectionIntervalHours,
            PeopleSearchTime = settings.PeopleSearchTime,
            DigestTime = settings.DigestTime,
            MondayIdeasTime = settings.MondayIdeasTime,
            ApifyLimitCents = settings.ApifyLimitCents,
            NewSummariesPerImport = settings.NewSummariesPerImport,
        };
    }
}
