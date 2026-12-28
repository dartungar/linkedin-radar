using System.Net;
using System.Text;

namespace Radar.ProviderProbe;

internal sealed class FixtureSearch : HttpMessageHandler
{
    public static Dictionary<string, string?[]?> KnownUrls => new(StringComparer.Ordinal)
    {
        ["rabbitmq"] =
        [
            "https://www.linkedin.com/feed/update/urn:li:activity:1001/",
            "https://www.linkedin.com/feed/update/urn:li:share:1002/",
            "https://www.linkedin.com/feed/update/urn:li:activity:9999/",
        ],
        ["engineering-managers"] = ["https://www.linkedin.com/in/radar-sample-manager/"],
    };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var query = Uri.UnescapeDataString(request.RequestUri!.Query);
        string json = query switch
        {
            _ when query.StartsWith("?q=RabbitMQ", StringComparison.Ordinal) =>
                query.Contains("&offset=0&", StringComparison.Ordinal) ? RabbitFirstPage : RabbitSecondPage,
            _ when query.StartsWith("?q=\"engineering manager\"", StringComparison.Ordinal) => Profiles,
            _ => """{"type":"search","query":{"more_results_available":false}}""",
        };

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });
    }

    private const string RabbitFirstPage = """
        {"type":"search","query":{"more_results_available":true},"web":{"results":[
          {"url":"https://www.linkedin.com/posts/radar-sample_rabbitmq-retry-activity-1001-abcd?utm_source=test",
           "title":"Fixture: Retry after a worker restart", "description":"The worker lost its acknowledgement.",
           "page_age":"2026-12-27T00:00:00Z"},
          {"url":"https://linkedin.com.example.org/feed/update/urn:li:activity:9999/","title":"Unrelated host"},
          null
        ]}}
        """;

    private const string RabbitSecondPage = """
        {"type":"search","query":{"more_results_available":false},"web":{"results":[
          {"url":"https://linkedin.com/feed/update/urn%3Ali%3Aactivity%3A1001/","title":"Same activity URL"},
          {"url":"https://www.linkedin.com/feed/update/urn:li:share:1002/","title":"Fixture: Redelivery"}
        ]}}
        """;

    private const string Profiles = """
        {"type":"search","query":{"more_results_available":false},"web":{"results":[
          {"url":"https://uk.linkedin.com/in/radar-sample-manager/?trk=example","title":"Fixture: Sample engineering manager",
           "description":"Leads a .NET platform team."},
          {"url":"https://www.linkedin.com/in/radar-sample-manager/details/experience/","title":"Profile subpage"}
        ]}}
        """;
}
