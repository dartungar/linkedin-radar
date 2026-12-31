namespace Radar.Core;

public interface ITodayDigestReader
{
    TodayDigest Read();
}

public sealed record TodayDigest(
    IReadOnlyList<DigestPost> Posts,
    IReadOnlyList<DigestPerson> People,
    DigestIdea? Idea,
    bool IsPreview,
    bool CaughtUp = false);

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
    string? SummaryCacheKey = null,
    string? AuthorProfileUrl = null,
    string? AuthorHeadline = null,
    int? CommentCount = null,
    string? SourceHash = null,
    string? AuthorCountryCode = null);

public sealed record CachedPostSummary(string CacheKey, string Text, string? SourceHash = null);

public enum PersonDiscoveryPath { Author, Commenter, DirectSearch }

public sealed record PersonEvidence(PersonDiscoveryPath Path, string Reason, string? Url = null, bool OpensComment = false);

public sealed record DigestPerson(string Name, string Role, string? ProfileUrl, IReadOnlyList<PersonEvidence> Evidence,
    bool Following = false, bool Muted = false, bool Contacted = false);

public sealed record DigestIdea(string Title, string Angle);
