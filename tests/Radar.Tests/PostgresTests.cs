using Microsoft.EntityFrameworkCore;
using Npgsql;
using NUnit.Framework;
using Radar.Core;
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
        Assert.That((await store.ListPeopleAsync(10, null, default)).People, Is.Empty);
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
        Assert.That((await store.ListTodayAsync(5, default)).IsPreview, Is.False);
        Assert.That((await store.ListPeopleAsync(3, null, default)).IsPreview, Is.False);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
