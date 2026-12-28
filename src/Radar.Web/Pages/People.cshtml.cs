using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Radar.Core;

namespace Radar.Web.Pages;

public sealed class PeopleModel(ITodayDigestReader reader, IPostReviewStore? reviews = null) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public PersonDiscoveryPath? Path { get; set; }

    public IReadOnlyList<DigestPerson> People { get; private set; } = [];

    public bool IsPreview { get; private set; } = true;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        if (reviews is not null)
        {
            (People, IsPreview) = await reviews.ListPeopleAsync(50, Path, cancellationToken);
        }

        if (IsPreview)
        {
            People = reader.Read().People.Where(person =>
                Path is null || person.Evidence.Any(evidence => evidence.Path == Path)).ToArray();
        }
    }
}
