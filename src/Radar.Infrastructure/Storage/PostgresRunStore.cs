using Microsoft.EntityFrameworkCore;
using Radar.Core;

namespace Radar.Infrastructure.Storage;

public sealed class PostgresRunStore(RadarDbContext database, TimeProvider clock)
{
    private IQueryable<RadarRun> Runs => database.Runs.AsNoTracking();

    public async Task<bool> EnqueueAsync(Guid id, RadarRunKind kind, Guid? retryOf = null,
        CancellationToken cancellationToken = default, bool automatic = false)
    {
        await ExpireAbandonedAsync(cancellationToken);
        return await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO radar_runs ("Id", "Kind", "State", "RequestedAt", "RetryOf", "Automatic")
            VALUES ({id}, {kind.ToString()}, 'Queued', {clock.GetUtcNow()}, {retryOf}, {automatic})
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

    public async Task<DateTimeOffset?> NextPostImportAsync(RadarSettings settings, CancellationToken ct)
    {
        if (!settings.AutomaticImports || settings.ApifyLimitCents == 0)
        {
            return null;
        }

        // Manual imports and failed attempts both restart the interval.
        var last = await Runs.Where(run => run.Kind == RadarRunKind.Posts)
            .MaxAsync(run => run.FinishedAt, ct);
        return last?.AddHours(settings.CollectionIntervalHours) ?? clock.GetUtcNow();
    }

    public async Task<IReadOnlyList<RadarRun>> RecentAsync(CancellationToken cancellationToken = default)
    {
        await ExpireAbandonedAsync(cancellationToken);
        return await Runs.OrderByDescending(run => run.RequestedAt).ThenByDescending(run => run.Id).Take(30)
            .ToListAsync(cancellationToken);
    }

    public async Task<(RadarRun? Posts, RadarRun? Comments, DateTimeOffset? Updated)> DigestRefreshAsync(CancellationToken ct)
    {
        await ExpireAbandonedAsync(ct);
        var latest = await Runs.GroupBy(run => run.Kind)
            .Select(group => group.OrderByDescending(run => run.RequestedAt).ThenByDescending(run => run.Id).First())
            .ToListAsync(ct);
        var posts = latest.SingleOrDefault(run => run.Kind == RadarRunKind.Posts);
        var comments = latest.SingleOrDefault(run => run.Kind == RadarRunKind.Comments);
        var updated = posts?.State is RadarRunState.Succeeded or RadarRunState.Partial
            ? posts.FinishedAt
            : (await LastSuccessesAsync(ct)).GetValueOrDefault(RadarRunKind.Posts);
        return (posts, comments, updated);
    }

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
        var cutoff = now.AddMinutes(-15);
        return Runs.Where(run => (run.State == RadarRunState.Running && run.LeaseUntil <= now)
                || (run.State == RadarRunState.Queued && run.RequestedAt <= cutoff))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(run => run.State, RadarRunState.Failed)
                .SetProperty(run => run.FinishedAt, now)
                .SetProperty(run => run.LeaseUntil, (DateTimeOffset?)null)
                .SetProperty(run => run.Detail, run => run.State == RadarRunState.Queued
                    ? "The worker did not start this import within 15 minutes."
                    : "Radar stopped before the run finished. Check Apify before retrying."), cancellationToken);
    }
}
