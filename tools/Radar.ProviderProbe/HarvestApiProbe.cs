using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Radar.Core.Discovery;

namespace Radar.ProviderProbe;

internal static class HarvestApiProbe
{
    private const int ResultLimit = 10;
    private const int RunTimeoutSeconds = 90;
    private const decimal RunChargeLimitUsd = 0.10m;
    private const string RunEndpoint = "https://api.apify.com/v2/actors/harvestapi~linkedin-post-search/run-sync-get-dataset-items";

    public static async Task<int> RunAsync(
        IEnumerable<Scenario> scenarios,
        IReadOnlyDictionary<string, HashSet<string>> knownUrls,
        string apiKey,
        bool fixture)
    {
        DateTimeOffset now = fixture ? HarvestFixture.Now : DateTimeOffset.UtcNow;
        var cutoff = now.AddHours(-48);
        using HttpClient client = new(fixture
            ? new HarvestFixture()
            : new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(RunTimeoutSeconds + 20),
        };

        Console.WriteLine(fixture ? "HarvestAPI on Apify (synthetic fixture)" : "HarvestAPI on Apify (live)");
        Console.WriteLine($"48-hour cutoff (UTC) {cutoff:O}");
        Console.WriteLine("| Scenario | Returned | Direct posts | With post date | Within 48h | With author profile | Known URLs found |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: |");

        foreach (var scenario in scenarios)
        {
            HarvestPost?[] items;
            try
            {
                items = await GetPostsAsync(client, apiKey, scenario.Terms, cutoff);
            }
            catch (HttpRequestException error)
            {
                string status = error.StatusCode is { } code ? $"HTTP {(int)code}" : "Connection failed";
                Console.Error.WriteLine($"{scenario.Key}: Apify request failed ({status}). Check recent runs in Apify before retrying.");
                return 1;
            }
            catch (OperationCanceledException)
            {
                Console.Error.WriteLine($"{scenario.Key}: Apify request timed out. Check recent runs in Apify before retrying.");
                return 1;
            }
            catch (JsonException)
            {
                Console.Error.WriteLine($"{scenario.Key}: Apify returned an unexpected dataset response.");
                return 1;
            }

            Dictionary<string, HarvestPost> posts = new(StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (item?.Type == "post" && LinkedInLinks.GetIdentity(item.LinkedInUrl, LinkKind.Post) is { } id)
                {
                    posts.TryAdd(id, item);
                }
            }

            var reviewTime = fixture ? now : DateTimeOffset.UtcNow;
            int dated = 0;
            int fresh = 0;
            int profiles = 0;
            foreach (var post in posts.Values)
            {
                if (DateTimeOffset.TryParse(post.PostedAt?.Date, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var postedAt) && postedAt <= reviewTime)
                {
                    dated++;
                    if (postedAt >= cutoff)
                    {
                        fresh++;
                    }
                }

                if (LinkedInLinks.GetIdentity(post.Author?.LinkedInUrl, LinkKind.Profile) is not null)
                {
                    profiles++;
                }
            }

            string coverage = knownUrls.TryGetValue(scenario.Key, out var known)
                ? $"{known.Count(posts.ContainsKey)}/{known.Count}"
                : "—";
            Console.WriteLine($"| {scenario.Key} | {items.Length} | {posts.Count} | {dated} | {fresh} | {profiles} | {coverage} |");
        }

        return 0;
    }

    private static async Task<HarvestPost?[]> GetPostsAsync(HttpClient client, string apiKey, string terms, DateTimeOffset cutoff)
    {
        string url = FormattableString.Invariant(
            $"{RunEndpoint}?timeout={RunTimeoutSeconds}&maxTotalChargeUsd={RunChargeLimitUsd}&limit={ResultLimit}&restartOnError=false&forcePermissionLevel=LIMITED_PERMISSIONS&fields=type,linkedinUrl,postedAt,author");
        using HttpRequestMessage request = new(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new
            {
                searchQueries = new[] { terms },
                maxPosts = ResultLimit,
                postedLimitDate = cutoff.ToString("O", CultureInfo.InvariantCulture),
                sortBy = "date",
                scrapeComments = false,
                scrapeReactions = false,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<HarvestPost?[]>()
            ?? throw new JsonException("Missing HarvestAPI dataset items.");
    }

    private sealed record HarvestPost(string? Type, string? LinkedInUrl, HarvestDate? PostedAt, HarvestAuthor? Author);
    private sealed record HarvestDate(string? Date);
    private sealed record HarvestAuthor(string? LinkedInUrl);
}
