using Microsoft.EntityFrameworkCore;
using Npgsql;
using NUnit.Framework;
using Radar.Core;
using Radar.Core.Discovery;
using Radar.Infrastructure.Discovery;
using Radar.Infrastructure.Storage;

namespace Radar.Tests;

public sealed class PostgresTests
{
    private readonly string schema = $"radar_test_{Guid.NewGuid():N}";
    private RadarDbContext database = null!;
    private readonly Clock clock = new();

    [OneTimeSetUp]
    public async Task CreateSchema()
    {
        var connection = Environment.GetEnvironmentVariable("RADAR_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connection))
        {
            Assert.Ignore("Set RADAR_TEST_DATABASE to run PostgreSQL tests.");
        }

        var options = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema };
        database = new RadarDbContext(new DbContextOptionsBuilder<RadarDbContext>().UseNpgsql(options.ConnectionString).Options);
        var create = $"CREATE SCHEMA {new NpgsqlCommandBuilder().QuoteIdentifier(schema)}";
        await database.Database.ExecuteSqlRawAsync(create);
        await database.Database.MigrateAsync();
    }

    [OneTimeTearDown]
    public async Task DropSchema()
    {
        if (database is not null)
        {
            var drop = $"DROP SCHEMA {new NpgsqlCommandBuilder().QuoteIdentifier(schema)} CASCADE";
            await database.Database.ExecuteSqlRawAsync(drop);
            await database.DisposeAsync();
        }
    }

    [Test]
    public async Task ReviewHistorySurvivesRefreshAndRemainsPageableAfterPostsLeaveToday()
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        var store = new PostgresPostReviewStore(database, clock);
        var posts = Enumerable.Range(1, 27).Select(i => new DigestPost($"linkedin:activity:{i}", "SQL Server",
            "Discussion", "Ada", clock.Now, "", "", "", $"https://www.linkedin.com/feed/update/urn:li:activity:{i}/",
            AuthorProfileUrl: "https://www.linkedin.com/in/ada/", AuthorHeadline: "Developer")).ToArray();
        await PostImport.ImportAsync(database, posts);
        foreach (var post in posts)
        {
            var state = post == posts[0] ? PostReviewState.Dismissed : PostReviewState.Saved;
            Assert.That(await store.TryChangeAsync(post.Id, PostReviewState.Pending, state, default), Is.True);
        }

        clock.Now = clock.Now.AddDays(3);
        await PostImport.ImportAsync(database, posts.Select(post =>
            post with { Author = "Bob", AuthorProfileUrl = null, AuthorHeadline = null }).ToArray());
        Assert.That((await new PostgresPersonReviewStore(database, clock).ListPeopleAsync(10, null, default)).People, Is.Empty);
        Assert.That(await PostImport.DismissedAsync(database, posts.Select(post => post.Id).ToArray(), default),
            Is.EquivalentTo(new[] { posts[0].Id }));

