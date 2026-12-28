using System.Net;
using System.Text;
using System.Text.Json;

namespace Radar.ProviderProbe;

internal sealed class HarvestFixture : HttpMessageHandler
{
    public static DateTimeOffset Now { get; } = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var input = payload.RootElement;
        if (request.Method != HttpMethod.Post || request.RequestUri?.Host != "api.apify.com"
            || !request.RequestUri.Query.Contains("maxTotalChargeUsd=0.10", StringComparison.Ordinal)
            || request.Headers.Authorization?.Scheme != "Bearer"
            || input.GetProperty("maxPosts").GetInt32() != 10
            || input.GetProperty("sortBy").GetString() != "date"
            || input.GetProperty("scrapeComments").GetBoolean() || input.GetProperty("scrapeReactions").GetBoolean()
            || input.GetProperty("postedLimitDate").GetDateTimeOffset() != Now.AddHours(-48))
        {
            throw new InvalidOperationException("Invalid HarvestAPI fixture request.");
        }

        var terms = input.GetProperty("searchQueries")[0].GetString();
        var json = terms?.StartsWith("RabbitMQ", StringComparison.Ordinal) == true ? RabbitMqResults : "[]";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private const string RabbitMqResults = """
        [
          {"type":"post","linkedinUrl":"https://www.linkedin.com/posts/radar-sample_retry-activity-1001-test",
           "postedAt":{"date":"2026-12-27T12:00:00Z"},"author":{"linkedinUrl":"https://www.linkedin.com/in/radar-sample/"}},
          {"type":"post","linkedinUrl":"https://www.linkedin.com/feed/update/urn:li:activity:1001/"},
          {"type":"post","linkedinUrl":"https://www.linkedin.com/feed/update/urn:li:activity:1002/",
           "postedAt":{"date":"2026-12-24T10:00:00Z"}},
          {"type":"post","linkedinUrl":"https://www.linkedin.com/feed/update/urn:li:activity:1003/",
           "postedAt":{"date":"unavailable"},"author":{"linkedinUrl":"https://www.linkedin.com/company/radar-sample/"}},
          {"type":"post","linkedinUrl":"https://www.linkedin.com.example.com/feed/update/urn:li:activity:1004/"},
          {"type":"comment","linkedinUrl":"https://www.linkedin.com/feed/update/urn:li:activity:1005/"}
        ]
        """;
}
