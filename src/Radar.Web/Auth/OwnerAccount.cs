using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Radar.Web.Auth;

public sealed class OwnerAccount
{
    public const string StartupClaim = "radar:startup";

    private static readonly PasswordHasher<string> PasswordHasher =
        new(Options.Create(new PasswordHasherOptions { IterationCount = 250_000 }));
    private readonly string login;
    private readonly string passwordHash;

    public OwnerAccount(string contentRoot)
    {
        (login, passwordHash) = OwnerCredentials.Read(contentRoot);

        // Catch common configuration mistakes before the first login (Identity V3).
        Span<byte> hash = stackalloc byte[61];
        if (!Convert.TryFromBase64String(passwordHash, hash, out var length) || length != hash.Length || hash[0] != 1)
        {
            throw new InvalidOperationException("Generate AUTH__PASSWORD_HASH with --hash-password.");
        }
    }

    public static string HashPassword(string password) => PasswordHasher.HashPassword("owner", password);

    public string StartupId { get; } = Guid.NewGuid().ToString("N");

    public bool Verify(string? submittedLogin, string? submittedPassword)
    {
        var passwordMatches = PasswordHasher.VerifyHashedPassword("owner", passwordHash, submittedPassword ?? "")
            != PasswordVerificationResult.Failed;
        return passwordMatches && !string.IsNullOrWhiteSpace(submittedPassword)
            && string.Equals(login, submittedLogin, StringComparison.Ordinal);
    }

    public ClaimsPrincipal CreatePrincipal() => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, "owner"), new Claim(StartupClaim, StartupId)],
        CookieAuthenticationDefaults.AuthenticationScheme));
}
