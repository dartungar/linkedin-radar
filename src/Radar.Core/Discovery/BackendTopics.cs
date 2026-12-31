using System.Text.RegularExpressions;

namespace Radar.Core.Discovery;

public static class BackendTopics
{
    public const string Frontend = "Angular and frontend";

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
        new(Frontend, "Angular AND (migration OR performance OR architecture)", @"\bangular\b"),
    ];

    public static IReadOnlyList<(string Name, bool EnabledByDefault)> Presets { get; } = Topics
        .Select(topic => (topic.Name, topic.Name != Frontend)).ToArray();

    public static string[] GetSearchQueries(RadarSettings settings) => Topics
        .Where(topic => settings.Topics.Contains(topic.Name))
        .Select(topic => topic.Query)
        .Concat(settings.CustomTopics.Select(phrase => $"\"{phrase}\""))
        .ToArray();

    public static string? Identify(string text, RadarSettings settings)
    {
        if (settings.ExcludedPhrases.Any(phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var preset = Topics.FirstOrDefault(topic => settings.Topics.Contains(topic.Name) && topic.Matches(text))?.Name;
        if (preset is not null && preset != Frontend)
        {
            return preset;
        }

        return settings.CustomTopics.FirstOrDefault(phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase)) ?? preset;
    }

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
