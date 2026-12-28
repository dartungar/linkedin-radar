using Microsoft.EntityFrameworkCore;
using Radar.Core;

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
        var ordered = pending.OrderByDescending(post => post.PublishedAt.HasValue).ThenByDescending(post => post.PublishedAt);

        var posts = await ReadPostsAsync(ordered, limit, cancellationToken);
        IReadOnlyList<DigestPerson> people = isPreview ? [] : await ListAuthorsAsync(current, now.AddDays(-7), cancellationToken);
        return (posts, people, isPreview);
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

    private static async Task<IReadOnlyList<DigestPerson>> ListAuthorsAsync(
        IQueryable<StoredPost> current, DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var candidates = current.Where(post => post.AuthorProfileUrl != null && post.OriginalUrl != null
                && post.ReviewState != PostReviewState.Dismissed && post.PublishedAt >= cutoff
                && post.Author != "Unknown author" && post.Author != "")
            .OrderByDescending(post => post.PublishedAt).ThenBy(post => post.Id)
            .Select(post => new { post.Author, post.AuthorHeadline, post.AuthorProfileUrl, post.OriginalUrl, post.Topic });

        var people = new List<DigestPerson>(3);
        var profiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (var candidate in candidates.AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            if (profiles.Add(candidate.AuthorProfileUrl!))
            {
                people.Add(new DigestPerson(candidate.Author, candidate.AuthorHeadline ?? "", "Post author",
                    $"Posted about {candidate.Topic}.", candidate.AuthorProfileUrl, candidate.OriginalUrl));
                if (people.Count == 3)
                {
                    break;
                }
            }
        }

        return people;
    }

    private static Task<List<DigestPost>> ReadPostsAsync(
        IOrderedQueryable<StoredPost> ordered, int limit, CancellationToken cancellationToken) =>
        ordered.ThenBy(post => post.Id).Take(limit)
            .Select(post => new DigestPost(post.Id, post.Topic, post.Title, post.Author, post.PublishedAt,
                post.OriginalUrl == null || post.SummaryCacheKey != null ? post.Summary : "",
                post.Relevance, post.Question, post.OriginalUrl, post.ExpiresAt, post.SummaryCacheKey))
            .ToListAsync(cancellationToken);
}
