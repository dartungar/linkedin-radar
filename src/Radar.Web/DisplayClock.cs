using Radar.Core;

namespace Radar.Web;

public sealed class DisplayClock(TimeProvider clock, IRadarSettingsStore? store = null)
{
    private Task<TimeZoneInfo>? timeZone;

    public DateTimeOffset UtcNow => clock.GetUtcNow();

    public async Task<DateTimeOffset> ToLocalAsync(DateTimeOffset instant, CancellationToken cancellationToken)
    {
        var zone = await (timeZone ??= ReadTimeZoneAsync(cancellationToken));
        return TimeZoneInfo.ConvertTime(instant, zone);
    }

    private async Task<TimeZoneInfo> ReadTimeZoneAsync(CancellationToken cancellationToken)
    {
        var settings = store is null ? new RadarSettings() : await store.ReadAsync(cancellationToken);
        return TimeZoneInfo.TryFindSystemTimeZoneById(settings.TimeZoneId, out var zone)
            ? zone : TimeZoneInfo.FindSystemTimeZoneById(RadarSettings.DefaultTimeZone);
    }
}
