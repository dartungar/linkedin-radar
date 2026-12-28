namespace Radar.Core;

public enum RadarRunKind { Posts = 1, Comments }

public enum RadarRunState { Queued, Running, Succeeded, Partial, Failed, Skipped }

public sealed record RadarRun
{
    public Guid Id { get; init; }
    public RadarRunKind Kind { get; init; }
    public RadarRunState State { get; init; }
    public DateTimeOffset RequestedAt { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public DateTimeOffset? LeaseUntil { get; init; }
    public bool Automatic { get; init; }
    public Guid? RetryOf { get; init; }
    public string? Detail { get; init; }
    public int? Received { get; init; }
    public int? Imported { get; init; }
    public int? Summarized { get; init; }
    public int? ApifyCapCents { get; init; }
    public decimal? ApifyCostUsd { get; init; }
    public string? ApifyRunId { get; init; }
    public int? ModelTokens { get; init; }
}
