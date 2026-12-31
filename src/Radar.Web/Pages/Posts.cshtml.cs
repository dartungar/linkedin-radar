using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;

namespace Radar.Web.Pages;

public sealed record PostCard(DigestPost Post, bool CanReview, PostReviewState State = PostReviewState.Pending, int Offset = 0);

public sealed class PostsModel(IPostReviewStore? reviews = null) : PageModel
{
    private const int PageSize = 25;

    [BindProperty(SupportsGet = true)]
    public PostReviewState State { get; set; } = PostReviewState.Saved;

    [BindProperty(SupportsGet = true)]
    public int Offset { get; set; }

    public int PreviousOffset => Math.Max(0, Offset - PageSize);
    public int NextOffset => Offset + PageSize;
    public bool CanReview => reviews is not null;
    public bool HasMore { get; private set; }
    public IReadOnlyList<DigestPost> Posts { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (reviews is null)
        {
            return Page();
        }

        if (!ModelState.IsValid || Offset < 0 || Offset > int.MaxValue - PageSize || State is not (PostReviewState.Saved or PostReviewState.Dismissed))
        {
            return BadRequest();
        }

        var page = await reviews.ListAsync(State, PageSize + 1, cancellationToken, Offset);
        HasMore = page.Count > PageSize;
        Posts = page.Take(PageSize).ToArray();
        if (Offset > 0 && Posts.Count == 0)
        {
            return RedirectToPage(new { state = State });
        }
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
                _ when fromToday => "Review undone.",
                _ => "Review cleared. Recent posts can appear in Today again."
            };

            if (to != PostReviewState.Pending)
            {
                TempData["ReviewedPostId"] = postId;
                TempData["ReviewedState"] = to.ToString();
            }
        }
        else
        {
            TempData["PostReviewMessage"] = "This post is no longer in the expected review state.";
        }

        return fromToday ? RedirectToPage("/Today") : RedirectToPage("/Posts", new { state = State, offset = Offset });
    }
}
