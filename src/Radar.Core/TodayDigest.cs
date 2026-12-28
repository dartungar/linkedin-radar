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
    string Topic,
    string Title,
    string Author,
    DateTimeOffset? PublishedAt,
    string Summary,
    string Relevance,
    string Question);

public sealed record DigestPerson(string Name, string Role, string DiscoveryPath, string Evidence);

public sealed record DigestIdea(string Title, string Angle);
