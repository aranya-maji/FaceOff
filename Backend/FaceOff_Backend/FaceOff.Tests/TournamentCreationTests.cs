using System.Text.Json;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Logging;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Bracket;
using FaceOff_Backend.Services.Ollama;
using FaceOff_Backend.Services.Orchestration;
using FaceOff_Backend.Services.Storage;
using FaceOff_Backend.Services.Validation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace FaceOff.Tests;

public sealed class TournamentCreationTests
{
    [Fact]
    public async Task CreateAsync_WritesSnapshotChartAndWorkingCopyWithoutChangingBasePlayers()
    {
        using var fixture = new Fixture(["{\"structure\":\"knockout\",\"finalists\":2,\"summary\":\"Single elimination.\"}"]);
        var basePlayer = new Player { Name = "Saved Player", Persona = "Saved persona", Taste = "Saved taste" };
        await fixture.FileStore.CreatePlayerAsync(basePlayer);
        var basePlayersPath = Path.Combine(fixture.RootPath, "Config", "Players.json");
        var basePlayersBefore = await File.ReadAllTextAsync(basePlayersPath);

        var result = await fixture.Service.CreateAsync(ValidSetup(), CancellationToken.None);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(error => error.Message)));
        var state = result.State!;
        Assert.Equal(TournamentStatus.BracketReady, state.Status);
        Assert.Equal(TournamentStructure.knockout, state.Chart!.Structure);
        Assert.Equal(10, state.Setup.Scale);

        var tournamentPath = Path.Combine(fixture.RootPath, "Tournaments", state.Id);
        Assert.True(File.Exists(Path.Combine(tournamentPath, "Setup.json")));
        Assert.True(File.Exists(Path.Combine(tournamentPath, "TourneyCharts.json")));
        Assert.True(File.Exists(Path.Combine(tournamentPath, "Players.working.json")));
        Assert.Equal(basePlayersBefore, await File.ReadAllTextAsync(basePlayersPath));

        using var setupDocument = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(tournamentPath, "Setup.json")));
        Assert.False(setupDocument.RootElement.GetProperty("players")[0].TryGetProperty("topicStats", out _));
        using var chartDocument = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(tournamentPath, "TourneyCharts.json")));
        Assert.Equal("knockout", chartDocument.RootElement.GetProperty("structure").GetString());
        Assert.Equal("BracketReady", chartDocument.RootElement.GetProperty("status").GetString());
        Assert.Single(await File.ReadAllLinesAsync(Path.Combine(tournamentPath, "Log.jsonl")));
    }

    [Fact]
    public async Task CreateAsync_RetriesInvalidBracketReplyAndPersistsRoundStipulations()
    {
        using var fixture = new Fixture(
        [
            "{\"structure\":\"unsupported\",\"finalists\":2,\"summary\":\"Invalid.\"}",
            "{\"structure\":\"round_robin\",\"finalists\":2,\"summary\":\"Everyone plays once.\"}"
        ], maxRetries: 1);

        var setup = ValidSetup();
        setup.Players!.Add(new Player { Name = "Orion", Persona = "Inventive", Taste = "Likes imagery" });
        var created = await fixture.Service.CreateAsync(setup, CancellationToken.None);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Message)));
        Assert.Equal(2, fixture.Ollama.ChatJsonCalls);
        Assert.Equal(TournamentStructure.round_robin, created.State!.Chart!.Structure);

        var result = await fixture.Service.SetStipulationsAsync(
            created.State.Id,
            new Dictionary<string, string?> { ["1"] = "Use a food metaphor." },
            CancellationToken.None);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(error => error.Message)));
        Assert.Equal(TournamentStatus.Ready, result.State!.Status);
        Assert.Equal("Use a food metaphor.", result.State.Chart!.Rounds[0].Stipulation);
        Assert.Equal(string.Empty, result.State.Chart.Rounds[1].Stipulation);
    }

    [Fact]
    public async Task CreateAsync_RetainsDraftWhenHostNeverReturnsValidBracket()
    {
        using var fixture = new Fixture(["not json", "{}", "{\"structure\":\"knockout\"}"]);

        var result = await fixture.Service.CreateAsync(ValidSetup(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.State);
        Assert.Equal(TournamentStatus.Drafting, result.State!.Status);
        Assert.Equal(3, fixture.Ollama.ChatJsonCalls);
        Assert.False(File.Exists(Path.Combine(fixture.RootPath, "Tournaments", result.State.Id, "TourneyCharts.json")));
    }

    [Fact]
    public async Task RebuildBracket_UpdatesFormatAndRejectsInvalidRoundStipulationKeys()
    {
        using var fixture = new Fixture(
        [
            "{\"structure\":\"knockout\",\"finalists\":2,\"summary\":\"Single elimination.\"}",
            "{\"structure\":\"round_robin_final\",\"finalists\":2,\"summary\":\"Round robin and final.\"}"
        ]);
        var created = await fixture.Service.CreateAsync(ValidSetup(), CancellationToken.None);
        var rebuilt = await fixture.Service.RebuildBracketAsync(created.State!.Id, "Round robin then final", CancellationToken.None);

        Assert.True(rebuilt.Succeeded, string.Join("; ", rebuilt.Errors.Select(error => error.Message)));
        Assert.Equal("Round robin then final", rebuilt.State!.Setup.FormatText);
        Assert.Equal(TournamentStructure.round_robin_final, rebuilt.State.Chart!.Structure);

        var invalidStipulations = await fixture.Service.SetStipulationsAsync(
            rebuilt.State.Id,
            new Dictionary<string, string?> { ["99"] = "Not a round." },
            CancellationToken.None);
        Assert.False(invalidStipulations.Succeeded);
        Assert.Equal(TournamentStatus.BracketReady, invalidStipulations.State!.Status);
    }

    private static TournamentSetup ValidSetup() => new()
    {
        Topic = "Rap battle",
        HostName = "Host",
        GlobalStipulation = "No profanity.",
        FormatText = "Knockout",
        Aggregation = "average",
        Judges =
        [
            new Judge { Name = "Judge One", Persona = "Persona one", Taste = "Taste one" },
            new Judge { Name = "Judge Two", Persona = "Persona two", Taste = "Taste two" },
            new Judge { Name = "Judge Three", Persona = "Persona three", Taste = "Taste three" }
        ],
        Players =
        [
            new Player { Name = "Blaze", Persona = "Bold", Taste = "Likes rhythm", StrongTopics = ["Rap battle"] },
            new Player { Name = "Nova", Persona = "Quick", Taste = "Likes wordplay", StrongTopics = [] }
        ]
    };

    private sealed class Fixture : IDisposable
    {
        public string RootPath { get; } = Path.Combine(Path.GetTempPath(), $"FaceOffTests-{Guid.NewGuid():N}");
        public FileStore FileStore { get; }
        public FakeOllamaClient Ollama { get; }
        public TournamentCreationService Service { get; }

        public Fixture(IReadOnlyList<string> bracketReplies, int maxRetries = 2)
        {
            var environment = new TestWebHostEnvironment(RootPath);
            var storageOptions = Options.Create(new StorageOptions { RootPath = RootPath });
            var ollamaOptions = Options.Create(new OllamaOptions
            {
                MaxRetries = maxRetries,
                Models = new OllamaModelsOptions { Bracket = "test-model" }
            });
            FileStore = new FileStore(storageOptions, environment);
            Ollama = new FakeOllamaClient(bracketReplies);
            var callLogger = new CallLogger(FileStore);
            Service = new TournamentCreationService(
                FileStore,
                new SetupValidator(new LimitsOptions()),
                new BracketBuilder(),
                Ollama,
                callLogger,
                ollamaOptions);
            Directory.CreateDirectory(Path.Combine(RootPath, "Config"));
            File.WriteAllText(Path.Combine(RootPath, "Config", "Topics.json"),
                "{\"topics\":[{\"name\":\"Rap battle\",\"description\":\"Original rhymes.\",\"maxWords\":100}]}");
        }

        public void Dispose()
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
    }

    private sealed class FakeOllamaClient(IReadOnlyList<string> bracketReplies) : IOllamaClient
    {
        public int ChatJsonCalls { get; private set; }

        public Task<string> ChatJsonAsync(string model, string system, string user, decimal temperature, CancellationToken cancellationToken = default)
        {
            var index = Math.Min(ChatJsonCalls, bracketReplies.Count - 1);
            ChatJsonCalls++;
            return Task.FromResult(bracketReplies[index]);
        }

        public async IAsyncEnumerable<string> ChatStreamAsync(
            string model,
            string system,
            string user,
            decimal temperature,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<OllamaHealthResult> GetHealthAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OllamaHealthResult(true, [], new Dictionary<string, string>(), []));
    }

    private sealed class TestWebHostEnvironment(string rootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "FaceOff.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = rootPath;
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ContentRootPath { get; set; } = Path.Combine(rootPath, "Project");
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
