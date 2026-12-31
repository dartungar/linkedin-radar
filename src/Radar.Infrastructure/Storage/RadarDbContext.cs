using Microsoft.EntityFrameworkCore;
using Radar.Core;

namespace Radar.Infrastructure.Storage;

public sealed class RadarDbContext(DbContextOptions<RadarDbContext> options) : DbContext(options)
{
    internal DbSet<StoredPost> Posts => Set<StoredPost>();
    internal DbSet<StoredCommenter> Commenters => Set<StoredCommenter>();
    internal DbSet<StoredPersonReview> PersonReviews => Set<StoredPersonReview>();
    internal DbSet<StoredProfileCountry> ProfileCountries => Set<StoredProfileCountry>();
    internal DbSet<StoredRadarSettings> Settings => Set<StoredRadarSettings>();
    internal DbSet<RadarRun> Runs => Set<RadarRun>();

    internal async Task<bool> IsPreviewAsync(CancellationToken ct) =>
        !await Runs.AnyAsync(run => run.Kind == RadarRunKind.Posts &&
            (run.State == RadarRunState.Succeeded || run.State == RadarRunState.Partial), ct)
        && !await Posts.AnyAsync(post => post.OriginalUrl != null, ct);

    internal IQueryable<string> ExcludedProfiles(string[] countries) => ProfileCountries
        .Where(profile => countries.Contains(profile.CountryCode)).Select(profile => profile.ProfileUrl);

    internal IQueryable<StoredPost> RecentDiscussions(DateTimeOffset now, string[] countries, bool includeDismissed = false)
    {
        var posts = Posts.Where(post => post.OriginalUrl != null && post.PublishedAt >= now.AddDays(-7)
            && (includeDismissed || post.ReviewState != PostReviewState.Dismissed));
        var excluded = ExcludedProfiles(countries);
        return countries.Length == 0 ? posts : posts.Where(post => post.AuthorProfileUrl == null
            || !excluded.Contains(post.AuthorProfileUrl.ToLower()));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var posts = modelBuilder.Entity<StoredPost>();
        posts.ToTable("posts", table =>
        {
            table.HasCheckConstraint("valid_review_state", "\"ReviewState\" IN ('Pending', 'Saved', 'Dismissed')");
        });
        posts.HasKey(post => post.Id);
        posts.Property(post => post.Id).HasMaxLength(128);
        posts.Property(post => post.ReviewState).HasConversion<string>().HasMaxLength(16)
            .HasDefaultValue(PostReviewState.Pending);
        posts.Property(post => post.OriginalUrl).HasMaxLength(500);
        posts.Property(post => post.AuthorProfileUrl).HasMaxLength(500);
        posts.Property(post => post.AuthorHeadline).HasMaxLength(180);
        posts.Property(post => post.SummaryCacheKey).HasMaxLength(64);
        posts.HasIndex(post => post.OriginalUrl).IsUnique();
        posts.Property(post => post.SourceHash).HasMaxLength(64);
        posts.HasIndex(post => new { post.ReviewState, post.PublishedAt, post.Id });

        var commenters = modelBuilder.Entity<StoredCommenter>();
        commenters.ToTable("commenters");
        commenters.HasKey(commenter => new { commenter.PostId, commenter.CommentId });
        commenters.Property(commenter => commenter.CommentId).HasMaxLength(32);
        commenters.Property(commenter => commenter.ProfileUrl).HasMaxLength(500);
        commenters.Property(commenter => commenter.Name).HasMaxLength(100);
        commenters.Property(commenter => commenter.Headline).HasMaxLength(180);
        commenters.Property(commenter => commenter.CommentUrl).HasMaxLength(500);
        commenters.HasOne(commenter => commenter.Post).WithMany().HasForeignKey(commenter => commenter.PostId)
            .OnDelete(DeleteBehavior.Cascade);

        var reviews = modelBuilder.Entity<StoredPersonReview>();
        reviews.ToTable("person_reviews");
        reviews.HasKey(review => review.ProfileUrl);
        reviews.Property(review => review.ProfileUrl).HasMaxLength(500);

        var countries = modelBuilder.Entity<StoredProfileCountry>();
        countries.ToTable("profile_countries");
        countries.HasKey(profile => profile.ProfileUrl);
        countries.Property(profile => profile.ProfileUrl).HasMaxLength(500);
        countries.Property(profile => profile.CountryCode).HasMaxLength(2);

        var settings = modelBuilder.Entity<StoredRadarSettings>();
        settings.ToTable("radar_settings", table => table.HasCheckConstraint("single_radar_settings", "\"Id\" = 1"));
        settings.HasKey(row => row.Id);
        settings.Property(row => row.Id).ValueGeneratedNever();
        settings.Property(row => row.Json).HasColumnType("jsonb");

        var runs = modelBuilder.Entity<RadarRun>();
        runs.ToTable("radar_runs");
        runs.HasKey(run => run.Id);
        runs.Property(run => run.Id).ValueGeneratedNever();
        runs.Property(run => run.Kind).HasConversion<string>().HasMaxLength(16);
        runs.Property(run => run.State).HasConversion<string>().HasMaxLength(16);
        runs.Property(run => run.ApifyRunId).HasMaxLength(64);
        runs.Property(run => run.Detail).HasMaxLength(240);
        runs.Property<int?>("ActiveSlot").HasComputedColumnSql(
            "CASE WHEN \"State\" IN ('Queued', 'Running') THEN 1 END", stored: true);
        runs.HasIndex("ActiveSlot").IsUnique();
        runs.HasIndex(run => run.RequestedAt);
        runs.HasIndex(run => new { run.Kind, run.FinishedAt });
    }
}

internal sealed class StoredProfileCountry
{
    public required string ProfileUrl { get; init; }
    public required string CountryCode { get; init; }
}

internal sealed class StoredPersonReview
{
    public required string ProfileUrl { get; init; }
    public DateTimeOffset? MutedAt { get; set; }
    public DateTimeOffset? ContactedAt { get; set; }
}

internal sealed class StoredRadarSettings
{
    public int Id { get; init; }
    public required string Json { get; init; }
}

internal sealed class StoredCommenter
{
    public required string PostId { get; init; }
    public required string CommentId { get; init; }
    public required string ProfileUrl { get; init; }
    public required string Name { get; init; }
    public required string Headline { get; init; }
    public required string Topic { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public string? CommentUrl { get; init; }
    public StoredPost Post { get; init; } = null!;
}

internal sealed class StoredPost
{
    public required string Id { get; init; }
    public required string Topic { get; init; }
    public required string Title { get; init; }
    public required string Author { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
    public required string Summary { get; init; }
    public required string Relevance { get; init; }
    public required string Question { get; init; }
    public string? OriginalUrl { get; init; }
    public string? SourceHash { get; init; }
    public string? SummaryCacheKey { get; init; }
    public string? AuthorProfileUrl { get; init; }
    public string? AuthorHeadline { get; init; }
    public int? CommentCount { get; init; }
    public PostReviewState ReviewState { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}
