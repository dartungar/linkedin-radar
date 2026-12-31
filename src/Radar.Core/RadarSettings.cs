using Radar.Core.Discovery;

namespace Radar.Core;

public sealed record RadarSettings
{
    public const string DefaultTimeZone = "Asia/Tbilisi";
    public const int DefaultApifyLimitCents = 10;
    public const int MaximumWatchlistSize = 25;
    public const int MaximumNewSummaries = 5;

    public string[] Topics { get; init; } = BackendTopics.Presets.Where(topic => topic.EnabledByDefault)
        .Select(topic => topic.Name).ToArray();

    public string[] CustomTopics { get; init; } = [];
    public string[] ExcludedPhrases { get; init; } = [];
    public string[] ExcludedProfileLocations { get; init; } = [];
    public string[] Roles { get; init; } = ["Engineering manager", "Staff engineer", "Senior engineer", "Technical recruiter"];
    public string[] Regions { get; init; } = [];
    public string[] Watchlist { get; init; } = [];
    public string ExperienceNotes { get; init; } = "";
    public string TimeZoneId { get; init; } = DefaultTimeZone;
    public bool AutomaticImports { get; init; }
    public int CollectionIntervalHours { get; init; } = 4;
    public TimeOnly PeopleSearchTime { get; init; } = new(7, 0);
    public TimeOnly DigestTime { get; init; } = new(8, 0);
    public TimeOnly MondayIdeasTime { get; init; } = new(7, 30);
    public int ApifyLimitCents { get; init; } = DefaultApifyLimitCents;
    public int NewSummariesPerImport { get; init; } = MaximumNewSummaries;

    public decimal GetApifyLimitUsd() => ApifyLimitCents / 100m;
}

public interface IRadarSettingsStore
{
    Task<RadarSettings> ReadAsync(CancellationToken cancellationToken = default);

    Task<bool> TrySaveAsync(RadarSettings settings, string[] originalWatchlist, CancellationToken cancellationToken = default);
}
