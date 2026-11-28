using System.Text.RegularExpressions;

namespace FaceOff_Backend.Services.Validation;

public static partial class ReplyCleaner
{
    [GeneratedRegex("^```(?:json)?\\s*|\\s*```$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CodeFenceRegex();

    [GeneratedRegex("^(?:sure[,!]\\s*)?(?:here(?:'s| is)\\s+(?:my\\s+)?(?:entry|response)\\s*:\\s*)", RegexOptions.IgnoreCase)]
    private static partial Regex EntryChatterRegex();

    public static string StripCodeFences(string? text)
    {
        var cleaned = (text ?? string.Empty).Trim();
        return CodeFenceRegex().Replace(cleaned, string.Empty).Trim();
    }

    public static string CleanEntry(string? text)
    {
        var cleaned = (text ?? string.Empty).Trim();
        return EntryChatterRegex().Replace(cleaned, string.Empty).Trim();
    }
}
