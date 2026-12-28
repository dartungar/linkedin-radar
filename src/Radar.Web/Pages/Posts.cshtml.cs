using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;

namespace Radar.Web.Pages;

public sealed class PostsModel(IPostReviewStore? reviews = null) : PageModel
{
    private const int PageSize = 25;

    [BindProperty(SupportsGet = true)]
    public PostReviewState State { get; set; } = PostReviewState.Saved;

    public IReadOnlyList<DigestPost> Posts { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (reviews is null)
        {
            return RedirectToPage("/Today");
        }

        if (!ModelState.IsValid || State is not (PostReviewState.Saved or PostReviewState.Dismissed))
        {
            return BadRequest();
        }

        Posts = await reviews.ListAsync(State, PageSize, cancellationToken);
        return Page();
    }

    public Task<IActionResult> OnPostSaveAsync(string? postId, bool fromToday, CancellationToken cancellationToken) =>
        ReviewAsync(postId, PostReviewState.Pending, PostReviewState.Saved, fromToday, cancellationToken);

    public Task<IActionResult> OnPostDismissAsync(string? postId, bool fromToday, CancellationToken cancellationToken) =>
        ReviewAsync(postId, PostReviewState.Pending, PostReviewState.Dismissed, fromToday, cancellationToken);

    public Task<IActionResult> OnPostRestoreAsync(string? postId, bool fromToday, CancellationToken cancellationToken) =>
        State is PostReviewState.Saved or PostReviewState.Dismissed
            ? ReviewAsync(postId, State, PostReviewState.Pending, fromToday, cancellationToken)
            : Task.FromResult<IActionResult>(BadRequest());

    private async Task<IActionResult> ReviewAsync(
        string? postId, PostReviewState from, PostReviewState to, bool fromToday, CancellationToken cancellationToken)
    {
        if (reviews is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(postId) || postId.Length > 128)
        {
            return BadRequest();
        }

        var updated = await reviews.TryChangeAsync(postId, from, to, cancellationToken);
        if (updated)
        {
            TempData["PostReviewMessage"] = to switch
            {
                PostReviewState.Saved => "Post saved.",
                PostReviewState.Dismissed => "Post dismissed.",
                _ => "Post returned to Today."
            };

            if (to == PostReviewState.Dismissed)
            {
                TempData["DismissedPostId"] = postId;
            }
        }
        else
        {
            TempData["PostReviewMessage"] = "This post is no longer in the expected review state.";
        }

        return fromToday ? RedirectToPage("/Today") : RedirectToPage("/Posts", new { state = State });
    }
}
