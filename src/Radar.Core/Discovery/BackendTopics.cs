using System.Text.RegularExpressions;

namespace Radar.Core.Discovery;

public static class BackendTopics
{
    private static readonly Topic[] Topics =
    [
        new("ASP.NET Core", "(\"ASP.NET Core\" OR ASPNETCORE) AND (latency OR performance OR profiling)",
            @"\b(?:asp\.net core|aspnetcore)\b"),
        new("Microservices · RabbitMQ", "RabbitMQ AND (delivery OR retry OR redelivery OR \"dead letter\")",
            @"\brabbitmq\b"),
        new("SQL Server", "(\"SQL Server\" OR MSSQL) AND (indexing OR locking OR performance OR migrations)",
            @"\b(?:sql server|mssql)\b"),
        new("PostgreSQL", "PostgreSQL AND (indexing OR locking OR performance OR migrations)",
            @"\b(?:postgresql|postgres)\b"),
        new("Software architecture", "(microservices OR \"software architecture\") AND (\"service boundaries\" OR \"system design\" OR modernization)",
            @"\b(?:microservices?|software architecture|service boundaries|system design)\b"),
        new(".NET backend", "(\".NET\" OR dotnet) AND (backend OR \"background jobs\" OR \"distributed systems\")",
            @"(^|[^\w])(?:\.net|dotnet|c#)([^\w]|$)",
            @"\b(?:back[- ]?end|workers?|background jobs?|distributed systems?|apis?)\b"),
    ];

    public static IReadOnlyList<string> SearchQueries { get; } = Topics.Select(topic => topic.Query).ToArray();

    public static string? Identify(string text) => Topics.FirstOrDefault(topic => topic.Matches(text))?.Name;

    private sealed class Topic(string name, string query, string terms, string? context = null)
    {
        private static Regex Pattern(string text) => new(text,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

        private readonly Regex matchingTerms = Pattern(terms);
        private readonly Regex? matchingContext = context is null ? null : Pattern(context);

        public string Name { get; } = name;
        public string Query { get; } = query;

        public bool Matches(string text) => matchingTerms.IsMatch(text) && matchingContext?.IsMatch(text) != false;
    }
}
