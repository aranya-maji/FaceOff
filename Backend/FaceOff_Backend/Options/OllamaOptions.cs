namespace FaceOff_Backend.Options;

public sealed class OllamaOptions
{
    public const string SectionName = "Ollama";

    public string BaseUrl { get; set; } = "http://localhost:11434";
    public int TimeoutSeconds { get; set; } = 120;
    public int MaxRetries { get; set; } = 2;
    public int NumCtx { get; set; } = 4096;
    public string KeepAlive { get; set; } = "30m";
    public OllamaModelsOptions Models { get; set; } = new();
    public OllamaTemperaturesOptions Temperatures { get; set; } = new();
}

public sealed class OllamaModelsOptions
{
    public string Host { get; set; } = "llama3.1:8b";
    public string Judge { get; set; } = "llama3.1:8b";
    public string Player { get; set; } = "llama3.1:8b";
    public string Bracket { get; set; } = "llama3.1:8b";
}

public sealed class OllamaTemperaturesOptions
{
    public decimal Player { get; set; } = 0.9m;
    public decimal Narration { get; set; } = 0.7m;
    public decimal Judge { get; set; } = 0.3m;
    public decimal Lessons { get; set; } = 0.3m;
    public decimal Bracket { get; set; } = 0.2m;
}
