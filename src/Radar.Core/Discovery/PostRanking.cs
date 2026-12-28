namespace Radar.Core.Discovery;

public static class PostRanking
{
    public static IReadOnlyList<DigestPost> Today(IEnumerable<DigestPost> posts, DateTimeOffset now,
        IReadOnlyList<string> watchlist, int limit)
    {
        var recent = now.AddDays(-1);
        return posts.OrderBy(post => post.Topic == BackendTopics.Frontend)
            .ThenByDescending(post => post.PublishedAt >= recent)
            .ThenByDescending(post => post.AuthorProfileUrl is { } url && watchlist.Contains(url, StringComparer.OrdinalIgnoreCase))
            .ThenByDescending(post => post.CommentCount > 0)
            .ThenByDescending(post => post.PublishedAt)
            .ThenBy(post => post.Id, StringComparer.Ordinal)
            .DistinctBy(post => post.AuthorProfileUrl ?? (post.Author == "Unknown author" ? post.Id : post.Author),
                StringComparer.OrdinalIgnoreCase)
            .Take(limit).ToArray();
    }
}
