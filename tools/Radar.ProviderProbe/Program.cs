using System.Globalization;
using System.Net;
using System.Text.Json;
using Radar.Core.Discovery;
using Radar.ProviderProbe;

Scenario[] scenarios =
[
    new("rabbitmq", LinkKind.Post, "RabbitMQ message delivery failures retries"),
    new("aspnet-latency", LinkKind.Post, "ASP.NET Core latency performance profiling"),
    new("angular-migration", LinkKind.Post, "Angular migration standalone components"),
    new("engineering-managers", LinkKind.Profile, "\"engineering manager\" .NET software"),
    new("staff-engineers", LinkKind.Profile, "\"staff engineer\" .NET software"),
    new("technical-recruiters", LinkKind.Profile, "\"technical recruiter\" .NET software"),
];

const string usage = "Usage: Radar.ProviderProbe --fixture | --live [known-urls.json] | --apify-fixture | --apify [known-urls.json]";
if (args is ["--help"])
{
    Console.WriteLine(usage);
    return 0;
}

bool apify = args.FirstOrDefault() is "--apify" or "--apify-fixture";
bool fixture = args is ["--fixture"] or ["--apify-fixture"];
if (!fixture && args is not (["--live" or "--apify"] or ["--live" or "--apify", _]))
{
    Console.Error.WriteLine(usage);
    return 2;
}

string keyVariable = apify ? "APIFY_API_KEY" : "SEARCH__APIKEY";
string? apiKey = fixture ? "fixture" : Environment.GetEnvironmentVariable(keyVariable)?.Trim();
if (apify && string.IsNullOrWhiteSpace(apiKey))
{
    apiKey = Environment.GetEnvironmentVariable("APIFY_TOKEN")?.Trim();
}

if (string.IsNullOrWhiteSpace(apiKey))
{
    Console.Error.WriteLine(apify
        ? "Set APIFY_API_KEY or APIFY_TOKEN to an Apify API token for --apify."
        : "Set SEARCH__APIKEY to a Brave Search API key for --live.");
    return 2;
}

