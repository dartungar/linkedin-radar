using System.Data.Common;
using Radar.Infrastructure.Storage;

namespace Radar.Web.Storage;

internal sealed class PostExpiryWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<PostExpiryWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        do
        {
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<RadarDbContext>();
            try
            {
                await PostImport.DeleteExpiredAsync(database, clock.GetUtcNow(), stoppingToken);
            }
            catch (DbException) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Could not remove expired posts. The cleanup will run again in one minute.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
