using Microsoft.EntityFrameworkCore;
using Radar.Core;
using Radar.Core.Discovery;

namespace Radar.Infrastructure.Storage;

public sealed class PostgresPersonReviewStore(RadarDbContext database, TimeProvider clock) : IPersonReviewStore
{
    private static readonly StringComparer Profiles = StringComparer.OrdinalIgnoreCase;
    private readonly PostgresRadarSettingsStore settings = new(database);

    public async Task<PersonReviewResult> ChangeAsync(string profileUrl, PersonReviewAction action, CancellationToken cancellationToken)
    {
        if (LinkedInLinks.GetProfileUrl(profileUrl) is not { } url)
        {
            return PersonReviewResult.UnknownProfile;
        }

        await using var transaction = database.Database.CurrentTransaction is null
            ? await database.Database.BeginTransactionAsync(cancellationToken) : null;
        var preferences = await settings.ReadForUpdateAsync(cancellationToken);
        var key = url.ToLowerInvariant();
        var review = await database.PersonReviews.SingleOrDefaultAsync(row => row.ProfileUrl == key, cancellationToken);
        var following = preferences.Watchlist.Contains(url, Profiles);
        if (!following && review is null &&
            !await database.Posts.AnyAsync(post => post.OriginalUrl != null && post.AuthorProfileUrl != null
                && post.AuthorProfileUrl.ToLower() == key, cancellationToken) &&
            !await database.Commenters.AnyAsync(comment => comment.ProfileUrl.ToLower() == key, cancellationToken))
        {
            return PersonReviewResult.UnknownProfile;
        }

        if (action is PersonReviewAction.Follow or PersonReviewAction.Unfollow)
        {
            if (following == (action == PersonReviewAction.Follow))
            {
                return PersonReviewResult.Unchanged;
            }
            if (!following && preferences.Watchlist.Length >= RadarSettings.MaximumWatchlistSize)
            {
                return PersonReviewResult.WatchlistFull;
            }

            string[] watchlist = following
                ? preferences.Watchlist.Where(item => !Profiles.Equals(item, url)).ToArray()
                : [.. preferences.Watchlist, url];
            await settings.SaveAsync(preferences with { Watchlist = watchlist }, cancellationToken);
        }
        else
        {
            var row = review ?? new StoredPersonReview { ProfileUrl = key };
            switch (action)
            {
                case PersonReviewAction.Mute when row.MutedAt is null:
                    row.MutedAt = clock.GetUtcNow();
                    break;
                case PersonReviewAction.Unmute when row.MutedAt is not null:
                    row.MutedAt = null;
                    break;
                case PersonReviewAction.MarkContacted when row.ContactedAt is null:
                    row.ContactedAt = clock.GetUtcNow();
                    break;
                case PersonReviewAction.UndoContacted when row.ContactedAt is not null:
                    row.ContactedAt = null;
                    break;
                default:
                    return PersonReviewResult.Unchanged;
            }

            if (review is null)
            {
                database.PersonReviews.Add(row);
            }
            else if (row.MutedAt is null && row.ContactedAt is null)
            {
                database.PersonReviews.Remove(row);
            }
            await database.SaveChangesAsync(cancellationToken);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return PersonReviewResult.Changed;
    }

    internal Task<IReadOnlyList<DigestPerson>> ListTodayAsync(DateTimeOffset now, string[] watchlist, string[] countries, CancellationToken ct) =>
        ReadPeopleAsync(now, watchlist, countries, 3, 0, null, null, onlyUnreviewed: true, ct);

    public async Task<(IReadOnlyList<DigestPerson> People, bool IsPreview)> ListPeopleAsync(
        int limit, PersonDiscoveryPath? path, CancellationToken cancellationToken,
        PersonReviewStatus? status = null, int offset = 0)
    {
        if (status is null && await database.IsPreviewAsync(cancellationToken))
        {
            return ([], true);
        }

        var preferences = await settings.ReadAsync(cancellationToken);
        var countries = ProfileLocations.Expand(preferences.ExcludedProfileLocations);
        var people = await ReadPeopleAsync(clock.GetUtcNow(), preferences.Watchlist, countries, limit, offset, path, status,
            onlyUnreviewed: false, cancellationToken);
        return (people, false);
    }

    private async Task<IReadOnlyList<DigestPerson>> ReadPeopleAsync(DateTimeOffset now, string[] watchlist, string[] countries,
        int limit, int offset, PersonDiscoveryPath? path, PersonReviewStatus? status, bool onlyUnreviewed, CancellationToken ct)
    {
        var following = watchlist.ToHashSet(Profiles);
        var reviews = await database.PersonReviews.AsNoTracking().ToDictionaryAsync(row => row.ProfileUrl, Profiles, ct);
        var history = status switch
        {
            PersonReviewStatus.Following => following,
            PersonReviewStatus.Muted => reviews.Values.Where(row => row.MutedAt != null).Select(row => row.ProfileUrl),
            PersonReviewStatus.Contacted => reviews.Values.Where(row => row.ContactedAt != null).Select(row => row.ProfileUrl),
            _ => null
        };

        // Current recommendations use recent discussions. A status view can also show older evidence.
        var discussions = history is null ? database.RecentDiscussions(now, countries)
            : database.Posts.Where(post => post.OriginalUrl != null && post.PublishedAt != null);
        var posts = discussions.Where(post => post.AuthorProfileUrl != null && post.Author != "Unknown author" && post.Author != "");
        var comments = database.Commenters.AsQueryable();
        if (history is not null)
        {
            var keys = history.Select(url => url.ToLowerInvariant()).ToArray();
            posts = posts.Where(post => keys.Contains(post.AuthorProfileUrl!.ToLower()));
            comments = comments.Where(comment => keys.Contains(comment.ProfileUrl.ToLower()));
        }
        else if (countries.Length > 0)
        {
            var excluded = database.ExcludedProfiles(countries);
            comments = comments.Where(comment => !excluded.Contains(comment.ProfileUrl.ToLower()));
        }

        var authors = await posts.Select(post => new PersonSighting(post.AuthorProfileUrl!, post.Author,
                post.AuthorHeadline ?? "", post.PublishedAt!.Value, post.Topic, post.OriginalUrl!, PersonDiscoveryPath.Author, false))
            .ToListAsync(ct);
        var commenters = await comments.Join(discussions, comment => comment.PostId, post => post.Id,
                (comment, post) => new PersonSighting(comment.ProfileUrl, comment.Name, comment.Headline, comment.CreatedAt,
                    comment.Topic, comment.CommentUrl ?? post.OriginalUrl!, PersonDiscoveryPath.Commenter, comment.CommentUrl != null))
            .ToListAsync(ct);

        var evidence = authors.Concat(commenters)
            .OrderByDescending(sighting => sighting.At)
            .ThenBy(sighting => sighting.Url, StringComparer.Ordinal)
            .ToLookup(sighting => sighting.ProfileUrl, Profiles);

        // Settings can contain profiles that have never appeared in a discussion.
        var urls = history ?? evidence.Select(group => group.Key);
        return urls.Where(url => !onlyUnreviewed || (!following.Contains(url) && !reviews.ContainsKey(url)))
            .Where(url => path is null || evidence[url].Any(item => item.Path == path))
            .OrderByDescending(url => evidence[url].Any(item => item.Topic != BackendTopics.Frontend))
            .ThenByDescending(url => evidence[url].Select(item => item.Path).Distinct().Count())
            .ThenByDescending(url => evidence[url].FirstOrDefault()?.At)
            .ThenBy(url => url, Profiles)
            .Skip(offset).Take(limit)
            .Select(url =>
            {
                var sightings = evidence[url];
                var first = sightings.FirstOrDefault();
                var review = reviews.GetValueOrDefault(url);
                return new DigestPerson(first?.Name ?? url, sightings.Select(item => item.Role).FirstOrDefault(role => role.Length != 0) ?? "",
                    first?.ProfileUrl ?? url, sightings.DistinctBy(item => item.Path).Select(item => item.ToEvidence()).ToArray(),
                    following.Contains(url), review?.MutedAt != null, review?.ContactedAt != null);
            }).ToArray();
    }

    private sealed record PersonSighting(string ProfileUrl, string Name, string Role, DateTimeOffset At,
        string Topic, string Url, PersonDiscoveryPath Path, bool OpensComment)
    {
        public PersonEvidence ToEvidence() => new(Path, Path == PersonDiscoveryPath.Author
            ? $"Posted about {Topic}." : $"Comment mentions {Topic}.", Url, OpensComment);
    }
}
