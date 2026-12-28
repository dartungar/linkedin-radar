using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Radar.Core;
using Radar.Core.Discovery;

namespace Radar.Infrastructure.Discovery;

public sealed class HarvestCommentSearch(HttpClient client, TimeProvider clock, RadarSettings? preferences = null)
{
    public const int DiscussionLimit = 10;
    private const int CommentsPerDiscussion = 5;
    private const int ActorTimeoutSeconds = 90;
    private const string Endpoint = "https://api.apify.com/v2/actors/harvestapi~linkedin-post-comments/run-sync-get-dataset-items";
    private readonly RadarSettings settings = preferences ?? new();

    public async Task<HarvestCommentBatch> SearchAsync(
        string token, IReadOnlyList<HarvestDiscussion> discussions, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var targets = discussions.Take(DiscussionLimit)
            .Select(discussion => (Discussion: discussion, Identity: LinkedInLinks.GetIdentity(discussion.Url, LinkKind.Post)))
            .Where(target => target.Identity != null)
            .GroupBy(target => Number(target.Identity!), StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        if (targets.Count == 0 || settings.ApifyLimitCents == 0)
        {
            return new HarvestCommentBatch(0, []);
        }

        var limit = targets.Count * CommentsPerDiscussion;
        var url = FormattableString.Invariant(
            $"{Endpoint}?timeout={ActorTimeoutSeconds}&maxTotalChargeUsd={settings.GetApifyLimitUsd():F2}&limit={limit}&restartOnError=false&forcePermissionLevel=LIMITED_PERMISSIONS&fields=type,id,postId,linkedinUrl,commentary,createdAt,actor");
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new
            {
                posts = targets.Values.Select(target => $"https://www.linkedin.com/feed/update/urn:li:{target.Identity}/"),
                maxItems = CommentsPerDiscussion,
                postedLimit = "week",
                scrapeReplies = false,
                profileScraperMode = "short",
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var rows = await response.Content.ReadFromJsonAsync<HarvestComment?[]>(cancellationToken)
            ?? throw new JsonException("Missing HarvestAPI comment dataset items.");

        var now = clock.GetUtcNow();
        var matches = new Dictionary<(string PostId, string CommentId), HarvestCommentMatch>();
        foreach (var row in rows.Take(limit))
        {
            if (row?.PostId is { } postId && targets.TryGetValue(postId, out var target)
                && Normalize(row, target.Discussion, now) is { } match)
            {
                matches.TryAdd((match.PostId, match.CommentId), match);
            }
        }

        return new HarvestCommentBatch(rows.Length, matches.Values.ToArray());
    }

    private HarvestCommentMatch? Normalize(HarvestComment item, HarvestDiscussion discussion, DateTimeOffset now)
    {
        if (item.Type is not (null or "comment") || item.Id is not { Length: > 0 and <= 32 } id
            || !id.All(char.IsAsciiDigit) || LinkedInLinks.GetProfileUrl(item.Actor?.LinkedInUrl) is not { } profileUrl
            || !DateTimeOffset.TryParse(item.CreatedAt, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var createdAt)
            || createdAt > now || createdAt < now.AddDays(-7))
        {
            return null;
        }

        var identity = LinkedInLinks.GetIdentity(item.LinkedInUrl, LinkKind.Post);
        if (!string.IsNullOrWhiteSpace(item.LinkedInUrl) && (identity is null || Number(identity) != item.PostId))
        {
            return null;
        }

        var name = HarvestText.DisplayText(item.Actor?.Name, 100);
        var text = HarvestText.PlainText(item.Commentary ?? "");
        if (name.Length == 0 || text.Length < 60 || BackendTopics.Identify(text, settings) is not { } topic)
        {
            return null;
        }

        return new HarvestCommentMatch(discussion.Id, id, profileUrl, name, HarvestText.DisplayText(item.Actor?.Position, 180),
            topic, createdAt.ToUniversalTime(), GetCommentUrl(item.LinkedInUrl, identity, id));
    }

    private static string Number(string identity) => identity[(identity.IndexOf(':') + 1)..];

    private static string? GetCommentUrl(string? url, string? identity, string id)
    {
        if (identity is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var urn = $"urn:li:comment:({identity},{id})";
        var encoded = Uri.EscapeDataString(urn);
        var hasUrn = uri.Query.TrimStart('?').Split('&').Any(parameter =>
            parameter.StartsWith("commentUrn=", StringComparison.Ordinal)
            && Uri.UnescapeDataString(parameter["commentUrn=".Length..]) == urn);
        return hasUrn ? $"https://www.linkedin.com/feed/update/urn:li:{identity}/?commentUrn={encoded}" : null;
    }

    private sealed record HarvestComment(string? Type, string? Id, string? PostId, string? LinkedInUrl,
        string? Commentary, string? CreatedAt, HarvestActor? Actor);

    private sealed record HarvestActor(string? Name, string? LinkedInUrl, string? Position);
}

public sealed record HarvestDiscussion(string Id, string Url);

public sealed record HarvestCommentBatch(int Received, IReadOnlyList<HarvestCommentMatch> Matches);

public sealed record HarvestCommentMatch(string PostId, string CommentId, string ProfileUrl, string Name,
    string Headline, string Topic, DateTimeOffset CreatedAt, string? CommentUrl);
