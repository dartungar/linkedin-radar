using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;
using Radar.Infrastructure.Storage;
using Radar.Web.Storage;

namespace Radar.Web.Pages;

public sealed class RunsModel(IConfiguration configuration, DisplayClock clock,
    PostgresRunStore? runs = null, IRadarSettingsStore? settings = null) : PageModel
{
    public bool HasStorage => runs is not null && settings is not null;
    public bool HasApify => ProviderConfiguration.HasApify(configuration);
    public bool IsBusy => History.Any(run => run.State is RadarRunState.Queued or RadarRunState.Running);
    public bool CanQueue => HasStorage && HasApify && ApifyCapCents > 0 && !IsBusy;
    public int ApifyCapCents { get; private set; }
    public Guid RequestId { get; } = Guid.NewGuid();
    public IReadOnlyList<RadarRun> History { get; private set; } = [];
    public DateTimeOffset? NextImport { get; private set; }
    public DateTimeOffset? LastPostSuccess { get; private set; }
    public DateTimeOffset? LastCommentSuccess { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        if (runs is null || settings is null)
        {
            return;
        }

        var preferences = await settings.ReadAsync(cancellationToken);
        ApifyCapCents = preferences.ApifyLimitCents;
        History = await runs.RecentAsync(cancellationToken);
        if (HasApify && !IsBusy)
        {
            NextImport = await runs.NextPostImportAsync(preferences, cancellationToken);
        }
        var successes = await runs.LastSuccessesAsync(cancellationToken);
        LastPostSuccess = successes.GetValueOrDefault(RadarRunKind.Posts);
        LastCommentSuccess = successes.GetValueOrDefault(RadarRunKind.Comments);
    }

    public Task<IActionResult> OnPostRefreshAsync(RadarRunKind kind, Guid requestId, CancellationToken cancellationToken) =>
        QueueAsync(kind, requestId, null, cancellationToken);

    public async Task<IActionResult> OnPostRetryAsync(Guid runId, Guid requestId, CancellationToken cancellationToken)
    {
        if (runs is null || await runs.ReadAsync(runId, cancellationToken) is not { State: RadarRunState.Failed } failed)
        {
            return NotFound();
        }

        return await QueueAsync(failed.Kind, requestId, failed.Id, cancellationToken);
    }

    public async Task<string> FormatTimeAsync(DateTimeOffset? instant) => instant is { } time
        ? (await clock.ToLocalAsync(time, HttpContext.RequestAborted)).ToString("MMM d, HH:mm") : "—";

    public static string Dollars(decimal amount) => "$" + amount.ToString("0.00####", CultureInfo.InvariantCulture);

    private async Task<IActionResult> QueueAsync(RadarRunKind kind, Guid requestId, Guid? retryOf, CancellationToken ct)
    {
        if (runs is null || settings is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid || requestId == Guid.Empty || kind is not (RadarRunKind.Posts or RadarRunKind.Comments))
        {
            return BadRequest();
        }

        if (!HasApify || (await settings.ReadAsync(ct)).ApifyLimitCents == 0)
        {
            TempData["RunNotice"] = "Enable Apify imports in Settings before refreshing.";
        }
        else
        {
            TempData["RunNotice"] = await runs.EnqueueAsync(requestId, kind, retryOf, ct)
                ? "Import queued. Check status here as it runs."
                : "Radar already accepted this request or another import is in progress.";
        }

        return RedirectToPage();
    }
}
