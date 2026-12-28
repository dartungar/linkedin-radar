using Microsoft.EntityFrameworkCore;
using Radar.Core;
using Radar.Core.Discovery;

namespace Radar.Infrastructure.Storage;

public sealed class PostgresPostReviewStore(RadarDbContext database, TimeProvider clock) : IPostReviewStore
{
    public async Task<(IReadOnlyList<DigestPost> Posts, IReadOnlyList<DigestPerson> People, bool IsPreview)> ListTodayAsync(
        int limit, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var isPreview = await IsPreviewAsync(cancellationToken);
        var pending = database.Posts.Where(post => post.ReviewState == PostReviewState.Pending);
        pending = isPreview
            ? pending.Where(post => post.OriginalUrl == null)
            : pending.Where(post => post.OriginalUrl != null && post.PublishedAt >= now.AddDays(-7));

        var settings = await new PostgresRadarSettingsStore(database).ReadAsync(cancellationToken);
        var candidates = await pending.AsNoTracking().ToListAsync(cancellationToken);
        var posts = PostRanking.Today(candidates.Select(ToDigest), now, settings.Watchlist, limit);
        IReadOnlyList<DigestPerson> people = isPreview ? [] : await ReadPeopleAsync(now, 3, null, cancellationToken);
        return (posts, people, isPreview);
    }

    public async Task<(IReadOnlyList<DigestPerson> People, bool IsPreview)> ListPeopleAsync(
        int limit, PersonDiscoveryPath? path, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var isPreview = await IsPreviewAsync(cancellationToken);
        return (isPreview ? [] : await ReadPeopleAsync(now, limit, path, cancellationToken), isPreview);
    }

    private async Task<bool> IsPreviewAsync(CancellationToken ct) =>
        !await database.Runs.AnyAsync(run => run.Kind == RadarRunKind.Posts &&
            (run.State == RadarRunState.Succeeded || run.State == RadarRunState.Partial), ct)
        && !await database.Posts.AnyAsync(post => post.OriginalUrl != null, ct);

    public async Task<IReadOnlyList<DigestPost>> ListAsync(
        PostReviewState state, int limit, CancellationToken cancellationToken, int offset = 0)
    {
        var preview = await IsPreviewAsync(cancellationToken);
        var posts = await database.Posts.AsNoTracking()
            .Where(post => post.ReviewState == state && (post.OriginalUrl == null) == preview)
            .OrderByDescending(post => post.ReviewedAt).ThenBy(post => post.Id)
            .Skip(offset).Take(limit).ToListAsync(cancellationToken);
        return posts.Select(ToDigest).ToArray();
    }

    public async Task<bool> TryChangeAsync(
        string postId, PostReviewState from, PostReviewState to, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        DateTimeOffset? reviewedAt = to == PostReviewState.Pending ? null : now;

        var updated = await database.Posts
            .Where(post => post.Id == postId && post.ReviewState == from)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.ReviewState, to)
                .SetProperty(post => post.ReviewedAt, reviewedAt), cancellationToken);

        return updated == 1;
    }

    private async Task<IReadOnlyList<DigestPerson>> ReadPeopleAsync(
        DateTimeOffset now, int limit, PersonDiscoveryPath? path, CancellationToken cancellationToken)
    {
        var discussions = database.RecentDiscussions(now);
        var authors = await discussions.Where(post => post.AuthorProfileUrl != null && post.Author != "Unknown author" && post.Author != "")
            .Select(post => new PersonSighting(post.AuthorProfileUrl!, post.Author, post.AuthorHeadline ?? "",
                post.PublishedAt!.Value, post.Topic, post.OriginalUrl!, PersonDiscoveryPath.Author, false))
            .ToListAsync(cancellationToken);

        var commenters = await database.Commenters.Join(discussions, comment => comment.PostId, post => post.Id,
                (comment, post) => new PersonSighting(comment.ProfileUrl, comment.Name, comment.Headline, comment.CreatedAt,
                    comment.Topic, comment.CommentUrl ?? post.OriginalUrl!, PersonDiscoveryPath.Commenter, comment.CommentUrl != null))
            .ToListAsync(cancellationToken);

        return authors.Concat(commenters)
            .OrderByDescending(sighting => sighting.At)
            .ThenBy(sighting => sighting.Url, StringComparer.Ordinal)
            .GroupBy(sighting => sighting.ProfileUrl, StringComparer.OrdinalIgnoreCase)
            .Where(group => path is null || group.Any(sighting => sighting.Path == path))
            .OrderByDescending(group => group.Any(sighting => sighting.Topic != BackendTopics.Frontend))
            .ThenByDescending(group => group.Select(sighting => sighting.Path).Distinct().Count())
            .Take(limit)
            .Select(group => new DigestPerson(group.First().Name,
                group.Select(sighting => sighting.Role).FirstOrDefault(role => role.Length != 0) ?? "", group.Key,
                group.DistinctBy(sighting => sighting.Path).Select(sighting => sighting.ToEvidence()).ToArray()))
            .ToArray();
    }

    private sealed record PersonSighting(string ProfileUrl, string Name, string Role, DateTimeOffset At,
        string Topic, string Url, PersonDiscoveryPath Path, bool OpensComment)
    {
        public PersonEvidence ToEvidence() => new(Path, Path == PersonDiscoveryPath.Author
            ? $"Posted about {Topic}." : $"Comment mentions {Topic}.", Url, OpensComment);
    }

    private static DigestPost ToDigest(StoredPost post) =>
        new(post.Id, post.Topic, post.Title, post.Author, post.PublishedAt,
            post.OriginalUrl == null || post.SummaryCacheKey != null ? post.Summary : "",
            post.Relevance, post.Question, post.OriginalUrl, post.SummaryCacheKey,
            post.AuthorProfileUrl, post.AuthorHeadline, post.CommentCount);
}