        clock.Now = clock.Now.AddDays(7);
        var today = await store.ListTodayAsync(5, default);
        Assert.That(today.IsPreview, Is.False);
        Assert.That(today.Posts, Is.Empty);
        var first = await store.ListAsync(PostReviewState.Saved, 25, default);
        var second = await store.ListAsync(PostReviewState.Saved, 25, default, 25);
        Assert.That(first.Concat(second).Select(post => post.Id), Is.EquivalentTo(posts.Skip(1).Select(post => post.Id)));
    }

    [Test]
    public async Task ReviewedProfilesLeaveTodayBeforeRankingAndRemainManageableAfterExpiry()
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        var people = new PostgresPersonReviewStore(database, clock);
        var digest = new PostgresPostReviewStore(database, clock);
        var settings = new PostgresRadarSettingsStore(database);
        const string ada = "https://www.linkedin.com/in/ada/";
        const string otherAda = "https://www.linkedin.com/in/other-ada/";
        const string commenter = "https://www.linkedin.com/in/commenter/";
        var posts = new[] { ada, otherAda, "https://www.linkedin.com/in/bob/", "https://www.linkedin.com/in/kim/",
                "https://www.linkedin.com/in/lee/" }
            .Select((url, i) => new DigestPost($"linkedin:activity:{i}", "SQL Server", "Discussion",
                i < 2 ? "Ada" : $"Author {i}", clock.Now.AddMinutes(-i - 1), "", "", "",
                $"https://www.linkedin.com/feed/update/urn:li:activity:{i}/", AuthorProfileUrl: url)).ToArray();
        await PostImport.ImportAsync(database, posts);
        var comments = new HarvestCommentMatch[]
        {
            new(posts[1].Id, "100", "https://www.linkedin.com/in/Ada/", "Ada", "Developer", "SQL Server", clock.Now, null),
            new(posts[1].Id, "101", commenter, "Lin", "Engineer", "SQL Server", clock.Now, null)
        };
        await CommentImport.ImportAsync(database, comments, clock.Now);
        var recent = (await people.ListPeopleAsync(10, null, default)).People;
        Assert.That(recent.Count(person => person.Name == "Ada"), Is.EqualTo(2));
        Assert.That(recent.First().Evidence.Select(e => e.Path),
            Is.EquivalentTo(new[] { PersonDiscoveryPath.Author, PersonDiscoveryPath.Commenter }));

        Assert.That(await people.ChangeAsync("https://uk.linkedin.com/in/ada/?ref=test", PersonReviewAction.Follow, default),
            Is.EqualTo(PersonReviewResult.Changed));
        Assert.That((await settings.ReadAsync()).Watchlist, Is.EqualTo(new[] { ada }));
        Assert.That(await people.ChangeAsync(ada, PersonReviewAction.Follow, default), Is.EqualTo(PersonReviewResult.Unchanged));
        await people.ChangeAsync(otherAda, PersonReviewAction.Mute, default);
        await people.ChangeAsync(commenter, PersonReviewAction.MarkContacted, default);
        await people.ChangeAsync(ada, PersonReviewAction.MarkContacted, default);
        await PostImport.ImportAsync(database, posts);
        await CommentImport.ImportAsync(database, comments, clock.Now);
        database.ChangeTracker.Clear();

        var today = await digest.ListTodayAsync(5, default);
        Assert.That(today.People.Select(person => person.ProfileUrl), Is.EqualTo(posts.Skip(2).Select(post => post.AuthorProfileUrl)));
        var followed = (await people.ListPeopleAsync(10, PersonDiscoveryPath.Commenter, default, PersonReviewStatus.Following)).People.Single();
        Assert.That(followed.Following && followed.Contacted && !followed.Muted, Is.True);
        Assert.That(followed.Evidence.Count, Is.EqualTo(2));
        Assert.That((await people.ListPeopleAsync(10, PersonDiscoveryPath.Commenter, default, PersonReviewStatus.Muted)).People, Is.Empty);
        await people.ChangeAsync(ada, PersonReviewAction.UndoContacted, default);
        Assert.That((await digest.ListTodayAsync(5, default)).People.Any(person => person.Name == "Ada"), Is.False);
        await people.ChangeAsync(ada, PersonReviewAction.Unfollow, default);
        Assert.That((await settings.ReadAsync()).Watchlist, Is.Empty);
        Assert.That((await digest.ListTodayAsync(5, default)).People.First().Name, Is.EqualTo("Ada"));

        Assert.That(await settings.TrySaveAsync(new RadarSettings { Watchlist = [ada] }, []), Is.True);
        Assert.That((await digest.ListTodayAsync(5, default)).People.Any(person => person.Name == "Ada"), Is.False);
        clock.Now = clock.Now.AddDays(8);
        Assert.That((await people.ListPeopleAsync(10, null, default)).People, Is.Empty);
        Assert.That((await people.ListPeopleAsync(10, null, default, PersonReviewStatus.Following)).People.Single().Name, Is.EqualTo("Ada"));
        Assert.That((await people.ListPeopleAsync(10, null, default, PersonReviewStatus.Muted)).People.Single().ProfileUrl, Is.EqualTo(otherAda));
        Assert.That((await people.ListPeopleAsync(10, null, default, PersonReviewStatus.Contacted)).People.Single().ProfileUrl, Is.EqualTo(commenter));
        await people.ChangeAsync(otherAda, PersonReviewAction.Unmute, default);
        await people.ChangeAsync(commenter, PersonReviewAction.UndoContacted, default);
        Assert.That((await people.ListPeopleAsync(10, null, default, PersonReviewStatus.Muted)).People, Is.Empty);
        Assert.That((await people.ListPeopleAsync(10, null, default, PersonReviewStatus.Contacted)).People, Is.Empty);
    }

    [Test]
    public async Task LocationFiltersApplyAcrossDiscoveryPathsBeforeRankingAndPreserveHistory()
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        var people = new PostgresPersonReviewStore(database, clock);
        var digest = new PostgresPostReviewStore(database, clock);
        var settings = new PostgresRadarSettingsStore(database);
        var preferences = new RadarSettings { ExcludedProfileLocations = ["IN", "PK", "Africa", "Arab League"] };
        var codes = ProfileLocations.Expand(preferences.ExcludedProfileLocations);
        const string author = "https://www.linkedin.com/in/author/";
        const string commenter = "https://www.linkedin.com/in/commenter/";
        const string unknown = "https://www.linkedin.com/in/unknown/";
        var posts = new[] { author, commenter, unknown }.Select((url, i) =>
            new DigestPost($"p{i}", "PostgreSQL", "Discussion", $"Person {i}", clock.Now.AddMinutes(-i), "", "", "",
                $"https://www.linkedin.com/feed/update/urn:li:activity:{i}/", AuthorProfileUrl: url,
                AuthorCountryCode: i == 0 ? "IN" : null)).ToArray();
        await PostImport.ImportAsync(database, posts);
        await CommentImport.ImportAsync(database, [
            new("p2", "10", "https://www.linkedin.com/in/Commenter/", "Person 1", "", "PostgreSQL", clock.Now, null, "NG"),
            new("p2", "11", "https://www.linkedin.com/in/extra/", "Extra", "", "PostgreSQL", clock.Now, null, "AE"),
            new("p2", "12", author, "Person 0", "", "PostgreSQL", clock.Now, null)
        ], clock.Now);
        Assert.That((await digest.ListTodayAsync(5, default)).Posts, Has.Count.EqualTo(3));
        Assert.That(await settings.TrySaveAsync(preferences, []), Is.True);
        var today = await digest.ListTodayAsync(1, default);
        Assert.That(today.Posts.Single().Id, Is.EqualTo("p2"));
        Assert.That(today.People.Single().ProfileUrl, Is.EqualTo(unknown));
        Assert.That((await people.ListPeopleAsync(1, null, default)).People.Single().ProfileUrl, Is.EqualTo(unknown));
        Assert.That((await people.ListPeopleAsync(5, PersonDiscoveryPath.Commenter, default)).People, Is.Empty);
        Assert.That((await CommentImport.ReadDiscussionsAsync(database, clock.Now, codes)).Single().Id, Is.EqualTo("p2"));
        Assert.That(await PostImport.ExcludedByLocationAsync(database, posts, codes, default), Is.EquivalentTo(new[] { "p0", "p1" }));

        await digest.TryChangeAsync("p0", PostReviewState.Pending, PostReviewState.Saved, default);
        await people.ChangeAsync(author, PersonReviewAction.Follow, default);
        Assert.That((await digest.ListAsync(PostReviewState.Saved, 5, default)).Single().Id, Is.EqualTo("p0"));
        Assert.That((await people.ListPeopleAsync(5, null, default, PersonReviewStatus.Following)).People.Single().ProfileUrl,
            Is.EqualTo(author));

        var moved = posts[1] with { AuthorCountryCode = "DE" };
        Assert.That(await PostImport.ExcludedByLocationAsync(database, [moved], codes, default), Is.Empty);
        await PostImport.ImportAsync(database, [moved]);
        Assert.That((await digest.ListTodayAsync(5, default)).Posts, Has.Count.EqualTo(2));
        Assert.That(await settings.TrySaveAsync(new RadarSettings(), []), Is.True);
        Assert.That((await people.ListPeopleAsync(5, null, default)).People, Has.Count.EqualTo(4));
    }

    [Test]
    public async Task WatchlistEditsSupportProfilesWithoutEvidenceAndRespectTheSettingsLimit()
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        var people = new PostgresPersonReviewStore(database, clock);
        var settings = new PostgresRadarSettingsStore(database);
        var urls = Enumerable.Range(1, RadarSettings.MaximumWatchlistSize)
            .Select(i => $"https://www.linkedin.com/in/person-{i}/").ToArray();
        var original = new RadarSettings { Watchlist = urls, ApifyLimitCents = 17 };
        Assert.That(await settings.TrySaveAsync(original, []), Is.True);
        var page = await people.ListPeopleAsync(10, null, default, PersonReviewStatus.Following, 10);
        Assert.That(page.IsPreview, Is.False);
        Assert.That(page.People, Has.Count.EqualTo(10));
        Assert.That(page.People.All(person => person.Following && person.Evidence.Count == 0), Is.True);
        const string candidate = "https://www.linkedin.com/in/new/";
        Assert.That(await people.ChangeAsync(candidate, PersonReviewAction.Follow, default), Is.EqualTo(PersonReviewResult.UnknownProfile));
        Assert.That(await people.ChangeAsync("https://example.org/in/new/", PersonReviewAction.Mute, default),
            Is.EqualTo(PersonReviewResult.UnknownProfile));
        await PostImport.ImportAsync(database, [new DigestPost("linkedin:activity:1", "SQL", "Post", "New", clock.Now,
            "", "", "", "https://www.linkedin.com/feed/update/urn:li:activity:1/", AuthorProfileUrl: candidate)]);
        Assert.That(await people.ChangeAsync(candidate, PersonReviewAction.Follow, default), Is.EqualTo(PersonReviewResult.WatchlistFull));
        await people.ChangeAsync(urls[0], PersonReviewAction.Unfollow, default);
        Assert.That(await people.ChangeAsync(candidate, PersonReviewAction.Follow, default), Is.EqualTo(PersonReviewResult.Changed));
        var updated = await settings.ReadAsync();
        Assert.That(updated.Watchlist, Is.EquivalentTo(urls.Skip(1).Append(candidate)));
        Assert.That(updated.ApifyLimitCents, Is.EqualTo(17));
        Assert.That(await settings.TrySaveAsync(original with { ApifyLimitCents = 4 }, urls), Is.True);
        Assert.That(await settings.TrySaveAsync(original with { Watchlist = [] }, urls), Is.False);
        var afterStaleEdit = await settings.ReadAsync();
        Assert.That(afterStaleEdit.Watchlist, Is.EqualTo(updated.Watchlist));
        Assert.That(afterStaleEdit.ApifyLimitCents, Is.EqualTo(4));
    }

    [Test]
    public async Task CompletedReviewIncludesDismissedDiscussionsAndClearsOnUndo()
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        var store = new PostgresPostReviewStore(database, clock);
        var post = new DigestPost("linkedin:activity:1", "SQL Server", "Discussion", "Ada", clock.Now,
            "", "", "", "https://www.linkedin.com/feed/update/urn:li:activity:1/");
        await PostImport.ImportAsync(database, [post]);

        Assert.That((await store.ListTodayAsync(5, default)).CaughtUp, Is.False);
        await store.TryChangeAsync(post.Id, PostReviewState.Pending, PostReviewState.Dismissed, default);
        Assert.That((await store.ListTodayAsync(5, default)).CaughtUp, Is.True);
        await store.TryChangeAsync(post.Id, PostReviewState.Dismissed, PostReviewState.Pending, default);
        Assert.That((await store.ListTodayAsync(5, default)).CaughtUp, Is.False);
    }

    [Test]
    public async Task RefreshKeepsLastImportedDiscussionTimeAfterFailureAndSeparateCommentRun()
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        var queue = new PostgresRunStore(database, clock);
        async Task Complete(RadarRunKind kind, RadarRunState state)
        {
            clock.Now = clock.Now.AddMinutes(1);
            await queue.EnqueueAsync(Guid.NewGuid(), kind);
            var run = await queue.ClaimAsync();
            await queue.CompleteAsync(run! with { State = state }, default);
        }

        await Complete(RadarRunKind.Posts, RadarRunState.Partial);
        var updated = clock.Now;
        await Complete(RadarRunKind.Posts, RadarRunState.Failed);
        await Complete(RadarRunKind.Comments, RadarRunState.Succeeded);
        var refresh = await queue.DigestRefreshAsync(default);
        Assert.That(refresh.Posts?.State, Is.EqualTo(RadarRunState.Failed));
        Assert.That(refresh.Comments?.State, Is.EqualTo(RadarRunState.Succeeded));
        Assert.That(refresh.Updated, Is.EqualTo(updated));
    }

    [Test]
    public async Task StaleWorkExpiresAndCompletedImportsResetTheScheduleEvenWithNoResults()
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        var queue = new PostgresRunStore(database, clock);
        var settings = new RadarSettings { AutomaticImports = true, CollectionIntervalHours = 6 };
        Assert.That(await queue.NextPostImportAsync(new RadarSettings(), default), Is.Null);
        Assert.That(await queue.NextPostImportAsync(settings with { ApifyLimitCents = 0 }, default), Is.Null);
        Assert.That(await queue.NextPostImportAsync(settings, default), Is.EqualTo(clock.Now));
        await queue.EnqueueAsync(Guid.NewGuid(), RadarRunKind.Posts);
        clock.Now = clock.Now.AddMinutes(15);
        Assert.That(await queue.ClaimAsync(), Is.Null);
        Assert.That((await queue.RecentAsync()).Single().State, Is.EqualTo(RadarRunState.Failed));
        Assert.That(await queue.NextPostImportAsync(settings, default), Is.EqualTo(clock.Now.AddHours(6)));

        await queue.EnqueueAsync(Guid.NewGuid(), RadarRunKind.Posts, automatic: true);
        var run = await queue.ClaimAsync();
        Assert.That(run!.Automatic, Is.True);
        clock.Now = clock.Now.AddMinutes(1);
        Assert.That(await queue.CompleteAsync(run with { State = RadarRunState.Succeeded, Imported = 0 }, default), Is.True);
        Assert.That(await queue.NextPostImportAsync(settings, default), Is.EqualTo(clock.Now.AddHours(6)));
        var store = new PostgresPostReviewStore(database, clock);
        var digest = await store.ListTodayAsync(5, default);
        Assert.That(digest.IsPreview, Is.False);
        Assert.That(digest.CaughtUp, Is.False);
        Assert.That((await queue.DigestRefreshAsync(default)).Posts?.Imported, Is.Zero);
        Assert.That((await new PostgresPersonReviewStore(database, clock).ListPeopleAsync(3, null, default)).IsPreview, Is.False);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
