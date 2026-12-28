using Radar.Core;

namespace Radar.Infrastructure;

public sealed class PreviewDigestReader(TimeProvider clock) : ITodayDigestReader
{
    private readonly TodayDigest digest = CreateDigest(clock.GetUtcNow());

    public TodayDigest Read() => digest;

    private static TodayDigest CreateDigest(DateTimeOffset now) => new(
        Posts:
        [
            new("RabbitMQ", "What happens when the consumer dies after writing to the database?",
                "Mira Voss", now.AddHours(-3),
                "The team moved acknowledgements after the database write and saw more duplicate deliveries during restarts. A unique message key kept the duplicate writes from reaching downstream systems.",
                "A concrete retry failure mode for teams migrating message consumers.",
                "How did you test the crash between commit and acknowledgement?"),
            new("ASP.NET Core", "Tracking down a slow p99 after a release",
                "Jon Bell", now.AddHours(-8),
                "A trace isolated the regression to a connection pool wait. Limiting concurrency in a background task reduced the wait during traffic spikes.",
                "The discussion connects HTTP latency to work running outside the request.",
                "Did the traces cover both background jobs and incoming requests?"),
            new("Angular", "Moving shared features to standalone components",
                "Leena Shah", now.AddHours(-21),
                "The team started with shared components before converting lazy routes. They kept a short migration checklist for dependency injection and route tests.",
                "An incremental approach to upgrading an established Angular app.",
                "Which route-level providers were the hardest to move?"),
            new("C#", "Making background jobs safe to resume",
                "Owen Park", now.AddHours(-26),
                "A worker now writes its checkpoint in the same transaction as the result. The team checks restart behavior by terminating the worker between batches.",
                "The approach applies to collectors that need to retry interrupted imports.",
                "What happens when the same batch is claimed twice?"),
            new("SQL Server", "Investigating a migration that held locks too long",
                "Nadia Flores", now.AddHours(-32),
                "A backfill delayed writes when it ran in one large transaction. The team split the work into short batches and measured blocking before continuing.",
                "A practical example of measuring the impact of a production schema change.",
                "How did you choose the batch size under production traffic?")
        ],
        People:
        [
            new("Mira Voss", "Senior backend engineer", "Author",
                "Explained where duplicates arise between a database commit and a broker acknowledgement."),
            new("Theo Byrne", "Staff software engineer", "Commenter",
                "Suggested tracking connection pool waits alongside request latency."),
            new("Rina Cole", "Engineering manager", "Direct search",
                "Leads a team modernizing internal .NET applications and managing phased cutovers.")
        ],
        Idea: new("The gap between a database commit and a RabbitMQ acknowledgement",
            "Walk through a crash at that point in the delivery path. Show how to reproduce a duplicate and where an idempotency check belongs."),
        IsPreview: true);
}
