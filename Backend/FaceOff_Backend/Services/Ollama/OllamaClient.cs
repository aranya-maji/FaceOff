using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using FaceOff_Backend.Options;
using Microsoft.Extensions.Options;

namespace FaceOff_Backend.Services.Ollama;

public sealed class OllamaClient(HttpClient httpClient, IOptions<OllamaOptions> options) : IOllamaClient
{
    public async Task<string> ChatJsonAsync(
        string model,
        string system,
        string user,
        decimal temperature,
        CancellationToken cancellationToken = default)
    {
        var request = new ChatRequest
        {
            Model = model,
            Messages = [new ChatMessage("system", system), new ChatMessage("user", user)],
            Stream = false,
            Format = "json",
            KeepAlive = options.Value.KeepAlive,
            Options = new ChatOptions(temperature, options.Value.NumCtx)
        };

        using var response = await httpClient.PostAsJsonAsync("api/chat", request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (!document.RootElement.TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException("Ollama returned a chat response without message.content.");
        }

        return content.GetString() ?? string.Empty;
    }

    public async IAsyncEnumerable<string> ChatStreamAsync(
        string model,
        string system,
        string user,
        decimal temperature,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var request = new ChatRequest
        {
            Model = model,
            Messages = [new ChatMessage("system", system), new ChatMessage("user", user)],
            Stream = true,
            KeepAlive = options.Value.KeepAlive,
            Options = new ChatOptions(temperature, options.Value.NumCtx)
        };

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/chat")
        {
            Content = JsonContent.Create(request)
        };
        using var response = await httpClient.SendAsync(
            httpRequest,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using var document = JsonDocument.Parse(line);
            if (document.RootElement.TryGetProperty("error", out var errorElement))
            {
                throw new HttpRequestException($"Ollama streaming error: {errorElement.GetString()}");
            }

            if (document.RootElement.TryGetProperty("message", out var message) &&
                message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
            {
                var chunk = content.GetString();
                if (!string.IsNullOrEmpty(chunk))
                {
                    yield return chunk;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    public async Task<OllamaHealthResult> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        var configuredModels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["host"] = options.Value.Models.Host,
            ["judge"] = options.Value.Models.Judge,
            ["player"] = options.Value.Models.Player,
            ["bracket"] = options.Value.Models.Bracket
        };

        try
        {
            using var response = await httpClient.GetAsync("api/tags", cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var availableModels = document.RootElement
                .GetProperty("models")
                .EnumerateArray()
                .Select(model => model.GetProperty("name").GetString())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var availableSet = new HashSet<string>(availableModels, StringComparer.OrdinalIgnoreCase);
            var missing = configuredModels.Values
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(model => !availableSet.Contains(model))
                .ToArray();

            return new OllamaHealthResult(true, availableModels, configuredModels, missing);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException ||
            exception is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new OllamaHealthResult(false, [], configuredModels, []);
        }
    }

    private sealed class ChatRequest
    {
        public string Model { get; init; } = string.Empty;
        public ChatMessage[] Messages { get; init; } = [];
        public bool Stream { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Format { get; init; }

        [JsonPropertyName("keep_alive")]
        public string KeepAlive { get; init; } = string.Empty;

        public ChatOptions Options { get; init; } = new(0m, 4096);
    }

    private sealed record ChatMessage(string Role, string Content);

    private sealed record ChatOptions(decimal Temperature, [property: JsonPropertyName("num_ctx")] int NumCtx);
}
