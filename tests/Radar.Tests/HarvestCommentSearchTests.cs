using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NUnit.Framework;
using Radar.Core;
using Radar.Infrastructure.Discovery;

namespace Radar.Tests;

public sealed class HarvestCommentSearchTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 15, 0, 0, TimeSpan.Zero);
    private const string PostUrl = "https://www.linkedin.com/feed/update/urn:li:activity:101/";
    private const string Profile = "https://de.linkedin.com/in/fixture-engineer/?tracking=fixture";
    private const string Content = "In PostgreSQL, the lock duration depends on what each transaction is doing before it commits.";

    [Test]
    public async Task MatchesRelevantCommentsToRequestedThreadsAndKeepsOnlyEvidenceMetadata()
    {
        var handler = new StubHandler();
        using var client = new HttpClient(handler);
        var search = new HarvestCommentSearch(client, new FixedClock());
        var batch = await search.SearchAsync("fixture-token", [new("post-101", PostUrl),
            new("post-102", "https://www.linkedin.com/feed/update/urn:li:activity:102/")]);

        Assert.That(handler.Calls, Is.EqualTo(2));
        Assert.That(batch.Received, Is.EqualTo(9));
        Assert.That(batch.Matches.Select(match => match.CommentId), Is.EqualTo(new[] { "201", "202" }));
        var first = batch.Matches[0];
        Assert.Multiple(() =>
        {
            Assert.That(first.PostId, Is.EqualTo("post-101"));
            Assert.That(first.ProfileUrl, Is.EqualTo("https://www.linkedin.com/in/fixture-engineer/"));
            Assert.That(first.Topic, Is.EqualTo("PostgreSQL"));
            Assert.That(first.Headline, Is.EqualTo("Backend engineer"));
            Assert.That(first.CommentUrl, Is.EqualTo(PostUrl + "?commentUrn=urn%3Ali%3Acomment%3A%28activity%3A101%2C201%29"));
            Assert.That(batch.Matches[1].CommentUrl, Is.Null);
        });
    }

    [Test]
    public async Task SkipsTheProviderCallWithoutValidTargets()
    {
        var handler = new StubHandler();
        using var client = new HttpClient(handler);
        var search = new HarvestCommentSearch(client, new FixedClock());

        var batch = await search.SearchAsync("fixture-token", [new("post", "https://example.org/")]);

        Assert.That(batch.Matches, Is.Empty);
        Assert.That(handler.Calls, Is.Zero);
    }

    [Test]
    public async Task AppliesExclusionsToBothCommentEvidencePaths()
    {
        var handler = new StubHandler();
        using var client = new HttpClient(handler);
        var search = new HarvestCommentSearch(client, new FixedClock(), new RadarSettings { ExcludedPhrases = ["lock duration"] });

        var batch = await search.SearchAsync("fixture-token", [new("post-101", PostUrl),
            new("post-102", "https://www.linkedin.com/feed/update/urn:li:activity:102/")]);

        Assert.That(batch.Received, Is.EqualTo(9));
        Assert.That(batch.Matches, Is.Empty);
    }

    [Test]
    public async Task LocationFilterRequestsEnrichedCommentersUnderTheSameCap()
    {
        using var client = new HttpClient(new StubHandler(enrich: true));
        var settings = new RadarSettings { ExcludedProfileLocations = ["Africa"] };
        var batch = await new HarvestCommentSearch(client, new FixedClock(), settings).SearchAsync("fixture-token",
            [new("post-101", PostUrl), new("post-102", "https://www.linkedin.com/feed/update/urn:li:activity:102/")]);

        Assert.That(batch.Matches.Select(comment => comment.CountryCode), Is.EqualTo(new[] { "NG", null }));
    }

    private sealed class StubHandler(bool enrich = false) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (request.Method == HttpMethod.Post)
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var input = body.RootElement;
                Assert.Multiple(() =>
                {
                    Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/v2/actors/harvestapi~linkedin-post-comments/runs"));
                    Assert.That(request.Headers.Authorization?.ToString(), Is.EqualTo("Bearer fixture-token"));
                    Assert.That(request.RequestUri.Query, Does.Contain("maxTotalChargeUsd=0.10").And.Contain("restartOnError=false"));
                    Assert.That(input.GetProperty("posts").GetArrayLength(), Is.EqualTo(2));
                    Assert.That(input.GetProperty("maxItems").GetInt32(), Is.EqualTo(5));
                    Assert.That(input.GetProperty("scrapeReplies").GetBoolean(), Is.False);
                    Assert.That(input.GetProperty("profileScraperMode").GetString(), Is.EqualTo(enrich ? "main" : "short"));
                });

                return ApifyFixture.Run("SUCCEEDED");
            }

            Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/v2/datasets/FixtureData/items"));

            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = JsonContent.Create(new[]
                {
                    Row("201", PostUrl + "?commentUrn=urn%3Ali%3Acomment%3A%28activity%3A101%2C201%29&utm_source=fixture"),
                    Row("201", PostUrl),
                    Row("202", null),
                    Row("203", PostUrl, text: "Great PostgreSQL post!"),
                    Row("204", PostUrl, profile: "https://linkedin.com.example.org/in/fixture-engineer/"),
                    Row("205", PostUrl, postId: "102"),
                    Row("206", null, postId: "999"),
                    Row("207", PostUrl, at: Now.AddDays(-8)),
                    Row("208", PostUrl, at: Now.AddHours(1)),
                }),
            };
        }

        private object Row(string id, string? url, string text = Content, string profile = Profile,
            string postId = "101", DateTimeOffset? at = null) => new
        {
            id,
            postId,
            linkedinUrl = url,
            commentary = text,
            createdAt = at ?? Now.AddHours(-1),
            actor = new { name = "Fixture Engineer", linkedinUrl = profile, position = "Backend engineer",
                location = enrich && id == "201" ? new { countryCode = "ng" } : null },
        };
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
