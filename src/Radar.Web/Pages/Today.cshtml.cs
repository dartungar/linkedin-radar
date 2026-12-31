using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;
using Radar.Infrastructure.Storage;

namespace Radar.Web.Pages;

public sealed class TodayModel(ITodayDigestReader reader, DisplayClock clock, IPostReviewStore? reviews = null,
    PostgresRunStore? runs = null, IRadarSettingsStore? settings = null) : PageModel
{
    public DateTimeOffset DisplayDate { get; private set; }
    public TodayDigest Digest { get; private set; } = new([], [], null, true);
    public bool CanReview => reviews is not null;
    public DateTimeOffset? Updated { get; private set; }
    public string? RefreshNote { get; private set; }
    public bool RefreshWarning { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        DisplayDate = await clock.ToLocalAsync(clock.UtcNow, cancellationToken);
        Digest = reader.Read();
        if (reviews is null)
        {
            return;
        }

        var digest = await reviews.ListTodayAsync(5, cancellationToken);
        Digest = digest.IsPreview ? Digest with { Posts = digest.Posts } : digest;
        if (runs is null || settings is null)
        {
            return;
        }

        var (posts, comments, updated) = await runs.DigestRefreshAsync(cancellationToken);
        if (updated is { } time)
        {
            Updated = await clock.ToLocalAsync(time, cancellationToken);
        }

        var preferences = await settings.ReadAsync(cancellationToken);
        // The worker checks the schedule once a minute. Failed attempts reset the interval too.
        var overdue = preferences.AutomaticImports && preferences.ApifyLimitCents > 0 &&
            posts?.FinishedAt?.AddHours(preferences.CollectionIntervalHours).AddMinutes(1) < clock.UtcNow;
        (RefreshNote, RefreshWarning) = posts?.State switch
        {
            RadarRunState.Queued or RadarRunState.Running => ("Refreshing discussions", false),
            RadarRunState.Failed => ("Discussion refresh failed", true),
            _ when overdue => ("Scheduled refresh overdue", true),
            RadarRunState.Partial => ("Some summaries unavailable", true),
            _ when comments?.State == RadarRunState.Failed && comments.RequestedAt >= updated => ("Commenter refresh failed", true),
            _ when comments?.State is RadarRunState.Running or RadarRunState.Queued => ("Refreshing commenters", false),
            RadarRunState.Succeeded when posts.Imported == 0 => ("No matches in last refresh", false),
            RadarRunState.Skipped => ("Refresh skipped", false),
            _ => (null, false)
        };
    }
}
