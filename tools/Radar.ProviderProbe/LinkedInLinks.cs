using System.Text.RegularExpressions;

namespace Radar.ProviderProbe;

internal enum LinkKind { Post, Profile }

internal static class LinkedInLinks
{
    private static readonly Regex DirectPost = new(
        @"^/(?:posts/[^/]+-(?<type>activity|share|ugcPost)-(?<id>[0-9]+)(?:-[^/]+)?|feed/update/urn:li:(?<type>activity|share|ugcPost):(?<id>[0-9]+))$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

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
