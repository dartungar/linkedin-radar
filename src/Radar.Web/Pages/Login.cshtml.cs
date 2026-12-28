using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Radar.Web.Auth;

namespace Radar.Web.Pages;

[AllowAnonymous]
[EnableRateLimiting(LoginThrottle.Policy)]
public sealed class LoginModel(OwnerAccount owner) : PageModel
{
    [BindProperty]
    public string? Login { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public IActionResult OnGet() => User.Identity?.IsAuthenticated == true ? RedirectAfterLogin() : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!owner.Verify(Login, Password))
        {
            ModelState.AddModelError(string.Empty, "The sign-in details didn’t match. Try again.");
            return Page();
        }

        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, owner.CreatePrincipal());
        return RedirectAfterLogin();
    }

    private IActionResult RedirectAfterLogin() => Url.IsLocalUrl(ReturnUrl)
        ? LocalRedirect(ReturnUrl!)
        : RedirectToPage("/Today");
}
