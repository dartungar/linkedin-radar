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
                                   "OriginalUrl", "SourceHash", "SummaryCacheKey", "AuthorProfileUrl", "AuthorHeadline", "CommentCount")
                VALUES ({post.Id}, {post.Topic}, {post.Title}, {post.Author}, {post.PublishedAt},
                        {summary}, {post.Relevance}, {post.Question}, {post.OriginalUrl}, {post.SourceHash}, {post.SummaryCacheKey},
                        {post.AuthorProfileUrl}, {post.AuthorHeadline}, {post.CommentCount})
                ON CONFLICT ("Id") DO UPDATE
                SET "Topic" = excluded."Topic", "Title" = excluded."Title", "Author" = excluded."Author",
                    "Summary" = excluded."Summary", "Relevance" = excluded."Relevance", "Question" = excluded."Question",
                    "SourceHash" = excluded."SourceHash",
                    "SummaryCacheKey" = excluded."SummaryCacheKey",
                    "AuthorProfileUrl" = excluded."AuthorProfileUrl",
                    "AuthorHeadline" = excluded."AuthorHeadline",
                    "CommentCount" = COALESCE(excluded."CommentCount", posts."CommentCount")
                """, cancellationToken);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public static async Task<IReadOnlyDictionary<string, CachedPostSummary>> ReadSummaryCacheAsync(
        RadarDbContext database, string[] postIds, CancellationToken cancellationToken = default) =>
        await database.Posts.AsNoTracking()
            .Where(post => postIds.Contains(post.Id) && post.SummaryCacheKey != null)
            .Select(post => new { post.Id, post.SummaryCacheKey, post.Summary, post.SourceHash })
            .ToDictionaryAsync(post => post.Id,
                post => new CachedPostSummary(post.SummaryCacheKey!, post.Summary, post.SourceHash), cancellationToken);

    public static Task<HashSet<string>> DismissedAsync(
        RadarDbContext database, string[] postIds, CancellationToken cancellationToken) =>
        database.Posts.Where(post => postIds.Contains(post.Id) && post.ReviewState == PostReviewState.Dismissed)
            .Select(post => post.Id).ToHashSetAsync(cancellationToken);
}
