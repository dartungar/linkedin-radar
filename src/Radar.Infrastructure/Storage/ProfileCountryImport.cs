using Microsoft.EntityFrameworkCore;
using Radar.Core.Discovery;

namespace Radar.Infrastructure.Storage;

internal static class ProfileCountryImport
{
    public static Dictionary<string, string> Collect(IEnumerable<(string? Url, string? Country)> profiles)
    {
        var countries = new Dictionary<string, string>();
        foreach (var (url, country) in profiles)
        {
            if (url is not null && ProfileLocations.CountryCode(country) is { } code)
            {
                countries[url.ToLowerInvariant()] = code;
            }
        }
        return countries;
    }

    public static async Task SaveAsync(RadarDbContext database, Dictionary<string, string> countries, CancellationToken ct)
    {
        foreach (var (url, code) in countries.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            await database.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO profile_countries ("ProfileUrl", "CountryCode") VALUES ({url}, {code})
                ON CONFLICT ("ProfileUrl") DO UPDATE SET "CountryCode" = excluded."CountryCode"
                WHERE profile_countries."CountryCode" <> excluded."CountryCode"
                """, ct);
        }
    }
}
