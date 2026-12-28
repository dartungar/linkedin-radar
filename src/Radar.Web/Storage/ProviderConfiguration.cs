namespace Radar.Web.Storage;

internal static class ProviderConfiguration
{
    public static bool HasApify(IConfiguration configuration) => Has(configuration, "Radar:ApifyConfigured", "APIFY_API_KEY");

    public static bool HasOpenAi(IConfiguration configuration) => Has(configuration, "Radar:AiKeyConfigured", "AI__APIKEY")
        && Has(configuration, "Radar:AiModelConfigured", "AI__MODEL");

    private static bool Has(IConfiguration configuration, string flag, string variable) =>
        string.Equals(configuration[flag], "true", StringComparison.OrdinalIgnoreCase)
        || !string.IsNullOrWhiteSpace(configuration[variable]);
}
