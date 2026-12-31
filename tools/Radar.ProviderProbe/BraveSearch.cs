using System.Net.Http.Json;
using System.Text.Json;

namespace Radar.ProviderProbe;

internal sealed class BraveSearch(HttpClient client, string apiKey)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public async Task<SearchResponse> GetPageAsync(string terms, int offset)
    {
        var query = Uri.EscapeDataString($"{terms} site:linkedin.com");
        var url = FormattableString.Invariant(
            $"https://api.search.brave.com/res/v1/web/search?q={query}&count=10&offset={offset}&country=ALL&result_filter=web&spellcheck=false&text_decorations=false");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Accept", "application/json");
        request.Headers.Add("X-Subscription-Token", apiKey);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();

        var page = await response.Content.ReadFromJsonAsync<SearchResponse>(JsonOptions);
        if (page?.Type != "search" || page.Web is { Results: null })
        {
            throw new JsonException("Unexpected Brave web search response.");
        }

        return page;
    }
}

internal sealed record SearchResponse(string? Type, SearchQuery? Query, WebResults? Web);
internal sealed record SearchQuery(bool? MoreResultsAvailable);
internal sealed record WebResults(SearchHit?[]? Results);
internal sealed record SearchHit(string? Url, string? Title, string? Description, string? PageAge);
