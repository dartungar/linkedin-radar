using System.Text.RegularExpressions;

namespace Radar.Core.Discovery;

public enum LinkKind { Post, Profile }

public static class LinkedInLinks
{
    private static readonly Regex DirectPost = new(
        @"^/(?:posts/[^/]+-(?<type>activity|share|ugcPost)-(?<id>[0-9]+)(?:-[^/]+)?|feed/update/urn:li:(?<type>activity|share|ugcPost):(?<id>[0-9]+))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static string? GetProfileUrl(string? url)
    {
        if (GetIdentity(url, LinkKind.Profile) is not { } path)
        {
            return null;
        }

        var identifier = path["/in/".Length..];
        if (identifier is "." or ".." || identifier.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
        {
            return null;
        }

        var canonical = $"https://www.linkedin.com/in/{Uri.EscapeDataString(identifier)}/";
        return canonical.Length <= 500 ? canonical : null;
    }

    public static string? GetIdentity(string? url, LinkKind kind)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort || uri.UserInfo.Length != 0
            || !(uri.IdnHost == "linkedin.com" || uri.IdnHost.EndsWith(".linkedin.com", StringComparison.Ordinal)))
        {
            return null;
        }

        string path = Uri.UnescapeDataString(uri.AbsolutePath.TrimEnd('/'));
        if (kind == LinkKind.Profile)
        {
            return path.StartsWith("/in/", StringComparison.Ordinal) && path.Length > 4
                && !path.AsSpan(4).Contains('/') ? path : null;
        }

        var post = DirectPost.Match(path);
        return post.Success ? $"{post.Groups["type"].Value}:{post.Groups["id"].Value}" : null;
    }
}
