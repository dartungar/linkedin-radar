using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;

namespace Radar.Web.Pages;

public sealed class TodayModel(ITodayDigestReader reader, TimeProvider clock, IPostReviewStore? reviews = null) : PageModel
{
    private static readonly TimeZoneInfo DisplayTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tbilisi");

    public DateTimeOffset DisplayDate => ToLocal(clock.GetUtcNow());

    public TodayDigest Digest { get; private set; } = new([], [], null, true);

    public bool CanReview => reviews is not null;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Digest = reader.Read();
        if (reviews is not null)
        {
            var (pending, people, isPreview) = await reviews.ListTodayAsync(5, cancellationToken);
            Digest = isPreview ? Digest with { Posts = pending } : new TodayDigest(pending, people, null, false);
        }
    }

    public static DateTimeOffset ToLocal(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, DisplayTimeZone);
}
