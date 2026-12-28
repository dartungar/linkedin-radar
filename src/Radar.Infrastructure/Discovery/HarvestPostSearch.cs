using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Radar.Core;
using Radar.Core.Discovery;

namespace Radar.Infrastructure.Discovery;

public sealed class HarvestPostSearch(HttpClient client, TimeProvider clock, RadarSettings? preferences = null)
{
    private const int PostsPerQuery = 5;
    private const int ActorTimeoutSeconds = 90;
    private static readonly TimeSpan Retention = TimeSpan.FromHours(48);
    private const string Endpoint = "https://api.apify.com/v2/actors/harvestapi~linkedin-post-search/run-sync-get-dataset-items";
    private readonly RadarSettings settings = preferences ?? new();

    public async Task<HarvestPostBatch> SearchAsync(
        string token, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var now = clock.GetUtcNow();
        var expiry = now.Add(Retention);
        var queries = BackendTopics.GetSearchQueries(settings);
        if (queries.Length == 0 || settings.ApifyLimitCents == 0)
        {
            return new HarvestPostBatch(0, []);
        }

        var resultLimit = queries.Length * PostsPerQuery;
        var url = FormattableString.Invariant(
            $"{Endpoint}?timeout={ActorTimeoutSeconds}&maxTotalChargeUsd={settings.GetApifyLimitUsd():F2}&limit={resultLimit}&restartOnError=false&forcePermissionLevel=LIMITED_PERMISSIONS&fields=type,linkedinUrl,content,author,postedAt,engagement");

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new
            {
                searchQueries = queries,
                maxPosts = PostsPerQuery,
                postedLimit = "week",
                sortBy = "date",
                scrapeComments = false,
                scrapeReactions = false,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var rows = await response.Content.ReadFromJsonAsync<HarvestPost?[]>(cancellationToken)
            ?? throw new JsonException("Missing HarvestAPI dataset items.");

        var posts = new Dictionary<string, HarvestPostCandidate>(StringComparer.Ordinal);
        foreach (var row in rows.Take(resultLimit))
        {
            if (Normalize(row, now, expiry) is { } candidate)
            {
                posts.TryAdd(candidate.Post.Id, candidate);
            }
        }

        return new HarvestPostBatch(rows.Length, posts.Values.ToArray());
    }

    private HarvestPostCandidate? Normalize(HarvestPost? item, DateTimeOffset now, DateTimeOffset expiry)
    {
        if (item is null || item.Type is not (null or "post")
            || LinkedInLinks.GetIdentity(item.LinkedInUrl, LinkKind.Post) is not { Length: <= 100 } identity
            || string.IsNullOrWhiteSpace(item.Content)
            || !DateTimeOffset.TryParse(item.PostedAt?.Date, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var publishedAt)
            || publishedAt > now || publishedAt < now.AddDays(-7))
        {
            return null;
        }

        var text = HarvestText.PlainText(item.Content);
        var topic = BackendTopics.Identify(text, settings);
        if (topic is null)
        {
            return null;
        }

        var author = HarvestText.DisplayText(item.Author?.Name, 100);
        var profileUrl = LinkedInLinks.GetProfileUrl(item.Author?.LinkedInUrl);
        var headline = profileUrl is null ? null : HarvestText.DisplayText(item.Author?.Info, 180);
        var post = new DigestPost($"linkedin:{identity}", topic, topic,
            author.Length == 0 ? "Unknown author" : author, publishedAt.ToUniversalTime(),
            "", $"Matched {topic} terms.", "",
            $"https://www.linkedin.com/feed/update/urn:li:{identity}/", expiry,
            AuthorProfileUrl: profileUrl, AuthorHeadline: headline,
            CommentCount: item.Engagement?.Comments is >= 0 ? item.Engagement.Comments : null);
        return new HarvestPostCandidate(post, text);
    }

    private sealed record HarvestPost(string? Type, string? LinkedInUrl, string? Content, HarvestAuthor? Author,
        HarvestDate? PostedAt, HarvestEngagement? Engagement);

    private sealed record HarvestAuthor(string? Name, string? LinkedInUrl, string? Info);
    private sealed record HarvestDate(string? Date);
    private sealed record HarvestEngagement(int? Comments);
}

public sealed record HarvestPostBatch(int Received, IReadOnlyList<HarvestPostCandidate> Candidates);

public sealed class HarvestPostCandidate(DigestPost post, string text)
{
    public DigestPost Post { get; } = post;
    public string Text { get; } = text;
}
