using System.Net;
using System.Net.Http.Json;

namespace Radar.Tests;

internal static class ApifyFixture
{
    public static HttpResponseMessage Run(string status, decimal? cost = null) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            data = new { id = "FixtureRun", defaultDatasetId = "FixtureData", status, usageTotalUsd = cost },
        }),
    };
}
