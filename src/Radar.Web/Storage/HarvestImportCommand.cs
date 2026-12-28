using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Radar.Core;
using Radar.Infrastructure.Discovery;
using Radar.Infrastructure.Storage;

namespace Radar.Web.Storage;

internal static class HarvestImportCommand
{
    public static async Task<int> RunAsync(string? connectionString, bool commentsOnly)
    {
        var target = commentsOnly ? "comments" : "posts";
        var token = Environment.GetEnvironmentVariable("APIFY_API_KEY");
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(connectionString))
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

            var settings = await new PostgresRadarSettingsStore(database).ReadAsync();
            if (settings.ApifyLimitCents == 0)
            {
                Console.WriteLine("Apify imports are paused in Radar settings.");
                return 0;
            }

            using var client = CreateClient(TimeSpan.FromSeconds(110), 1_048_576);
            if (commentsOnly)
            {
                return await ImportCommentsAsync(database, client, token.Trim(), settings);
            }

            var search = new HarvestPostSearch(client, TimeProvider.System, settings);
            var batch = await search.SearchAsync(token.Trim());
            var result = await SummarizeAsync(database, batch, settings.NewSummariesPerImport);
            if (result.Error is { } error)
            {
                Console.Error.WriteLine($"OpenAI summaries unavailable ({error}). Posts without a summary will show links.");
            }

            await PostImport.ImportAsync(database, result.Posts);
            var summarized = result.Posts.Count(post => post.SummaryCacheKey is not null);
            Console.WriteLine(FormattableString.Invariant(
                $"HarvestAPI returned {batch.Received} results. Stored or refreshed {result.Posts.Count} posts with {summarized} summaries. Apify run cap ${settings.GetApifyLimitUsd():F2}."));
            return 0;
        }
        catch (HttpRequestException error)
        {
            var reason = error.StatusCode is { } status ? $"HTTP {(int)status}" : "connection failed";
            return Fail($"HarvestAPI request failed ({reason}). Check Apify Runs before retrying.");
        }
        catch (OperationCanceledException)
        {
            return Fail("HarvestAPI request timed out. Check Apify Runs before retrying.");
        }
        catch (JsonException)
        {
            return Fail($"HarvestAPI returned an invalid dataset response. No {target} were imported.");
        }
        catch (Exception error) when (error is DbException or DbUpdateException)
        {
            return Fail("Could not read or update the Radar database. Check the database and Apify Runs before retrying.");
        }
    }

    private static async Task<int> ImportCommentsAsync(RadarDbContext database, HttpClient client, string token, RadarSettings settings)
    {
        var clock = TimeProvider.System;
        var discussions = await CommentImport.ReadDiscussionsAsync(database, clock.GetUtcNow());
        if (discussions.Count == 0)
        {
            Console.WriteLine("No current discussions to check for comments. Import posts first.");
            return 0;
        }

        var batch = await new HarvestCommentSearch(client, clock, settings).SearchAsync(token, discussions);
        var count = await CommentImport.ImportAsync(database, batch.Matches, clock.GetUtcNow());
        Console.WriteLine(FormattableString.Invariant(
            $"HarvestAPI returned {batch.Received} comments from {discussions.Count} requested discussions. Stored or refreshed {count} matching comments. Apify run cap ${settings.GetApifyLimitUsd():F2}."));
        return 0;
    }

    private static async Task<PostSummaryResult> SummarizeAsync(
        RadarDbContext database, HarvestPostBatch batch, int maxNewSummaries)
    {
        var model = Environment.GetEnvironmentVariable("AI__MODEL")?.Trim();
        var key = Environment.GetEnvironmentVariable("AI__APIKEY")?.Trim();
        if (batch.Candidates.Count == 0 || string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(key))
        {
            return new PostSummaryResult(batch.Candidates.Select(candidate => candidate.Post).ToArray(), null);
        }

        var ids = batch.Candidates.Select(candidate => candidate.Post.Id).ToArray();
        var cache = await PostImport.ReadSummaryCacheAsync(database, ids, TimeProvider.System.GetUtcNow());
        using var client = CreateClient(TimeSpan.FromSeconds(45), 131_072);
        return await new OpenAiPostSummarizer(client, model, key, maxNewSummaries).SummarizeAsync(batch.Candidates, cache);
    }

    private static HttpClient CreateClient(TimeSpan timeout, int responseLimit) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
    })
    {
        Timeout = timeout,
        MaxResponseContentBufferSize = responseLimit,
    };

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
