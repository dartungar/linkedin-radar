namespace Radar.Core;

public interface ITodayDigestReader
{
    TodayDigest Read();
}

public sealed record TodayDigest(
    IReadOnlyList<DigestPost> Posts,
    IReadOnlyList<DigestPerson> People,
    DigestIdea? Idea,
    bool IsPreview);

public sealed record DigestPost(
    string Id,
    string Topic,
    string Title,
    string Author,
    DateTimeOffset? PublishedAt,
    string Summary,
    string Relevance,
    string Question,
    string? OriginalUrl = null,
    DateTimeOffset? ExpiresAt = null,
    string? SummaryCacheKey = null,
    string? AuthorProfileUrl = null,
    string? AuthorHeadline = null,
    int? CommentCount = null);

public sealed record CachedPostSummary(string CacheKey, string Text);

public enum PersonDiscoveryPath { Author, Commenter, DirectSearch }

public sealed record PersonEvidence(PersonDiscoveryPath Path, string Reason, string? Url = null, bool OpensComment = false);

public sealed record DigestPerson(string Name, string Role, string? ProfileUrl, IReadOnlyList<PersonEvidence> Evidence);

public sealed record DigestIdea(string Title, string Angle);
