namespace Radar.Infrastructure.Discovery;

internal static class HarvestText
{
    public static string PlainText(string text) => string.Join(' ',
        string.Concat(text.Where(character => !char.IsControl(character) || char.IsWhiteSpace(character)))
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string DisplayText(string? text, int length)
    {
        var plain = PlainText(text ?? "");
        if (plain.Length <= length)
        {
            return plain;
        }

        var end = length - 1;
        if (char.IsHighSurrogate(plain[end - 1]))
        {
            end--;
        }

        return plain[..end].TrimEnd() + "…";
    }
}
