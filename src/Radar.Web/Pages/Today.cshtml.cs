using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;

namespace Radar.Web.Pages;

public sealed class TodayModel(ITodayDigestReader reader, TimeProvider clock) : PageModel
{
    private static readonly TimeZoneInfo DisplayTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tbilisi");

    public DateTimeOffset DisplayDate => ToLocal(clock.GetUtcNow());

    public TodayDigest Digest { get; private set; } = new([], [], null, true);

    public void OnGet() => Digest = reader.Read();

    public static DateTimeOffset ToLocal(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, DisplayTimeZone);
}
