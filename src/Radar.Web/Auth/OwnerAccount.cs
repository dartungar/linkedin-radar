using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Radar.Web.Auth;

public sealed class OwnerAccount
{
    public const string StartupClaim = "radar:startup";

    private readonly PasswordHasher<string> passwordHasher = new();
    private readonly string login;
    private readonly string passwordHash;

    public OwnerAccount()
    {
        login = ReadRequired("AUTH__LOGIN");
        passwordHash = passwordHasher.HashPassword(login, ReadRequired("AUTH__PASSWORD"));
    }

    public string StartupId { get; } = Guid.NewGuid().ToString("N");

    public bool Verify(string? submittedLogin, string? submittedPassword)
    {
        var passwordMatches = passwordHasher.VerifyHashedPassword(login, passwordHash, submittedPassword ?? "")
            != PasswordVerificationResult.Failed;
        return passwordMatches && string.Equals(login, submittedLogin, StringComparison.Ordinal);
    }

    public ClaimsPrincipal CreatePrincipal() => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, "owner"), new Claim(StartupClaim, StartupId)],
        CookieAuthenticationDefaults.AuthenticationScheme));

    private static string ReadRequired(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"Set {name} before starting Radar.")
            : value;
    }
}
