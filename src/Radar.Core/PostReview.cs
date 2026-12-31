namespace Radar.Core;

public enum PostReviewState
{
    Pending,
    Saved,
    Dismissed
}

public interface IPostReviewStore
{
    Task<TodayDigest> ListTodayAsync(
        int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<DigestPost>> ListAsync(PostReviewState state, int limit, CancellationToken cancellationToken, int offset = 0);

    Task<bool> TryChangeAsync(
        string postId, PostReviewState from, PostReviewState to, CancellationToken cancellationToken);
}
