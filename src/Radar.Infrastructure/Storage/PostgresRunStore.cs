using Microsoft.EntityFrameworkCore;
using Radar.Core;

namespace Radar.Infrastructure.Storage;

public sealed class PostgresRunStore(RadarDbContext database, TimeProvider clock)
{
    private IQueryable<RadarRun> Runs => database.Runs.AsNoTracking();

    public async Task<bool> EnqueueAsync(Guid id, RadarRunKind kind, Guid? retryOf = null, CancellationToken cancellationToken = default)
    {
        await ExpireAbandonedAsync(cancellationToken);
        return await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO radar_runs ("Id", "Kind", "State", "RequestedAt", "RetryOf")
            VALUES ({id}, {kind.ToString()}, 'Queued', {clock.GetUtcNow()}, {retryOf})
            ON CONFLICT DO NOTHING
            """, cancellationToken) == 1;
    }

    public async Task<RadarRun?> ClaimAsync(Guid? id = null, CancellationToken cancellationToken = default)
    {
        await ExpireAbandonedAsync(cancellationToken);
        var queued = Runs.Where(run => run.State == RadarRunState.Queued);
        if (id is { } runId)
        {
            queued = queued.Where(run => run.Id == runId);
        }

        if (await queued.SingleOrDefaultAsync(cancellationToken) is not { } run)
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var lease = now.AddMinutes(5);
        var changed = await queued.Where(candidate => candidate.Id == run.Id).ExecuteUpdateAsync(setters => setters
            .SetProperty(candidate => candidate.State, RadarRunState.Running)
            .SetProperty(candidate => candidate.StartedAt, now)
            .SetProperty(candidate => candidate.LeaseUntil, lease), cancellationToken);
        return changed == 1 ? run with { State = RadarRunState.Running, StartedAt = now, LeaseUntil = lease } : null;
    }

    public Task<RadarRun?> ReadAsync(Guid id, CancellationToken cancellationToken = default) =>
        Runs.SingleOrDefaultAsync(run => run.Id == id, cancellationToken);

    public async Task<IReadOnlyList<RadarRun>> RecentAsync(CancellationToken cancellationToken = default) =>
        await Runs.OrderByDescending(run => run.RequestedAt).ThenByDescending(run => run.Id).Take(30)
            .ToListAsync(cancellationToken);

    public Task<Dictionary<RadarRunKind, DateTimeOffset?>> LastSuccessesAsync(CancellationToken cancellationToken = default) =>
        Runs.Where(run => run.State == RadarRunState.Succeeded || run.State == RadarRunState.Partial)
            .GroupBy(run => run.Kind)
            .Select(group => new { Kind = group.Key, FinishedAt = group.Max(run => run.FinishedAt) })
            .ToDictionaryAsync(group => group.Kind, group => group.FinishedAt, cancellationToken);

    public async Task<bool> CompleteAsync(RadarRun result, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var changed = await Runs.Where(run => run.Id == result.Id && run.State == RadarRunState.Running && run.LeaseUntil > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(run => run.State, result.State)
                .SetProperty(run => run.FinishedAt, now)
                .SetProperty(run => run.LeaseUntil, (DateTimeOffset?)null)
                .SetProperty(run => run.Detail, result.Detail)
                .SetProperty(run => run.Received, result.Received)
                .SetProperty(run => run.Imported, result.Imported)
                .SetProperty(run => run.Summarized, result.Summarized)
                .SetProperty(run => run.ApifyCapCents, result.ApifyCapCents)
                .SetProperty(run => run.ApifyCostUsd, result.ApifyCostUsd)
                .SetProperty(run => run.ApifyRunId, result.ApifyRunId)
                .SetProperty(run => run.ModelTokens, result.ModelTokens), cancellationToken);
        return changed == 1;
    }

    private Task<int> ExpireAbandonedAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return Runs.Where(run => run.State == RadarRunState.Running && run.LeaseUntil <= now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(run => run.State, RadarRunState.Failed)
                .SetProperty(run => run.FinishedAt, now)
                .SetProperty(run => run.LeaseUntil, (DateTimeOffset?)null)
                .SetProperty(run => run.Detail, "Radar stopped before the run finished. Check Apify before retrying."), cancellationToken);
    }
}
