using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Radar.Core;
using Radar.Core.Discovery;
using Radar.Infrastructure.Discovery;
using Radar.Infrastructure.Storage;

namespace Radar.Web.Storage;

internal sealed class ImportRunExecutor(RadarDbContext database, PostgresRunStore runs, TimeProvider clock)
{
    public async Task ExecuteAsync(RadarRun run, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        var ct = deadline.Token;
        var result = run;
        void RecordApifyReceipt(ApifyRunReceipt receipt) => result = result with
        {
            ApifyRunId = receipt.Id,
            ApifyCostUsd = receipt.CostUsd,
        };

        try
        {
            var settings = await new PostgresRadarSettingsStore(database).ReadAsync(ct);
            result = result with { ApifyCapCents = settings.ApifyLimitCents };
            var token = Environment.GetEnvironmentVariable("APIFY_API_KEY")?.Trim();
            if (run.Automatic && !settings.AutomaticImports)
            {
                result = result with { State = RadarRunState.Skipped, Detail = "Automatic imports are off." };
            }
            else if (settings.ApifyLimitCents == 0)
            {
                result = result with { State = RadarRunState.Skipped, Detail = "Apify imports are paused in Radar settings." };
            }
            else if (string.IsNullOrWhiteSpace(token))
            {
                result = result with { State = RadarRunState.Failed, Detail = "Set APIFY_API_KEY on the import worker." };
            }
            else if (run.Kind == RadarRunKind.Posts && BackendTopics.GetSearchQueries(settings).Length == 0)
            {
                result = result with { State = RadarRunState.Skipped, Detail = "Select discussion topics in Settings before importing posts." };
            }
            else
            {
                var excludedCountries = ProfileLocations.Expand(settings.ExcludedProfileLocations);
                // Enriched profiles can include work and education history in the provider response.
                using var apify = CreateClient(TimeSpan.FromSeconds(35), excludedCountries.Length == 0 ? 1_048_576 : 8_388_608);
                if (run.Kind == RadarRunKind.Posts)
                {
                    var batch = await new HarvestPostSearch(apify, clock, settings).SearchAsync(token, ct, RecordApifyReceipt);
                    result = result with { Received = batch.Received };
                    var summaries = await SummarizeAsync(batch, settings.NewSummariesPerImport, excludedCountries, ct);
                    result = result with { ModelTokens = summaries.ModelTokens };
                    await using var transaction = await database.Database.BeginTransactionAsync(ct);
                    await PostImport.ImportAsync(database, summaries.Posts, ct);
                    result = result with
                    {
                        State = summaries.Error is null ? RadarRunState.Succeeded : RadarRunState.Partial,
                        Detail = summaries.Error is { } error ? $"OpenAI summaries unavailable ({error}). Posts were imported." : null,
                        Imported = summaries.Posts.Count,
                        Summarized = summaries.Posts.Count(post => post.SummaryCacheKey != null),
                    };
                    if (await runs.CompleteAsync(result, ct))
                    {
                        if (run.Automatic && result.Imported > 0)
                        {
                            await runs.EnqueueAsync(Guid.NewGuid(), RadarRunKind.Comments, cancellationToken: ct, automatic: true);
                        }
                        await transaction.CommitAsync(ct);
                    }

                    return;
                }

                var discussions = await CommentImport.ReadDiscussionsAsync(database, clock.GetUtcNow(), excludedCountries, ct);
                if (discussions.Count > 0)
                {
                    var batch = await new HarvestCommentSearch(apify, clock, settings)
                        .SearchAsync(token, discussions, ct, RecordApifyReceipt);
                    result = result with { Received = batch.Received };
                    await using var transaction = await database.Database.BeginTransactionAsync(ct);
                    var count = await CommentImport.ImportAsync(database, batch.Matches, clock.GetUtcNow(), ct);
                    result = result with { State = RadarRunState.Succeeded, Imported = count };
                    if (await runs.CompleteAsync(result, ct))
                    {
                        await transaction.CommitAsync(ct);
                    }

                    return;
                }

                result = result with { State = RadarRunState.Skipped, Detail = "No current discussions. Refresh discussions first." };
            }
        }
        catch (HttpRequestException error)
        {
            var reason = error.StatusCode is { } status ? $"HTTP {(int)status}" : "connection failed";
            result = Failed(result, $"Apify request failed ({reason}). Check Apify before retrying.");
        }
        catch (ApifyRunException error)
        {
            result = Failed(result, error.TimedOut ? "The Apify actor timed out." : "The Apify actor ended without completing.");
        }
        catch (OperationCanceledException)
        {
            result = Failed(result, cancellationToken.IsCancellationRequested
                ? "Radar stopped before the run finished. Check Apify before retrying."
                : "The import timed out. Check Apify before retrying.");
        }
        catch (JsonException)
        {
            result = Failed(result, "Apify returned an invalid response. Check Apify before retrying.");
        }
        catch (Exception error) when (error is DbException or DbUpdateException or TimeoutException)
        {
            result = Failed(result, "Radar could not update the database. Check Apify before retrying.");
        }

        using var finishDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await runs.CompleteAsync(result, finishDeadline.Token);
    }

    private async Task<PostSummaryResult> SummarizeAsync(HarvestPostBatch batch, int maxNewSummaries, string[] excludedCountries, CancellationToken ct)
    {
        var model = Environment.GetEnvironmentVariable("AI__MODEL")?.Trim();
        var key = Environment.GetEnvironmentVariable("AI__APIKEY")?.Trim();
        if (batch.Candidates.Count == 0)
        {
            return new PostSummaryResult([], null);
        }

        var ids = batch.Candidates.Select(candidate => candidate.Post.Id).ToArray();
        var cache = await PostImport.ReadSummaryCacheAsync(database, ids, ct);
        var skip = await PostImport.DismissedAsync(database, ids, ct);
        skip.UnionWith(await PostImport.ExcludedByLocationAsync(database,
            batch.Candidates.Select(candidate => candidate.Post).ToArray(), excludedCountries, ct));
        using var client = CreateClient(TimeSpan.FromSeconds(45), 131_072);
        return await new OpenAiPostSummarizer(client, model ?? "", key ?? "", maxNewSummaries)
            .SummarizeAsync(batch.Candidates, cache, ct, skip);
    }

    private static RadarRun Failed(RadarRun result, string detail) => result with
    {
        State = RadarRunState.Failed, Detail = detail, Imported = null, Summarized = null,
    };

    private static HttpClient CreateClient(TimeSpan timeout, int responseLimit) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
    })
    {
        Timeout = timeout,
        MaxResponseContentBufferSize = responseLimit,
    };
}
