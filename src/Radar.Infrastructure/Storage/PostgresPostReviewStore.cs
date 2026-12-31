using Microsoft.EntityFrameworkCore;
using Radar.Core;
using Radar.Core.Discovery;

namespace Radar.Infrastructure.Storage;

public sealed class PostgresPostReviewStore(RadarDbContext database, TimeProvider clock) : IPostReviewStore
{
    public async Task<TodayDigest> ListTodayAsync(
        int limit, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var isPreview = await database.IsPreviewAsync(cancellationToken);
        var settings = await new PostgresRadarSettingsStore(database).ReadAsync(cancellationToken);
        var countries = ProfileLocations.Expand(settings.ExcludedProfileLocations);
        var discussions = isPreview ? database.Posts.Where(post => post.OriginalUrl == null)
            : database.RecentDiscussions(now, countries);
        var candidates = await discussions.Where(post => post.ReviewState == PostReviewState.Pending)
            .AsNoTracking().ToListAsync(cancellationToken);
        var posts = PostRanking.Today(candidates.Select(ToDigest), now, settings.Watchlist, limit);
        IReadOnlyList<DigestPerson> people = isPreview ? [] : await new PostgresPersonReviewStore(database, clock)
            .ListTodayAsync(now, settings.Watchlist, countries, cancellationToken);
        var caughtUp = !isPreview && posts.Count == 0 && people.Count == 0
            && await database.RecentDiscussions(now, countries, includeDismissed: true)
                .AnyAsync(post => post.ReviewState != PostReviewState.Pending, cancellationToken);
        return new TodayDigest(posts, people, null, isPreview, caughtUp);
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
