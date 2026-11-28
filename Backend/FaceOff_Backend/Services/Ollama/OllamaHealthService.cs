namespace FaceOff_Backend.Services.Ollama;

public sealed record OllamaHealthResult(
    bool OllamaRunning,
    IReadOnlyList<string> AvailableModels,
    IReadOnlyDictionary<string, string> ConfiguredModels,
    IReadOnlyList<string> Missing);
