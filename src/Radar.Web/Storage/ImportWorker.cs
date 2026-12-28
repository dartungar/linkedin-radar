using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Radar.Infrastructure.Storage;

namespace Radar.Web.Storage;

internal sealed class ImportWorker(IServiceScopeFactory scopes, ILogger<ImportWorker> logger) : BackgroundService
{
    public static async Task RunHostAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        var connectionString = builder.Configuration.GetConnectionString("Radar");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Set CONNECTIONSTRINGS__RADAR before starting the import worker.");
        }

        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddDbContext<RadarDbContext>(options => options.UseNpgsql(connectionString));
        builder.Services.AddScoped<PostgresRunStore>();
        builder.Services.AddScoped<ImportRunExecutor>();
        builder.Services.AddHostedService<ImportWorker>();
        using var host = builder.Build();
        await host.RunAsync();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var runs = scope.ServiceProvider.GetRequiredService<PostgresRunStore>();
                if (await runs.ClaimAsync(cancellationToken: stoppingToken) is { } run)
                {
                    var executor = scope.ServiceProvider.GetRequiredService<ImportRunExecutor>();
                    await executor.ExecuteAsync(run, stoppingToken);
                    var completed = await runs.ReadAsync(run.Id, stoppingToken);
                    logger.LogInformation("Import {RunId} ({Kind}) ended with {State}. Received {Received}, imported {Imported}, Apify USD {ApifyCost}.",
                        run.Id, run.Kind, completed?.State, completed?.Received, completed?.Imported, completed?.ApifyCostUsd);
                }
            }
            catch (Exception error) when (error is DbException or DbUpdateException or TimeoutException)
            {
                logger.LogWarning("The import queue could not be reached. The worker will check again.");
            }

            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
        }
    }
}
