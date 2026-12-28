using Microsoft.EntityFrameworkCore;
using Radar.Core;

namespace Radar.Infrastructure.Storage;

public static class PostImport
{
    public static async Task ImportAsync(
        RadarDbContext database, IReadOnlyList<DigestPost> posts, CancellationToken cancellationToken = default)
    {
        if (posts.Count == 0)
        {
            return;
        }

        await using var transaction = database.Database.CurrentTransaction is null
            ? await database.Database.BeginTransactionAsync(cancellationToken) : null;

        foreach (var post in posts.OrderBy(post => post.Id, StringComparer.Ordinal))
        {
            var summary = post.OriginalUrl is null || post.SummaryCacheKey is not null ? post.Summary : "";
            await database.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO posts ("Id", "Topic", "Title", "Author", "PublishedAt", "Summary", "Relevance", "Question",
                                   "OriginalUrl", "ExpiresAt", "SummaryCacheKey", "AuthorProfileUrl", "AuthorHeadline", "CommentCount")
                VALUES ({post.Id}, {post.Topic}, {post.Title}, {post.Author}, {post.PublishedAt},
                        {summary}, {post.Relevance}, {post.Question}, {post.OriginalUrl}, {post.ExpiresAt}, {post.SummaryCacheKey},
                        {post.AuthorProfileUrl}, {post.AuthorHeadline}, {post.CommentCount})
                ON CONFLICT ("Id") DO UPDATE
                SET "Topic" = excluded."Topic", "Title" = excluded."Title", "Author" = excluded."Author",
                    "Summary" = excluded."Summary", "Relevance" = excluded."Relevance", "Question" = excluded."Question",
                    "ExpiresAt" = LEAST(posts."ExpiresAt", excluded."ExpiresAt"),
                    "SummaryCacheKey" = excluded."SummaryCacheKey",
                    "AuthorProfileUrl" = COALESCE(excluded."AuthorProfileUrl", posts."AuthorProfileUrl"),
                    "AuthorHeadline" = CASE WHEN excluded."AuthorProfileUrl" IS NULL
                                           THEN posts."AuthorHeadline" ELSE excluded."AuthorHeadline" END,
                    "CommentCount" = COALESCE(excluded."CommentCount", posts."CommentCount")
                """, cancellationToken);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public static async Task<IReadOnlyDictionary<string, CachedPostSummary>> ReadSummaryCacheAsync(
        RadarDbContext database, string[] postIds, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        await database.Posts.AsNoTracking()
            .Where(post => postIds.Contains(post.Id) && post.ExpiresAt > now && post.SummaryCacheKey != null)
            .Select(post => new { post.Id, post.SummaryCacheKey, post.Summary })
            .ToDictionaryAsync(post => post.Id,
                post => new CachedPostSummary(post.SummaryCacheKey!, post.Summary), cancellationToken);

    public static Task<int> DeleteExpiredAsync(
        RadarDbContext database, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        database.Posts.Where(post => post.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
}