if (apiKey.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
{
    Console.Error.WriteLine($"The credential for {keyVariable} contains invalid whitespace or control characters.");
    return 2;
}

Dictionary<string, HashSet<string>> knownUrls = new(StringComparer.Ordinal);
try
{
    Dictionary<string, string?[]?> supplied = fixture && !apify
        ? FixtureSearch.KnownUrls
        : args.Length == 2
            ? JsonSerializer.Deserialize<Dictionary<string, string?[]?>>(File.ReadAllText(args[1]))
                ?? throw new JsonException()
            : [];

    foreach (var (scenarioKey, urls) in supplied)
    {
        var scenario = scenarios.SingleOrDefault(scenario => scenario.Key == scenarioKey);
        if (scenario is null || urls is null || urls.Length == 0)
        {
            Console.Error.WriteLine("Known URLs must use a scenario key with a nonempty list of links.");
            return 2;
        }

        HashSet<string> identities = new(StringComparer.Ordinal);
        foreach (var url in urls)
        {
            var identity = LinkedInLinks.GetIdentity(url, scenario.Kind);
            if (identity is null)
            {
                Console.Error.WriteLine($"Invalid LinkedIn {scenario.Kind} URL in known URLs for {scenario.Key}.");
                return 2;
            }

            identities.Add(identity);
        }

        knownUrls.Add(scenario.Key, identities);
    }
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
{
    Console.Error.WriteLine("Could not read the known URLs file as a JSON object of scenario keys and URL arrays.");
    return 2;
}

if (apify)
{
    return await HarvestApiProbe.RunAsync(scenarios.Where(scenario => scenario.Kind == LinkKind.Post), knownUrls, apiKey, fixture);
}

using HttpClient client = new(fixture
    ? new FixtureSearch()
    : new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All })
{
    Timeout = TimeSpan.FromSeconds(15),
};

var search = new BraveSearch(client, apiKey);
List<ScenarioReport> reports = [];
bool stopRequests = false;
foreach (var scenario in scenarios)
{
    var report = new ScenarioReport(scenario);
    reports.Add(report);
    if (stopRequests)
    {
        report.Failure = "Skipped after provider rejection";
        continue;
    }

    try
    {
        for (int offset = 0; offset < 2; offset++)
        {
            report.Requests++;
            var page = await search.GetPageAsync(scenario.Terms, offset);
            var results = page.Web?.Results ?? [];
            report.Returned += results.Length;
            foreach (var hit in results)
            {
                var identity = LinkedInLinks.GetIdentity(hit?.Url, scenario.Kind);
                if (identity is not null && hit is not null)
                {
                    report.Candidates.TryAdd(identity, hit);
                }
            }

            report.MorePages = page.Query?.MoreResultsAvailable;
            if (report.MorePages != true)
            {
                break;
            }
        }
    }
    catch (HttpRequestException error)
    {
        report.Failure = error.StatusCode is { } status ? $"HTTP {(int)status}" : "Connection failed";
        stopRequests = error.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            or HttpStatusCode.PaymentRequired or HttpStatusCode.TooManyRequests;
    }
    catch (OperationCanceledException)
    {
        report.Failure = "Request timed out";
    }
    catch (JsonException)
    {
        report.Failure = "Unexpected response";
    }
}

Console.WriteLine(fixture ? "Brave Web Search probe (synthetic fixture)" : "Brave Web Search probe (live)");
Console.WriteLine("| Discovery path | Scenario | Requests | Returned | Direct links | With snippet | With page date | Known URLs found | Further pages | Status |");
Console.WriteLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | --- | --- | --- |");
foreach (var report in reports)
{
    var path = report.Scenario.Kind == LinkKind.Post ? "Topic posts" : "Direct people search";
    string coverage = report.Completed && knownUrls.TryGetValue(report.Scenario.Key, out var known)
        ? $"{known.Count(report.Candidates.ContainsKey)}/{known.Count}"
        : "—";
    int snippets = report.Candidates.Values.Count(hit => Display(hit.Description) != "—");
    int dates = report.Candidates.Values.Count(hit => Display(hit.PageAge) != "—");
    string furtherPages = report.Completed ? report.MorePages switch { true => "Yes", false => "No", null => "Unknown" } : "—";
    string status = report.Failure ?? (report.Candidates.Count == 0 ? "No matching URL" : "Indexed candidates");
    Console.WriteLine($"| {path} | {report.Scenario.Key} | {report.Requests} | {report.Returned} | {report.Candidates.Count} | {snippets} | {dates} | {coverage} | {furtherPages} | {status} |");
}

Console.WriteLine("| Author resolution | — | — | — | — | — | — | — | — | Unavailable as verified post-to-profile evidence |");
Console.WriteLine("| Commenters | — | — | — | — | — | — | — | — | Unavailable through web search |");
Console.WriteLine("| Watchlist | — | — | — | — | — | — | — | — | Unavailable as an author post feed |");

foreach (var report in reports.Where(report => report.Candidates.Count > 0))
{
    Console.WriteLine($"\n{report.Scenario.Key} ({report.Scenario.Terms} site:linkedin.com)");
    int rank = 0;
    foreach (var hit in report.Candidates.Values.Take(10))
    {
        Console.WriteLine($"  {++rank}. {Display(hit.Title)}");
        Console.WriteLine($"     Result URL: {Display(hit.Url)}");
        Console.WriteLine($"     Search snippet: {Display(hit.Description)}");
        Console.WriteLine($"     Indexed page date: {Display(hit.PageAge)}");
    }
}

return reports.All(report => report.Completed) ? 0 : 1;

static string Display(string? value)
{
    if (value is null)
    {
        return "—";
    }

    // Keep provider content on a single line without terminal control sequences.
    var cleaned = new string(value.Select(character =>
        char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format
            ? ' '
            : character).ToArray()).Trim();
    return cleaned.Length == 0 ? "—" : cleaned;
}

internal sealed record Scenario(string Key, LinkKind Kind, string Terms);

internal sealed class ScenarioReport(Scenario scenario)
{
    public Scenario Scenario { get; } = scenario;
    public OrderedDictionary<string, SearchHit> Candidates { get; } = new(StringComparer.Ordinal);
    public int Requests { get; set; }
    public int Returned { get; set; }
    public bool? MorePages { get; set; }
    public string? Failure { get; set; }
    public bool Completed => Failure is null;
}
