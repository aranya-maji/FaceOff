namespace FaceOff_Backend.Services.Ollama;

public interface IOllamaClient
{
    Task<string> ChatJsonAsync(
        string model,
        string system,
        string user,
        decimal temperature,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<string> ChatStreamAsync(
        string model,
        string system,
        string user,
        decimal temperature,
        CancellationToken cancellationToken = default);

    Task<OllamaHealthResult> GetHealthAsync(CancellationToken cancellationToken = default);
}
