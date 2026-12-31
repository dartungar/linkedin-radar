using NUnit.Framework;
using Radar.Core;
using Radar.Core.Discovery;

namespace Radar.Tests;

public class PostRankingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public void PrefersFreshBackendDiscussionsWithWatchedAuthorsAndReplies()
    {
        var watched = "https://www.linkedin.com/in/test/";
        var posts = new[]
        {
            Post("frontend", 0) with { Topic = BackendTopics.Frontend },
            Post("older", 26) with { CommentCount = 99 },
            Post("newest", 1),
            Post("conversation", 3) with { CommentCount = 2 },
            Post("watched", 5) with { AuthorProfileUrl = watched },
            Post("duplicate", 6) with { AuthorProfileUrl = watched.ToUpperInvariant() }
        };

        var ranked = PostRanking.Today(posts, Now, [watched], 5);

        Assert.That(ranked.Select(post => post.Id), Is.EqualTo(
            new[] { "watched", "conversation", "newest", "older", "frontend" }));
    }

    [Test]
    public void LimitsRepeatedBylinesWithoutCombiningUnknownOrDistinctProfiles()
    {
        var posts = new[]
        {
            Post("a", 1), Post("b", 2) with { Author = "A" },
            Post("c", 3) with { Author = "Unknown author" }, Post("d", 4) with { Author = "Unknown author" },
            Post("e", 5) with { Author = "Sam", AuthorProfileUrl = "https://www.linkedin.com/in/one/" },
            Post("f", 6) with { Author = "Sam", AuthorProfileUrl = "https://www.linkedin.com/in/two/" },
            Post("g", 7)
        };

        Assert.That(PostRanking.Today(posts, Now, [], 5).Select(post => post.Id),
            Is.EqualTo(new[] { "a", "c", "d", "e", "f" }));
    }

    private static DigestPost Post(string id, int age) =>
        new(id, "SQL Server", "", id, Now.AddHours(-age), "", "", "");
}
