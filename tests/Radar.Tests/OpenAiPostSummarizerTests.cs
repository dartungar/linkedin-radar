using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NUnit.Framework;
using Radar.Core;
using Radar.Infrastructure.Discovery;

namespace Radar.Tests;

public sealed class OpenAiPostSummarizerTests
{
    private static readonly Dictionary<string, CachedPostSummary> EmptyCache = [];
    private const string Source = "The ASP.NET Core team reduced database load after replacing a daily polling job with a queue.";
    private const string Summary = "Switching from scheduled polling to queue-driven work lowered demand on the database.";

    [Test]
    public async Task UsesConfiguredModelWithBoundedRequestAndCachesSuccessfulParaphrase()
    {
        var handler = new StubHandler(async request =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var payload = json.RootElement;
            using var input = JsonDocument.Parse(payload.GetProperty("input").GetString()!);
            Assert.Multiple(() =>
            {
                Assert.That(request.RequestUri!.AbsoluteUri, Is.EqualTo("https://api.openai.com/v1/responses"));
                Assert.That(request.Headers.Authorization?.ToString(), Is.EqualTo("Bearer test-key"));
                Assert.That(payload.GetProperty("model").GetString(), Is.EqualTo("gpt-6-luna"));
                Assert.That(payload.GetProperty("store").GetBoolean(), Is.False);
                Assert.That(payload.GetProperty("tools").GetArrayLength(), Is.Zero);
                Assert.That(payload.GetProperty("max_output_tokens").GetInt32(), Is.EqualTo(1_000));
                Assert.That(payload.GetProperty("text").GetProperty("format").GetProperty("strict").GetBoolean(), Is.True);
                Assert.That(input.RootElement.GetArrayLength(), Is.EqualTo(5));
                Assert.That(input.RootElement[0].GetProperty("text").GetString(), Is.EqualTo(Source));
                Assert.That(input.RootElement[0].TryGetProperty("author", out _), Is.False);
            });
            return Response(new { slot = 1, summary = Summary });
        });
        using var client = new HttpClient(handler);
        var summarizer = new OpenAiPostSummarizer(client, "gpt-6-luna", "test-key");
        var candidates = Enumerable.Range(1, 7).Select(index => Candidate(index, Source)).ToArray();

        var result = await summarizer.SummarizeAsync(candidates, EmptyCache);
        var post = result.Posts[0];
        Assert.Multiple(() =>
        {
            Assert.That(handler.Calls, Is.EqualTo(1));
            Assert.That(post.Summary, Is.EqualTo(Summary));
            Assert.That(post.SummaryCacheKey, Has.Length.EqualTo(64));
            Assert.That(result.ModelTokens, Is.EqualTo(700));
            Assert.That(result.Posts.Skip(1).All(other => other.Summary.Length == 0), Is.True);
        });

        var cache = new Dictionary<string, CachedPostSummary> { [post.Id] = new(post.SummaryCacheKey!, post.Summary, post.SourceHash) };
        var paused = new OpenAiPostSummarizer(client, "gpt-6-luna", "test-key", maxNewSummaries: 0);
        var repeat = await paused.SummarizeAsync(candidates, cache);
        Assert.That(repeat.Posts[0].Summary, Is.EqualTo(Summary));
        Assert.That(repeat.Posts.Skip(1).All(other => other.Summary.Length == 0), Is.True);
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task WithoutCredentialsReusesOnlySummariesForUnchangedContent()
    {
        var handler = new StubHandler(_ => Task.FromResult(Response(new { slot = 1, summary = Summary })));
        using var client = new HttpClient(handler);
        var candidate = Candidate(1, Source);
        var enabled = new OpenAiPostSummarizer(client, "test-model", "test-key");
        var post = (await enabled.SummarizeAsync([candidate], EmptyCache)).Posts.Single();
        var cache = new Dictionary<string, CachedPostSummary>
        {
            [post.Id] = new(post.SummaryCacheKey!, post.Summary, post.SourceHash)
        };

        var disabled = new OpenAiPostSummarizer(client, "", "");
        var repeat = await disabled.SummarizeAsync([candidate], cache);
        var changed = await disabled.SummarizeAsync([Candidate(1, Source + " Edited.")], cache);

        Assert.That(repeat.Posts.Single(), Is.EqualTo(post));
        Assert.That(changed.Posts.Single().Summary, Is.Empty);
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task DismissedPostsDoNotUseSummarySlots()
    {
        var handler = new StubHandler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.That(body.RootElement.GetProperty("input").GetString(), Does.Not.Contain("Dismissed"));
            return Response(new { slot = 1, summary = Summary });
        });
        using var client = new HttpClient(handler);
        var summarizer = new OpenAiPostSummarizer(client, "test-model", "test-key", 1);
        var dismissed = Candidate(1, "Dismissed content");
        var result = await summarizer.SummarizeAsync([dismissed, Candidate(2, Source)], EmptyCache,
            dismissed: new HashSet<string> { dismissed.Post.Id });

        Assert.That(result.Posts[0].Summary, Is.Empty);
        Assert.That(result.Posts[1].Summary, Is.EqualTo(Summary));
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task RetainsLinkWhenTheModelRepeatsSourceText()
    {
        var handler = new StubHandler(_ => Task.FromResult(Response(new { slot = 1, summary = Source })));
        using var client = new HttpClient(handler);
        var summarizer = new OpenAiPostSummarizer(client, "gpt-4.1-mini", "test-key");
        var candidate = Candidate(1, Source);

        var copied = await summarizer.SummarizeAsync([candidate], EmptyCache);
        Assert.That(copied.Posts.Single(), Is.EqualTo(candidate.Post));
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task FallsBackToOriginalLinkWhenApiFailsWithoutRetrying()
    {
        var handler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        using var client = new HttpClient(handler);
        var summarizer = new OpenAiPostSummarizer(client, "gpt-6-luna", "test-key");
        var candidate = Candidate(1, Source);

        var result = await summarizer.SummarizeAsync([candidate], EmptyCache);

        Assert.That(result.Posts.Single(), Is.EqualTo(candidate.Post));
        Assert.That(result.Error, Is.EqualTo("HTTP 429"));
        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    private static HarvestPostCandidate Candidate(int id, string text)
    {
        var now = new DateTimeOffset(2026, 12, 29, 13, 0, 0, TimeSpan.Zero);
        return new HarvestPostCandidate(new DigestPost($"linkedin:activity:{id}", "ASP.NET Core", "ASP.NET Core",
            "Sample author", now.AddMinutes(-id), "", "Matched ASP.NET Core terms.", "",
            $"https://www.linkedin.com/feed/update/urn:li:activity:{id}/"), text);
    }

    private static HttpResponseMessage Response(params object[] summaries) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            status = "completed",
            usage = new { total_tokens = 700 },
            output = new[] { new { type = "message", role = "assistant", content = new[]
                { new { type = "output_text", text = JsonSerializer.Serialize(new { summaries }) } } } },
        }),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request);
        }
    }
}
