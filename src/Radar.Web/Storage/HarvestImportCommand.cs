using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Radar.Infrastructure.Discovery;
using Radar.Infrastructure.Storage;

namespace Radar.Web.Storage;

internal static class HarvestImportCommand
{
    public static async Task<int> RunAsync(string? connectionString)
    {
        var token = Environment.GetEnvironmentVariable("APIFY_API_KEY");
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(connectionString))
        {
            return Fail("Set APIFY_API_KEY and CONNECTIONSTRINGS__RADAR before importing HarvestAPI posts.");
        }

        try
        {
            var options = new DbContextOptionsBuilder<RadarDbContext>().UseNpgsql(connectionString).Options;
            await using var database = new RadarDbContext(options);
            if ((await database.Database.GetPendingMigrationsAsync()).Any())
            {
                return Fail("Apply the Radar database migrations before importing posts.");
            }

            using var client = CreateClient(TimeSpan.FromSeconds(110), 1_048_576);
            var search = new HarvestPostSearch(client, TimeProvider.System);
            var batch = await search.SearchAsync(token.Trim());
            var result = await SummarizeAsync(database, batch);
            if (result.Error is { } error)
            {
                Console.Error.WriteLine($"OpenAI summaries unavailable ({error}). Posts without a summary will show links.");
            }

            await PostImport.ImportAsync(database, result.Posts);
            var summarized = result.Posts.Count(post => post.SummaryCacheKey is not null);
            Console.WriteLine(FormattableString.Invariant(
                $"HarvestAPI returned {batch.Received} results. Stored or refreshed {result.Posts.Count} posts with {summarized} summaries. Apify run cap ${HarvestPostSearch.ChargeLimitUsd:F2}."));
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
            return Fail("HarvestAPI returned an invalid dataset response. No posts were imported.");
        }
        catch (Exception error) when (error is DbException or DbUpdateException)
        {
            return Fail("Could not read or update the Radar database. Check the database and Apify Runs before retrying.");
        }
    }

    private static async Task<PostSummaryResult> SummarizeAsync(
        RadarDbContext database, HarvestPostBatch batch)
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
        return await new OpenAiPostSummarizer(client, model, key).SummarizeAsync(batch.Candidates, cache);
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
