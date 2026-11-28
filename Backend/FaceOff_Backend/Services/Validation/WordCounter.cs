namespace FaceOff_Backend.Services.Validation;

public static class WordCounter
{
    public static int Count(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
}
