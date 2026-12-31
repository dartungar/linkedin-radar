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
        var isPreview = await database.IsPreviewAsync(cancellationToken);
        var pending = database.Posts.Where(post => post.ReviewState == PostReviewState.Pending);
        pending = isPreview
            ? pending.Where(post => post.OriginalUrl == null)
            : pending.Where(post => post.OriginalUrl != null && post.PublishedAt >= now.AddDays(-7));

        var settings = await new PostgresRadarSettingsStore(database).ReadAsync(cancellationToken);
        var candidates = await pending.AsNoTracking().ToListAsync(cancellationToken);
        var posts = PostRanking.Today(candidates.Select(ToDigest), now, settings.Watchlist, limit);
        IReadOnlyList<DigestPerson> people = isPreview ? [] : await new PostgresPersonReviewStore(database, clock)
            .ListTodayAsync(now, settings.Watchlist, cancellationToken);
        return (posts, people, isPreview);
    }

    public async Task<IReadOnlyList<DigestPost>> ListAsync(
        PostReviewState state, int limit, CancellationToken cancellationToken, int offset = 0)
    {
        var preview = await database.IsPreviewAsync(cancellationToken);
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

    private static DigestPost ToDigest(StoredPost post) =>
        new(post.Id, post.Topic, post.Title, post.Author, post.PublishedAt,
            post.OriginalUrl == null || post.SummaryCacheKey != null ? post.Summary : "",
            post.Relevance, post.Question, post.OriginalUrl, post.SummaryCacheKey,
            post.AuthorProfileUrl, post.AuthorHeadline, post.CommentCount);
}
