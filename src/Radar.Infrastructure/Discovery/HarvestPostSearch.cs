using System.Globalization;
using Radar.Core;
using Radar.Core.Discovery;

namespace Radar.Infrastructure.Discovery;

public sealed class HarvestPostSearch(HttpClient client, TimeProvider clock, RadarSettings? preferences = null)
{
    private const int PostsPerQuery = 5;
    private readonly RadarSettings settings = preferences ?? new();

    public async Task<HarvestPostBatch> SearchAsync(
        string token, CancellationToken cancellationToken = default, Action<ApifyRunReceipt>? report = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var now = clock.GetUtcNow();
        var queries = BackendTopics.GetSearchQueries(settings);
        if (queries.Length == 0 || settings.ApifyLimitCents == 0)
        {
            return new HarvestPostBatch(0, []);
        }

        var resultLimit = queries.Length * PostsPerQuery;
        var input = new
        {
            searchQueries = queries,
            maxPosts = PostsPerQuery,
            postedLimit = "week",
            sortBy = "date",
            profileScraperMode = settings.ExcludedProfileLocations.Length == 0 ? "short" : "main",
            scrapeComments = false,
            scrapeReactions = false,
        };
        var rows = await new ApifyActor(client).ReadDatasetAsync<HarvestPost>("harvestapi~linkedin-post-search", input,
            token, settings.GetApifyLimitUsd(), resultLimit, "type,linkedinUrl,content,author,postedAt,engagement", report, cancellationToken);

        var posts = new Dictionary<string, HarvestPostCandidate>(StringComparer.Ordinal);
        foreach (var row in rows.Take(resultLimit))
        {
            if (Normalize(row, now) is { } candidate)
            {
                posts.TryAdd(candidate.Post.Id, candidate);
            }
        }

        return new HarvestPostBatch(rows.Length, posts.Values.ToArray());
    }

    private HarvestPostCandidate? Normalize(HarvestPost? item, DateTimeOffset now)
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
            $"https://www.linkedin.com/feed/update/urn:li:{identity}/",
            AuthorProfileUrl: profileUrl, AuthorHeadline: headline,
            CommentCount: item.Engagement?.Comments is >= 0 ? item.Engagement.Comments : null,
            AuthorCountryCode: profileUrl is null ? null : HarvestText.CountryCode(item.Author!.Location));
        return new HarvestPostCandidate(post, text);
    }

    private sealed record HarvestPost(string? Type, string? LinkedInUrl, string? Content, HarvestAuthor? Author,
        HarvestDate? PostedAt, HarvestEngagement? Engagement);

    private sealed record HarvestAuthor(string? Name, string? LinkedInUrl, string? Info, System.Text.Json.JsonElement Location);
    private sealed record HarvestDate(string? Date);
    private sealed record HarvestEngagement(int? Comments);
}

public sealed record HarvestPostBatch(int Received, IReadOnlyList<HarvestPostCandidate> Candidates);

public sealed class HarvestPostCandidate(DigestPost post, string text)
{
    public DigestPost Post { get; } = post;
    public string Text { get; } = text;
}
