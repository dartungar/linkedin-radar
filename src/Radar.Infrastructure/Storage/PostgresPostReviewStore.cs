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
        var current = VisiblePosts(now);
        var isPreview = !await current.AnyAsync(post => post.OriginalUrl != null, cancellationToken);
        var pending = current.Where(post => post.ReviewState == PostReviewState.Pending);
        pending = isPreview
            ? pending.Where(post => post.OriginalUrl == null)
            : pending.Where(post => post.OriginalUrl != null && post.PublishedAt >= now.AddDays(-7));
        var ordered = pending.OrderBy(post => post.Topic == BackendTopics.Frontend)
            .ThenByDescending(post => post.PublishedAt.HasValue).ThenByDescending(post => post.PublishedAt);

        var posts = await ReadPostsAsync(ordered, limit, cancellationToken);
        IReadOnlyList<DigestPerson> people = isPreview ? [] : await ReadPeopleAsync(now, 3, null, cancellationToken);
        return (posts, people, isPreview);
    }

    public async Task<(IReadOnlyList<DigestPerson> People, bool IsPreview)> ListPeopleAsync(
        int limit, PersonDiscoveryPath? path, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var isPreview = !await VisiblePosts(now).AnyAsync(post => post.OriginalUrl != null, cancellationToken);
        return (isPreview ? [] : await ReadPeopleAsync(now, limit, path, cancellationToken), isPreview);
    }

    public async Task<IReadOnlyList<DigestPost>> ListAsync(
        PostReviewState state, int limit, CancellationToken cancellationToken)
    {
        var ordered = VisiblePosts(clock.GetUtcNow()).Where(post => post.ReviewState == state)
            .OrderByDescending(post => post.ReviewedAt);
        return await ReadPostsAsync(ordered, limit, cancellationToken);
    }

    public async Task<bool> TryChangeAsync(
        string postId, PostReviewState from, PostReviewState to, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        DateTimeOffset? reviewedAt = to == PostReviewState.Pending ? null : now;

        var updated = await VisiblePosts(now)
            .Where(post => post.Id == postId && post.ReviewState == from)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.ReviewState, to)
                .SetProperty(post => post.ReviewedAt, reviewedAt), cancellationToken);

        return updated == 1;
    }

    private IQueryable<StoredPost> VisiblePosts(DateTimeOffset now) =>
        database.Posts.Where(post => post.ExpiresAt == null || post.ExpiresAt > now);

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

    private static Task<List<DigestPost>> ReadPostsAsync(
        IOrderedQueryable<StoredPost> ordered, int limit, CancellationToken cancellationToken) =>
        ordered.ThenBy(post => post.Id).Take(limit)
            .Select(post => new DigestPost(post.Id, post.Topic, post.Title, post.Author, post.PublishedAt,
                post.OriginalUrl == null || post.SummaryCacheKey != null ? post.Summary : "",
                post.Relevance, post.Question, post.OriginalUrl, post.ExpiresAt, post.SummaryCacheKey))
            .ToListAsync(cancellationToken);
}
