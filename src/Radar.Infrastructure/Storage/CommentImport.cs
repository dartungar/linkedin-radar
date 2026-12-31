using Microsoft.EntityFrameworkCore;
using Radar.Core.Discovery;
using Radar.Infrastructure.Discovery;

namespace Radar.Infrastructure.Storage;

public static class CommentImport
{
    public static async Task<IReadOnlyList<HarvestDiscussion>> ReadDiscussionsAsync(
        RadarDbContext database, DateTimeOffset now, string[] excludedCountries, CancellationToken cancellationToken = default) =>
        await database.RecentDiscussions(now, excludedCountries)
            .OrderByDescending(post => post.CommentCount ?? 0)
            .ThenBy(post => post.Topic == BackendTopics.Frontend)
            .ThenByDescending(post => post.SummaryCacheKey != null)
            .ThenByDescending(post => post.PublishedAt)
            .ThenBy(post => post.Id)
            .Take(HarvestCommentSearch.DiscussionLimit)
            .Select(post => new HarvestDiscussion(post.Id, post.OriginalUrl!))
            .ToListAsync(cancellationToken);

    public static async Task<int> ImportAsync(RadarDbContext database, IReadOnlyList<HarvestCommentMatch> comments,
        DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        if (comments.Count == 0)
        {
            return 0;
        }

        var count = 0;
        await using var transaction = database.Database.CurrentTransaction is null
            ? await database.Database.BeginTransactionAsync(cancellationToken) : null;
        foreach (var comment in comments.OrderBy(comment => comment.PostId, StringComparer.Ordinal)
            .ThenBy(comment => comment.CommentId, StringComparer.Ordinal))
        {
            count += await database.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO commenters ("PostId", "CommentId", "ProfileUrl", "Name", "Headline", "Topic", "CreatedAt", "CommentUrl")
                SELECT posts."Id", {comment.CommentId}, {comment.ProfileUrl}, {comment.Name}, {comment.Headline},
                       {comment.Topic}, {comment.CreatedAt}, {comment.CommentUrl}
                FROM posts WHERE posts."Id" = {comment.PostId} AND posts."OriginalUrl" IS NOT NULL
                            AND posts."PublishedAt" >= {now.AddDays(-7)} AND posts."ReviewState" <> 'Dismissed'
                FOR KEY SHARE
                ON CONFLICT ("PostId", "CommentId") DO UPDATE
                SET "ProfileUrl" = excluded."ProfileUrl", "Name" = excluded."Name", "Headline" = excluded."Headline",
                    "Topic" = excluded."Topic", "CreatedAt" = excluded."CreatedAt", "CommentUrl" = excluded."CommentUrl"
                """, cancellationToken);
        }

        var countries = ProfileCountryImport.Collect(comments.Select(comment => ((string?)comment.ProfileUrl, comment.CountryCode)));
        await ProfileCountryImport.SaveAsync(database, countries, cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return count;
    }
}
