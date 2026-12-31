using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;

namespace Radar.Web.Pages;

public sealed record PeopleList(IReadOnlyList<DigestPerson> Items, bool FromToday = false,
    PersonDiscoveryPath? Path = null, PersonReviewStatus? Status = null, int Offset = 0);

public sealed class PeopleModel(ITodayDigestReader reader, IPersonReviewStore? reviews = null) : PageModel
{
    public const int PageSize = 50;

    [BindProperty(SupportsGet = true)]
    public PersonDiscoveryPath? Path { get; set; }

    [BindProperty(SupportsGet = true)]
    public PersonReviewStatus? Status { get; set; }

    [BindProperty(SupportsGet = true)]
    public int Offset { get; set; }

    public PeopleList List { get; private set; } = new([]);
    public bool HasMore { get; private set; }
    public bool CanReview => reviews is not null;
    public bool IsPreview { get; private set; } = true;

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || Offset < 0 || Offset > int.MaxValue - PageSize)
        {
            return BadRequest();
        }

        IReadOnlyList<DigestPerson> people = [];
        if (reviews is not null)
        {
            (people, IsPreview) = await reviews.ListPeopleAsync(PageSize + 1, Path, cancellationToken, Status, Offset);
        }

        if (IsPreview)
        {
            people = reader.Read().People.Where(person =>
                Path is null || person.Evidence.Any(evidence => evidence.Path == Path)).ToArray();
        }
        if (Offset > 0 && people.Count == 0)
        {
            return RedirectToPage(new { path = Path, status = Status });
        }

        HasMore = people.Count > PageSize;
        List = new PeopleList(people.Take(PageSize).ToArray(), Path: Path, Status: Status, Offset: Offset);
        return Page();
    }

    public async Task<IActionResult> OnPostReviewAsync(string? profileUrl, PersonReviewAction? decision,
        bool fromToday, CancellationToken cancellationToken)
    {
        if (reviews is null)
        {
            return NotFound();
        }
        if (!ModelState.IsValid || profileUrl is not { Length: > 0 and <= 500 } || decision is null
            || Offset < 0 || Offset > int.MaxValue - PageSize)
        {
            return BadRequest();
        }

        var result = await reviews.ChangeAsync(profileUrl, decision.Value, cancellationToken);
        if (result == PersonReviewResult.UnknownProfile)
        {
            return BadRequest();
        }

        TempData["PersonMessage"] = result switch
        {
            PersonReviewResult.WatchlistFull => $"Your watchlist is full. Unfollow a profile to stay within the limit of {RadarSettings.MaximumWatchlistSize}.",
            PersonReviewResult.Unchanged => "This decision was already applied.",
            _ => decision switch
            {
                PersonReviewAction.Follow => "Following in Radar.",
                PersonReviewAction.Unfollow => "Removed from your watchlist.",
                PersonReviewAction.Mute => "Profile muted in People to review.",
                PersonReviewAction.Unmute => "Profile unmuted.",
                PersonReviewAction.MarkContacted => "Marked as contacted.",
                _ => "Contacted status cleared."
            }
        };
        if (result == PersonReviewResult.Changed)
        {
            var undo = decision switch
            {
                PersonReviewAction.Follow => PersonReviewAction.Unfollow,
                PersonReviewAction.Mute => PersonReviewAction.Unmute,
                PersonReviewAction.MarkContacted => PersonReviewAction.UndoContacted,
                _ => (PersonReviewAction?)null
            };
            if (undo is not null)
            {
                TempData["PersonUndo"] = undo.ToString();
                TempData["PersonUrl"] = profileUrl;
            }
        }

        return fromToday ? RedirectToPage("/Today", null, null, "person-feedback")
            : RedirectToPage(new { path = Path, status = Status, offset = Offset });
    }
}
