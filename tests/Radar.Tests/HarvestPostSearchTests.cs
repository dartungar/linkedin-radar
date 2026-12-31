using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NUnit.Framework;
using Radar.Core;
using Radar.Infrastructure.Discovery;

namespace Radar.Tests;

public sealed class HarvestPostSearchTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 13, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task RequestsOneCappedRunAndNormalizesEligiblePosts()
    {
        var handler = new StubHandler(async (request, cancellationToken) =>
        {
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var input = payload.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
                Assert.That(request.RequestUri!.GetLeftPart(UriPartial.Path), Is.EqualTo(
                    "https://api.apify.com/v2/actors/harvestapi~linkedin-post-search/runs"));
                Assert.That(request.RequestUri.Query, Does.Contain("maxTotalChargeUsd=0.10"));
                Assert.That(request.RequestUri.Query, Does.Contain("restartOnError=false"));
                Assert.That(request.RequestUri.Query, Does.Contain("forcePermissionLevel=LIMITED_PERMISSIONS"));
                Assert.That(request.RequestUri.Query, Does.Not.Contain("fixture-token"));
                Assert.That(request.Headers.Authorization?.ToString(), Is.EqualTo("Bearer fixture-token"));
                Assert.That(input.GetProperty("postedLimit").GetString(), Is.EqualTo("week"));
                Assert.That(input.GetProperty("maxPosts").GetInt32(), Is.EqualTo(5));
                Assert.That(input.GetProperty("searchQueries").GetArrayLength(), Is.EqualTo(6));
                Assert.That(input.GetProperty("scrapeComments").GetBoolean(), Is.False);
                Assert.That(input.GetProperty("scrapeReactions").GetBoolean(), Is.False);
                Assert.That(input.GetProperty("profileScraperMode").GetString(), Is.EqualTo("short"));
            });

            var results = new[]
            {
                Row("https://de.linkedin.com/posts/sample_rabbitmq-activity-101-xyz?utm_source=test",
                    "RabbitMQ retries after a worker restart. " + new string('x', 500), Now.AddHours(-3),
                    "https://de.linkedin.com/in/sample-engineer/?utm_source=example", commentCount: 2),
                Row("https://www.linkedin.com/feed/update/urn:li:activity:101/", "RabbitMQ retries", Now.AddHours(-3)),
                Row("https://linkedin.com.example.org/feed/update/urn:li:activity:102/", ".NET backend workers", Now),
                Row("https://www.linkedin.com/feed/update/urn:li:activity:103/", "Angular standalone components", Now),
                Row("https://www.linkedin.com/feed/update/urn:li:activity:104/", ".NET background jobs", Now.AddHours(1)),
                Row("https://www.linkedin.com/feed/update/urn:li:activity:105/", "PostgreSQL index", Now.AddDays(-8)),
                Row("https://www.linkedin.com/feed/update/urn:li:activity:106/", "PostgreSQL locks", Now.AddDays(-3),
                    "https://linkedin.com.example.org/in/sample-engineer/"),
            };
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create(results) };
        }, requiresPoll: true);
        using var client = new HttpClient(handler);
        var search = new HarvestPostSearch(client, new FixedClock());

        var receipts = new List<ApifyRunReceipt>();
        var batch = await search.SearchAsync("fixture-token", report: receipts.Add);

        Assert.That(handler.Calls, Is.EqualTo(3));
        Assert.That(receipts, Is.EqualTo(new[] { new ApifyRunReceipt("FixtureRun", null), new ApifyRunReceipt("FixtureRun", 0.003m) }));
        Assert.That(batch.Received, Is.EqualTo(7));
        Assert.That(batch.Candidates.Select(candidate => candidate.Post.Id),
            Is.EqualTo(new[] { "linkedin:activity:101", "linkedin:activity:106" }));
        var candidate = batch.Candidates[0];
        var post = candidate.Post;
        Assert.Multiple(() =>
        {
            Assert.That(post.OriginalUrl, Is.EqualTo("https://www.linkedin.com/feed/update/urn:li:activity:101/"));
            Assert.That(post.Summary, Is.Empty);
            Assert.That(candidate.Text, Does.StartWith("RabbitMQ retries"));
            Assert.That(post.Topic, Is.EqualTo("Microservices · RabbitMQ"));
            Assert.That(post.AuthorProfileUrl, Is.EqualTo("https://www.linkedin.com/in/sample-engineer/"));
            Assert.That(post.AuthorHeadline, Is.EqualTo("Backend engineer"));
            Assert.That(post.CommentCount, Is.EqualTo(2));
            Assert.That(batch.Candidates[1].Post.Topic, Is.EqualTo("PostgreSQL"));
            Assert.That(batch.Candidates[1].Post.AuthorProfileUrl, Is.Null);
            Assert.That(batch.Candidates[1].Post.AuthorHeadline, Is.Null);
            Assert.That(batch.Candidates[1].Post.CommentCount, Is.Null);
        });
    }

    [Test]
    public async Task LocationFilterRequestsProfilesAndReadsOnlyPersonalLocationCodes()
    {
        var handler = new StubHandler(async (request, ct) =>
        {
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.That(payload.RootElement.GetProperty("profileScraperMode").GetString(), Is.EqualTo("main"));
            Assert.That(request.RequestUri!.Query, Does.Contain("maxTotalChargeUsd=0.10"));
            object Post(int id, string path, object? location) => new
            {
                linkedinUrl = $"https://www.linkedin.com/feed/update/urn:li:activity:{id}/",
                content = "PostgreSQL in India",
                postedAt = new { date = Now },
                author = new { name = "Sample", linkedinUrl = $"https://in.linkedin.com/{path}/person-{id}/",
                    info = "Pakistan", location, primaryLocale = new { country = "IN" } }
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new[]
                {
                    Post(1, "in", new { countryCode = "in" }),
                    Post(2, "in", new { countryCode = "DE" }),
                    Post(3, "in", null),
                    Post(4, "in", "India"),
                    Post(5, "in", new { countryCode = "XX" }),
                    Post(6, "company", new { countryCode = "PK" }),
                    Post(7, "in", new { parsed = new { countryCode = "PK" } })
                })
            };
        });
        using var client = new HttpClient(handler);
        var settings = new RadarSettings { ExcludedProfileLocations = ["IN", "PK"] };
        var batch = await new HarvestPostSearch(client, new FixedClock(), settings).SearchAsync("fixture-token");
        Assert.That(batch.Candidates.Select(item => item.Post.AuthorCountryCode),
            Is.EqualTo(new string?[] { "IN", "DE", null, null, null, null, "PK" }));
    }

    [Test]
    public async Task UsesSavedTopicsAndLimitAndExcludesPhrasesBeforeReturningCandidates()
    {
        var handler = new StubHandler(async (request, cancellationToken) =>
        {
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var queries = payload.RootElement.GetProperty("searchQueries").EnumerateArray().Select(query => query.GetString()).ToArray();
            Assert.That(queries, Is.EqualTo(new[] { "\"OpenTelemetry\"" }));
            Assert.That(request.RequestUri!.Query, Does.Contain("maxTotalChargeUsd=0.24"));
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = JsonContent.Create(new[]
                {
                    Row("https://www.linkedin.com/feed/update/urn:li:activity:101/", "OpenTelemetry trace sampling", Now),
                    Row("https://www.linkedin.com/feed/update/urn:li:activity:102/", "RabbitMQ retries", Now),
                    Row("https://www.linkedin.com/feed/update/urn:li:activity:103/", "OpenTelemetry SPONSORED POST", Now),
                }),
            };
        });
        using var client = new HttpClient(handler);
        var settings = new RadarSettings { Topics = [], CustomTopics = ["OpenTelemetry"],
            ExcludedPhrases = ["sponsored post"], ApifyLimitCents = 24 };
        var search = new HarvestPostSearch(client, new FixedClock(), settings);

        var batch = await search.SearchAsync("fixture-token");

        Assert.That(batch.Candidates.Select(candidate => candidate.Post.Id), Is.EqualTo(new[] { "linkedin:activity:101" }));
        Assert.That(batch.Candidates.Single().Post.Topic, Is.EqualTo("OpenTelemetry"));
        var paused = await new HarvestPostSearch(client, new FixedClock(), settings with { ApifyLimitCents = 0 })
            .SearchAsync("fixture-token");
        Assert.That(paused.Candidates, Is.Empty);
        Assert.That(handler.Calls, Is.EqualTo(2));
    }

    [Test]
    public void MissingApiKeyStopsBeforeContactingApify()
    {
        var handler = new StubHandler((_, _) => throw new AssertionException("Apify should not have been called."));
        using var client = new HttpClient(handler);
        var search = new HarvestPostSearch(client, new FixedClock());

        Assert.ThrowsAsync<ArgumentException>(() => search.SearchAsync(" "));
        Assert.That(handler.Calls, Is.Zero);
    }

    [Test]
    public void RateLimitedRunIsNotRetried()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        using var client = new HttpClient(handler);
        var search = new HarvestPostSearch(client, new FixedClock());

        var error = Assert.ThrowsAsync<HttpRequestException>(
            () => search.SearchAsync("fixture-token"));
        Assert.That(error!.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    private static object Row(string url, string text, DateTimeOffset date, string? authorUrl = null, int? commentCount = null) => new
    {
        type = "post",
        linkedinUrl = url,
        content = text,
        author = new { name = "Sample author", linkedinUrl = authorUrl, info = "Backend engineer" },
        postedAt = new { date = date.ToString("O") },
        engagement = new { comments = commentCount },
    };

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, bool requiresPoll = false)
        : HttpMessageHandler
    {
        private HttpResponseMessage? dataset;
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (request.Method == HttpMethod.Post)
            {
                var response = await send(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return response;
                }

                dataset = response;
                return requiresPoll ? ApifyFixture.Run("RUNNING") : ApifyFixture.Run("SUCCEEDED", 0.003m);
            }

            Assert.That(request.Headers.Authorization?.ToString(), Is.EqualTo("Bearer fixture-token"));
            if (request.RequestUri!.AbsolutePath == "/v2/actor-runs/FixtureRun")
            {
                Assert.That(request.RequestUri.Query, Does.Contain("waitForFinish=15"));
                return ApifyFixture.Run("SUCCEEDED", 0.003m);
            }

            Assert.That(request.RequestUri.AbsolutePath, Is.EqualTo("/v2/datasets/FixtureData/items"));
            Assert.That(request.RequestUri.Query, Does.Contain("fields=type,linkedinUrl,content"));
            return dataset!;
        }
    }
}
