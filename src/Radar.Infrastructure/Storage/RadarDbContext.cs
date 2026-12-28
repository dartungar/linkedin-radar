using Microsoft.EntityFrameworkCore;
using Radar.Core;

namespace Radar.Infrastructure.Storage;

public sealed class RadarDbContext(DbContextOptions<RadarDbContext> options) : DbContext(options)
{
    internal DbSet<StoredPost> Posts => Set<StoredPost>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var posts = modelBuilder.Entity<StoredPost>();
        posts.ToTable("posts", table =>
        {
            table.HasCheckConstraint("valid_review_state", "\"ReviewState\" IN ('Pending', 'Saved', 'Dismissed')");
            table.HasCheckConstraint("post_evidence_has_expiry", "(\"OriginalUrl\" IS NULL) = (\"ExpiresAt\" IS NULL)");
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
        posts.HasIndex(post => post.ExpiresAt);
        posts.HasIndex(post => new { post.ReviewState, post.PublishedAt, post.Id });
    }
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
    public DateTimeOffset? ExpiresAt { get; init; }
    public string? SummaryCacheKey { get; init; }
    public string? AuthorProfileUrl { get; init; }
    public string? AuthorHeadline { get; init; }
    public PostReviewState ReviewState { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}
