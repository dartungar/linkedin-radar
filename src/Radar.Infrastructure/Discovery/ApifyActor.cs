using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Radar.Infrastructure.Discovery;

internal sealed class ApifyActor(HttpClient client)
{
    private const string Endpoint = "https://api.apify.com/v2";

    public async Task<T?[]> ReadDatasetAsync<T>(string actor, object input, string token, decimal cap, int limit,
        string fields, Action<ApifyRunReceipt>? report, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(110));
        var ct = deadline.Token;
        var url = FormattableString.Invariant(
            $"{Endpoint}/actors/{actor}/runs?timeout=90&maxTotalChargeUsd={cap:F2}&maxItems={limit}&restartOnError=false&forcePermissionLevel=LIMITED_PERMISSIONS");
        var info = await SendAsync<RunEnvelope>(HttpMethod.Post, url, token, input, ct);
        var run = ReadRun(info);
        report?.Invoke(new(run.Id, run.UsageTotalUsd));

        while (run.Status is "READY" or "RUNNING" or "TIMING-OUT" or "ABORTING")
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            var polled = await SendAsync<RunEnvelope>(HttpMethod.Get,
                $"{Endpoint}/actor-runs/{run.Id}?waitForFinish=15", token, null, ct);
            run = ReadRun(polled);
            report?.Invoke(new(run.Id, run.UsageTotalUsd));
        }

        if (run.Status != "SUCCEEDED")
        {
            throw new ApifyRunException(run.Status == "TIMED-OUT");
        }

        if (!IsIdentifier(run.DefaultDatasetId))
        {
            throw new JsonException("Missing Apify dataset identifier.");
        }

        return await SendAsync<T?[]>(HttpMethod.Get,
            $"{Endpoint}/datasets/{run.DefaultDatasetId}/items?limit={limit}&fields={fields}", token, null, ct);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string url, string token, object? payload, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload);
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException("Missing Apify response.");
    }

    private static RunInfo ReadRun(RunEnvelope response) => response.Data is { } run && IsIdentifier(run.Id)
        ? run : throw new JsonException("Missing Apify run identifier.");

    private static bool IsIdentifier(string? id) => id is { Length: > 0 and <= 64 } && id.All(char.IsAsciiLetterOrDigit);

    private sealed record RunEnvelope(RunInfo? Data);
    private sealed record RunInfo(string Id, string? Status, string? DefaultDatasetId, decimal? UsageTotalUsd);
}

public sealed record ApifyRunReceipt(string Id, decimal? CostUsd);

public sealed class ApifyRunException(bool timedOut) : Exception("Apify did not complete the actor run.")
{
    public bool TimedOut { get; } = timedOut;
}
