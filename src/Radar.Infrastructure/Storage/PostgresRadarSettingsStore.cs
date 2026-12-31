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

    // Serialize card actions with Settings writes, including the first follow on a new installation.
    internal async Task<RadarSettings> ReadForUpdateAsync(CancellationToken ct)
    {
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO radar_settings ("Id", "Json") VALUES ({SettingsId}, jsonb_build_object())
            ON CONFLICT ("Id") DO NOTHING
            """, ct);
        var row = await database.Settings.FromSqlInterpolated($"""
            SELECT * FROM radar_settings WHERE "Id" = {SettingsId} FOR UPDATE
            """).AsNoTracking().SingleAsync(ct);
        return JsonSerializer.Deserialize<RadarSettings>(row.Json, Json)!;
    }

    public async Task<bool> TrySaveAsync(RadarSettings settings, string[] originalWatchlist, CancellationToken cancellationToken = default)
    {
        await using var transaction = database.Database.CurrentTransaction is null
            ? await database.Database.BeginTransactionAsync(cancellationToken) : null;
        var current = await ReadForUpdateAsync(cancellationToken);
        var comparer = StringComparer.OrdinalIgnoreCase;
        if (settings.Watchlist.SequenceEqual(originalWatchlist, comparer))
        {
            // An unrelated edit in an older Settings tab must preserve new follows.
            settings = settings with { Watchlist = current.Watchlist };
        }
        else if (!current.Watchlist.SequenceEqual(originalWatchlist, comparer)
            && !current.Watchlist.SequenceEqual(settings.Watchlist, comparer))
        {
            return false;
        }

        await SaveAsync(settings, cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return true;
    }

    internal async Task SaveAsync(RadarSettings settings, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(settings, Json);
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO radar_settings ("Id", "Json") VALUES ({SettingsId}, CAST({json} AS jsonb))
            ON CONFLICT ("Id") DO UPDATE SET "Json" = excluded."Json"
            """, cancellationToken);
    }
}
