using System.Text;
using System.Globalization;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Ollama;
using FaceOff_Backend.Services.Prompts;
using FaceOff_Backend.Services.Validation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

var settingsPath = FindSettingsFile();
var configuration = new ConfigurationBuilder()
    .AddJsonFile(settingsPath, optional: false)
    .Build();
var ollamaOptions = new OllamaOptions
{
    BaseUrl = args.ElementAtOrDefault(0) ?? configuration["Ollama:BaseUrl"] ?? "http://localhost:11434",
    TimeoutSeconds = int.TryParse(configuration["Ollama:TimeoutSeconds"], out var timeoutSeconds) ? timeoutSeconds : 120,
    NumCtx = int.TryParse(configuration["Ollama:NumCtx"], out var numCtx) ? numCtx : 4096,
    KeepAlive = configuration["Ollama:KeepAlive"] ?? "30m",
    Models = new OllamaModelsOptions
    {
        Judge = args.ElementAtOrDefault(1) ?? configuration["Ollama:Models:Judge"] ?? "llama3.1:8b",
        Player = args.ElementAtOrDefault(1) ?? configuration["Ollama:Models:Player"] ?? "llama3.1:8b"
    },
    Temperatures = new OllamaTemperaturesOptions
    {
        Judge = decimal.TryParse(configuration["Ollama:Temperatures:Judge"], CultureInfo.InvariantCulture, out var judgeTemperature) ? judgeTemperature : 0.3m,
        Player = decimal.TryParse(configuration["Ollama:Temperatures:Player"], CultureInfo.InvariantCulture, out var playerTemperature) ? playerTemperature : 0.9m
    }
};

using var httpClient = new HttpClient
{
    BaseAddress = new Uri($"{ollamaOptions.BaseUrl.TrimEnd('/')}/"),
    Timeout = TimeSpan.FromSeconds(ollamaOptions.TimeoutSeconds)
};
var ollama = new OllamaClient(httpClient, Options.Create(ollamaOptions));
var health = await ollama.GetHealthAsync();
if (!health.OllamaRunning)
{
    Console.Error.WriteLine($"Ollama is not reachable at {ollamaOptions.BaseUrl}.");
    Environment.ExitCode = 1;
    return;
}

foreach (var model in new[] { ollamaOptions.Models.Judge, ollamaOptions.Models.Player }.Distinct(StringComparer.OrdinalIgnoreCase))
{
    if (!health.AvailableModels.Contains(model, StringComparer.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine($"Configured smoke-test model '{model}' is not available in Ollama.");
        Environment.ExitCode = 1;
        return;
    }
}

var judge = new Judge
{
    Name = "Smoke Judge",
    Persona = "A concise and fair evaluator.",
    Taste = "Values clarity and originality."
};
var judgePrompt = PromptBuilder.BuildJudgeScoring(
    judge,
    "Smoke test",
    "A short original greeting.",
    [],
    string.Empty,
    string.Empty,
    "A bright new day begins.",
    "Fresh ideas greet the morning.");
var scoreJson = await ollama.ChatJsonAsync(
    ollamaOptions.Models.Judge,
    judgePrompt.System,
    judgePrompt.User,
    ollamaOptions.Temperatures.Judge);
var scoreValidation = JsonReplyValidator.ValidateJudgeScore(scoreJson);
if (!scoreValidation.IsValid)
{
    Console.Error.WriteLine($"Judge scoring reply failed validation: {scoreValidation.Error}");
    Environment.ExitCode = 1;
    return;
}

var player = new Player
{
    Name = "Smoke Player",
    Persona = "An upbeat original writer.",
    Taste = "Enjoys vivid imagery.",
    StrongTopics = []
};
var entryPrompt = PromptBuilder.BuildPlayerEntry(
    player,
    "Smoke test",
    "A short original greeting.",
    50,
    [],
    string.Empty,
    string.Empty,
    playerNumber: 1);
var entry = new StringBuilder();
await foreach (var chunk in ollama.ChatStreamAsync(
                   ollamaOptions.Models.Player,
                   entryPrompt.System,
                   entryPrompt.User,
                   ollamaOptions.Temperatures.Player))
{
    entry.Append(chunk);
    Console.Write(chunk);
}

var cleanedEntry = ReplyCleaner.CleanEntry(entry.ToString());
if (string.IsNullOrWhiteSpace(cleanedEntry) || WordCounter.Count(cleanedEntry) > 50)
{
    Console.Error.WriteLine("Streamed player entry was empty or exceeded the smoke-test word limit.");
    Environment.ExitCode = 1;
    return;
}

Console.WriteLine();
Console.WriteLine($"Judge reply validated. Streamed entry: {WordCounter.Count(cleanedEntry)} words.");

static string FindSettingsFile()
{
    var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (directory is not null)
    {
        var candidate = Path.Combine(directory.FullName, "appsettings.json");
        if (File.Exists(candidate))
        {
            return candidate;
        }

        directory = directory.Parent;
    }

    throw new FileNotFoundException("Could not find appsettings.json starting from the current directory.");
}
