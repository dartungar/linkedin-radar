using Radar.Core;

namespace Radar.Infrastructure;

public sealed class PreviewDigestReader(TimeProvider clock) : ITodayDigestReader
{
    private readonly TodayDigest digest = CreateDigest(clock.GetUtcNow());

    public TodayDigest Read() => digest;

    private static TodayDigest CreateDigest(DateTimeOffset now) => new(
        Posts:
        [
            new("sample-worker-restart", ".NET backend", "Making background jobs safe to resume",
                "Owen Park", now.AddHours(-3),
                "A .NET worker now writes its checkpoint in the same transaction as the result. The team checks restart behavior by terminating the worker between batches.",
                "The approach applies to collectors that need to retry interrupted imports.",
                "What happens when the same batch is claimed twice?"),
            new("sample-rabbitmq-ack", "Microservices · RabbitMQ", "What happens when the consumer dies after writing to the database?",
                "Mira Voss", now.AddHours(-8),
                "The team moved acknowledgements after the database write and saw more duplicate deliveries during restarts. A unique message key kept the duplicate writes from reaching downstream systems.",
                "A concrete retry failure mode for teams migrating message consumers.",
                "How did you test the crash between commit and acknowledgement?"),
            new("sample-aspnet-latency", "ASP.NET Core", "Tracking down a slow p99 after a release",
                "Jon Bell", now.AddHours(-15),
                "A trace isolated the regression to a connection pool wait. Limiting concurrency in a background task reduced the wait during traffic spikes.",
                "The discussion connects HTTP latency to work running outside the request.",
                "Did the traces cover both background jobs and incoming requests?"),
            new("sample-service-boundary", "Software architecture", "Finding a service boundary in a .NET monolith",
                "Leena Shah", now.AddHours(-21),
                "The team traced where orders and invoices shared a transaction. They moved invoicing behind an internal interface before giving it a separate database.",
                "A concrete way to test a proposed service boundary during a gradual migration.",
                "Which consistency guarantees did callers still need after the split?"),
            new("sample-sql-backfill", "SQL Server · PostgreSQL", "Investigating a migration that held locks too long",
                "Nadia Flores", now.AddHours(-32),
                "A SQL Server backfill delayed writes when it ran in one large transaction. The team split the work into short batches and used the same approach for a PostgreSQL backfill.",
                "A practical example of measuring the impact of a production schema change.",
                "How did you choose the batch size under production traffic?")
        ],
        People:
        [
            new("Mira Voss", "Senior backend engineer", null,
                [new(PersonDiscoveryPath.Author, "Explained where duplicates arise between a database commit and a broker acknowledgement.")]),
            new("Theo Byrne", "Staff software engineer", null,
                [new(PersonDiscoveryPath.Commenter, "Suggested tracking connection pool waits alongside request latency.")]),
            new("Rina Cole", "Engineering manager", null,
                [new(PersonDiscoveryPath.DirectSearch, "Leads a team modernizing internal .NET applications and managing phased cutovers.")])
        ],
        Idea: new("The gap between a database commit and a RabbitMQ acknowledgement",
            "Walk through a crash at that point in the delivery path. Show how to reproduce a duplicate and where an idempotency check belongs."),
        IsPreview: true);
}
