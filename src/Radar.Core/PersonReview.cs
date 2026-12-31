namespace Radar.Core;

public enum PersonReviewStatus { Following, Muted, Contacted }

public enum PersonReviewAction { Follow, Unfollow, Mute, Unmute, MarkContacted, UndoContacted }

public enum PersonReviewResult { Changed, Unchanged, WatchlistFull, UnknownProfile }

public interface IPersonReviewStore
{
    Task<(IReadOnlyList<DigestPerson> People, bool IsPreview)> ListPeopleAsync(
        int limit, PersonDiscoveryPath? path, CancellationToken cancellationToken,
        PersonReviewStatus? status = null, int offset = 0);

    Task<PersonReviewResult> ChangeAsync(string profileUrl, PersonReviewAction action, CancellationToken cancellationToken);
}
