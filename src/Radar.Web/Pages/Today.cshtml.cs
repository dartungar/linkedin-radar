using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;

namespace Radar.Web.Pages;

public sealed class TodayModel(ITodayDigestReader reader, DisplayClock clock, IPostReviewStore? reviews = null) : PageModel
{
    public DateTimeOffset DisplayDate { get; private set; }

    public TodayDigest Digest { get; private set; } = new([], [], null, true);

    public bool CanReview => reviews is not null;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        DisplayDate = await clock.ToLocalAsync(clock.UtcNow, cancellationToken);
        Digest = reader.Read();
        if (reviews is not null)
        {
            var (pending, people, isPreview) = await reviews.ListTodayAsync(5, cancellationToken);
            Digest = isPreview ? Digest with { Posts = pending } : new TodayDigest(pending, people, null, false);
        }
    }
}
