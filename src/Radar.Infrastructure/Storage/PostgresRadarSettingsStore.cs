using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Radar.Core;

namespace Radar.Infrastructure.Storage;

public sealed class PostgresRadarSettingsStore(RadarDbContext database) : IRadarSettingsStore
{
    private const int SettingsId = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<RadarSettings> ReadAsync(CancellationToken cancellationToken = default)
    {
        var json = await database.Settings.Where(row => row.Id == SettingsId).Select(row => row.Json)
            .SingleOrDefaultAsync(cancellationToken);
        return json is null ? new RadarSettings() : JsonSerializer.Deserialize<RadarSettings>(json, Json)!;
    }

    public async Task SaveAsync(RadarSettings settings, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(settings, Json);
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO radar_settings ("Id", "Json") VALUES ({SettingsId}, CAST({json} AS jsonb))
            ON CONFLICT ("Id") DO UPDATE SET "Json" = excluded."Json"
            """, cancellationToken);
    }
}
