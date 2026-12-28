using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Radar.Web.Auth;

internal static class LoginThrottle
{
    public const string Policy = "owner-login";

    public static void Configure(RateLimiterOptions options)
    {
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            IsLoginPost(context) ? Window("login", 30) : RateLimitPartition.GetNoLimiter("other"));

        options.AddPolicy(Policy, context => HttpMethods.IsPost(context.Request.Method)
            ? Window(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", 10)
            : RateLimitPartition.GetNoLimiter("read"));

        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = async (context, cancellationToken) =>
        {
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay))
            {
                context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(delay.TotalSeconds)
                    .ToString(CultureInfo.InvariantCulture);
            }

            context.HttpContext.Response.Headers.CacheControl = "no-store";
            await context.HttpContext.Response.WriteAsync("Too many sign-in attempts. Try again shortly.", cancellationToken);
        };
    }

    private static bool IsLoginPost(HttpContext context) => HttpMethods.IsPost(context.Request.Method)
        && context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == Policy;

    private static RateLimitPartition<string> Window(string partition, int limit) =>
        RateLimitPartition.GetFixedWindowLimiter(partition, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(5),
            QueueLimit = 0,
            AutoReplenishment = true
        });
}
