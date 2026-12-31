using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Radar.Core;
using Radar.Infrastructure.Storage;

namespace Radar.Web.Storage;

internal static class HarvestImportCommand
{
    public static async Task<int> RunAsync(string? connectionString, bool commentsOnly)
    {
        var kind = commentsOnly ? RadarRunKind.Comments : RadarRunKind.Posts;
        var target = commentsOnly ? "comments" : "posts";
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("APIFY_API_KEY"))
            || string.IsNullOrWhiteSpace(connectionString))
        {
            return Fail($"Set APIFY_API_KEY and CONNECTIONSTRINGS__RADAR before importing HarvestAPI {target}.");
        }

        try
        {
            var options = new DbContextOptionsBuilder<RadarDbContext>().UseNpgsql(connectionString).Options;
            await using var database = new RadarDbContext(options);
            if ((await database.Database.GetPendingMigrationsAsync()).Any())
            {
                return Fail($"Apply the Radar database migrations before importing {target}.");
            }

            var clock = TimeProvider.System;
            var runs = new PostgresRunStore(database, clock);
            var id = Guid.NewGuid();
            if (!await runs.EnqueueAsync(id, kind))
            {
                return Fail("Another import is queued or running. Check Radar’s Runs page.");
            }

            var stopAt = clock.GetUtcNow().AddMinutes(5).AddSeconds(10);
            while (clock.GetUtcNow() < stopAt)
            {
                if (await runs.ClaimAsync(id) is { } claim)
                {
                    await new ImportRunExecutor(database, runs, clock).ExecuteAsync(claim, CancellationToken.None);
                }

                var run = await runs.ReadAsync(id);
                if (run is not null && run.State is not (RadarRunState.Queued or RadarRunState.Running))
                {
                    Console.WriteLine($"Radar run {id} · {run.State}.");
                    if (run.Detail is { } detail)
                    {
                        Console.WriteLine(detail);
                    }

                    if (run.Received is { } received && run.Imported is { } imported)
                    {
                        Console.WriteLine($"HarvestAPI returned {received} {target}. Stored or refreshed {imported}.");
                    }

                    return run.State == RadarRunState.Failed ? 1 : 0;
                }

                await Task.Delay(TimeSpan.FromSeconds(2));
            }

            return Fail("The import is still present in the Runs page. Check it before retrying.");
        }
        catch (Exception error) when (error is DbException or DbUpdateException or TimeoutException)
        {
            return Fail("Could not read or update the Radar database. Check the database and Runs before retrying.");
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
