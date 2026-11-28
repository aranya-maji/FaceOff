using System.Runtime.CompilerServices;
using System.Text.Json;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Logging;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Bracket;
using FaceOff_Backend.Services.Ollama;
using FaceOff_Backend.Services.Orchestration;
using FaceOff_Backend.Services.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace FaceOff.Tests;

public sealed class TournamentOrchestrationTests
{
    private const string JacobLogReply = """
        {
          "reinforced": [1, 2, 3],
          "newLessons": [
            "Originality and powerful words are key to high scores.",
            "Generic metaphors and flow descriptions are penalized.",
            "Familiar comparisons are a middle-ground score."
          ]
        }
        """;

    private const string FabioLogReply = """
        {
          "reinforced": {
            "general": [1],
            "Rex": [2]
          },
          "newLessons": [
            {
              "scope": "general",
              "text": "Originality and creativity are crucial in rap battles; avoid clichéd metaphors and focus on unique perspectives."
            },
            {
              "scope": "Rex",
              "text": "Tight rhymes and smooth flow are essential, but don't sacrifice vivid imagery and metaphors for the sake of technical perfection."
            }
          ]
        }
        """;

    [Fact]
    public async Task RunAsync_CompletesFourPlayerKnockoutAndMergesWorkingPlayers()
    {
        using var fixture = new Fixture();
        var players = new[] { "Blaze", "Nova", "Echo", "Rex" };
        foreach (var name in players)
        {
            await fixture.FileStore.CreatePlayerAsync(new Player
            {
                Name = name,
                Persona = $"Persona for {name}",
                Taste = "Likes original lines"
            });
        }

        var setup = new TournamentSetupSnapshot
        {
            CreatedAt = DateTimeOffset.UtcNow,
            Topic = "Rap battle",
            TopicDescription = "Original rhymes.",
            MaxWords = 100,
            HostName = "Host",
            GlobalStipulation = "No profanity.",
            FormatText = "Knockout",
            Aggregation = "average",
            Judges =
            [
                new Judge { Name = "Judge One", Persona = "Careful", Taste = "Imagery" },
                new Judge { Name = "Judge Two", Persona = "Direct", Taste = "Rhythm" },
                new Judge { Name = "Judge Three", Persona = "Playful", Taste = "Wordplay" }
            ],
            Players = players.Select(name => new TournamentPlayerSnapshot
            {
                Name = name,
                Persona = $"Persona for {name}",
                Taste = "Likes original lines"
            }).ToList()
        };
        setup = await fixture.FileStore.CreateTournamentDraftAsync(setup);
        var chart = new BracketBuilder().Build(TournamentStructure.knockout, players, "Single elimination.");
        chart.Status = TournamentStatus.Ready;
        await fixture.FileStore.WriteTournamentAsync(setup, chart);

        await fixture.Orchestrator.RunAsync(setup.Id);

        var state = await fixture.FileStore.GetTournamentStateAsync(setup.Id);
        Assert.NotNull(state);
        Assert.Equal(TournamentStatus.Completed, state!.Status);
        Assert.NotNull(state.Chart!.Champion);
        Assert.All(state.Chart.Rounds.SelectMany(round => round.Matches).Where(match => match.B != "BYE"), match =>
        {
            Assert.Equal(MatchStatus.done, match.Status);
            Assert.NotNull(match.Winner);
            Assert.All(match.Steps, step => Assert.Equal(StepStatus.done, step.Status));
        });

        var totalStats = 0;
        foreach (var name in players)
        {
            var savedPlayer = (await fixture.FileStore.GetPlayersAsync()).Single(player => player.Name == name);
            Assert.True(savedPlayer.TopicStats.TryGetValue("Rap battle", out var stats));
            Assert.All(stats!, stat => Assert.Equal(setup.Id, stat.TournamentId));
            totalStats += stats!.Count;
        }

        Assert.Equal(6, totalStats);
        Assert.True(File.Exists(Path.Combine(fixture.RootPath, "Config", "Players.backup.json")));
        Assert.True(File.Exists(Path.Combine(fixture.RootPath, "Tournaments", setup.Id, "ChampionNarration.txt")));

        var scoresFiles = Directory.GetFiles(Path.Combine(fixture.RootPath, "Tournaments", setup.Id, "Rounds"), "Scores.json", SearchOption.AllDirectories);
        Assert.Equal(3, scoresFiles.Length);
    }

    [Fact]
    public async Task RunAsync_CleansExactLessonRepliesAndRetriesEmptyPayload()
    {
        using var fixture = new Fixture(new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Jacob"] = [JacobLogReply],
            ["Fabio"] = [FabioLogReply],
            ["Martinez"] = ["{\"reinforced\":[],\"newLessons\":[]}", "{\"reinforced\":[],\"newLessons\":[\"Fresh imagery matters.\"]}"]
        });
        var players = new[] { "Fabio", "Marco" };
        var setup = await fixture.FileStore.CreateTournamentDraftAsync(new TournamentSetupSnapshot
        {
            CreatedAt = DateTimeOffset.UtcNow,
            Topic = "Rap battle",
            TopicDescription = "Original rhymes.",
            MaxWords = 100,
            HostName = "Host",
            Aggregation = "average",
            Judges =
            [
                new Judge { Name = "Martinez", Persona = "Poetic", Taste = "Imagery" },
                new Judge { Name = "Jacob", Persona = "Direct", Taste = "Originality" },
                new Judge { Name = "Eric", Persona = "Simple", Taste = "Meaning" }
            ],
            Players = players.Select(name => new TournamentPlayerSnapshot
            {
                Name = name,
                Persona = $"Persona for {name}",
                Taste = "Original lines"
            }).ToList()
        });
        var chart = new BracketBuilder().Build(TournamentStructure.knockout, players, "Single elimination.");
        chart.Status = TournamentStatus.Ready;
        await fixture.FileStore.WriteTournamentAsync(setup, chart);

        await fixture.Orchestrator.RunAsync(setup.Id);

        var judgeNotes = await fixture.FileStore.GetJudgeNotesAsync(setup.Id);
        Assert.Equal(3, judgeNotes["Jacob"].Count);
        Assert.Contains("Originality and powerful words are key to high scores.", judgeNotes["Jacob"]);
        var working = await fixture.FileStore.GetWorkingPlayersAsync(setup.Id);
        var fabioNotes = working.Players.Single(player => player.Name == "Fabio").LessonNotes["Rap battle"];
        Assert.Single(fabioNotes.General);
        Assert.Equal("Originality and creativity are crucial in rap battles; avoid clichéd metaphors and focus on unique perspectives.", fabioNotes.General[0]);
        Assert.DoesNotContain("Rex", fabioNotes.JudgeSpecific.Keys);

        var logPath = Path.Combine(fixture.RootPath, "Tournaments", setup.Id, "Log.jsonl");
        using var logDocument = JsonDocument.Parse("[" + string.Join(",", await File.ReadAllLinesAsync(logPath)) + "]");
        var records = logDocument.RootElement.EnumerateArray().ToArray();
        var judgeSummary = records.Single(record => record.GetProperty("actor").GetString() == "Jacob" &&
            record.GetProperty("attempt").GetInt32() == 0 && record.TryGetProperty("acceptedItems", out _));
        Assert.Equal(3, judgeSummary.GetProperty("acceptedItems").GetInt32());
        Assert.Equal(3, judgeSummary.GetProperty("droppedItems").GetInt32());
        Assert.Equal(3, judgeSummary.GetProperty("storedNoteCount").GetInt32());
        var playerSummary = records.Single(record => record.GetProperty("actor").GetString() == "Fabio" &&
            record.GetProperty("attempt").GetInt32() == 0 && record.TryGetProperty("acceptedItems", out _));
        Assert.Equal(1, playerSummary.GetProperty("acceptedItems").GetInt32());
        Assert.Equal(3, playerSummary.GetProperty("droppedItems").GetInt32());
        Assert.Equal(1, playerSummary.GetProperty("storedNoteCount").GetInt32());
        Assert.Equal(2, records.Count(record => record.GetProperty("actor").GetString() == "Martinez" &&
            record.GetProperty("stepId").GetString() == "JUDGE_LESSONS:Martinez" &&
            record.GetProperty("attempt").GetInt32() > 0));
    }

    private sealed class Fixture : IDisposable
    {
        public string RootPath { get; } = Path.Combine(Path.GetTempPath(), $"FaceOffOrchestration-{Guid.NewGuid():N}");
        public FileStore FileStore { get; }
        public TournamentOrchestrator Orchestrator { get; }

        public Fixture(IReadOnlyDictionary<string, string[]>? lessonResponses = null)
        {
            Directory.CreateDirectory(Path.Combine(RootPath, "Config"));
            File.WriteAllText(Path.Combine(RootPath, "Config", "Players.json"), "{\"players\":[]}");
            var environment = new TestWebHostEnvironment(RootPath);
            var storage = Options.Create(new StorageOptions { RootPath = RootPath });
            var ollamaOptions = Options.Create(new OllamaOptions
            {
                MaxRetries = 1,
                Models = new OllamaModelsOptions { Host = "host", Judge = "judge", Player = "player" }
            });
            var notesOptions = Options.Create(new NotesOptions());
            FileStore = new FileStore(storage, environment);
            var fakeOllama = new FakeOllamaClient(["Judge One", "Judge Two", "Judge Three"], lessonResponses);
            Orchestrator = new TournamentOrchestrator(
                FileStore,
                new PlayerMerger(FileStore),
                fakeOllama,
                new CallLogger(FileStore),
                ollamaOptions,
                notesOptions);
        }

        public void Dispose()
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
    }

    private sealed class FakeOllamaClient(
        IReadOnlyList<string> judgeNames,
        IReadOnlyDictionary<string, string[]>? lessonResponses) : IOllamaClient
    {
        private readonly Dictionary<string, int> _lessonResponseIndexes = new(StringComparer.Ordinal);

        public Task<string> ChatJsonAsync(
            string model,
            string system,
            string user,
            decimal temperature,
            CancellationToken cancellationToken = default)
        {
            if (user.Contains("Score each entry from", StringComparison.Ordinal))
            {
                return Task.FromResult("{\"entry1\":{\"score\":8.0,\"reason\":\"Clear imagery.\"},\"entry2\":{\"score\":7.0,\"reason\":\"Less focused.\"}}");
            }

            if (user.Contains("You just scored this match", StringComparison.Ordinal))
            {
                return Task.FromResult(GetLessonResponse(system, "{\"reinforced\":[],\"newLessons\":[\"A useful scoring lesson.\"]}"));
            }

            if (user.Contains("A match just finished", StringComparison.Ordinal))
            {
                var reinforced = string.Join(",", judgeNames.Select(name => $"\"{name}\":[]"));
                return Task.FromResult(GetLessonResponse(system,
                    $"{{\"reinforced\":{{\"general\":[],{reinforced}}},\"newLessons\":[{{\"scope\":\"general\",\"text\":\"A useful player lesson.\"}}]}}"));
            }

            throw new InvalidOperationException("Unexpected fake JSON prompt.");
        }

        private string GetLessonResponse(string system, string defaultResponse)
        {
            var actor = system.StartsWith("You are ", StringComparison.Ordinal)
                ? system["You are ".Length..].Split(',', '\n')[0]
                : string.Empty;
            if (lessonResponses is null || !lessonResponses.TryGetValue(actor, out var responses) || responses.Length == 0)
            {
                return defaultResponse;
            }

            var index = _lessonResponseIndexes.GetValueOrDefault(actor);
            _lessonResponseIndexes[actor] = index + 1;
            return responses[Math.Min(index, responses.Length - 1)];
        }

        public async IAsyncEnumerable<string> ChatStreamAsync(
            string model,
            string system,
            string user,
            decimal temperature,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            string response;
            if (system.StartsWith("You are Host", StringComparison.Ordinal))
            {
                if (user.Contains("Winner: ", StringComparison.Ordinal))
                {
                    var winner = user.Split("Winner: ", StringSplitOptions.None)[1].Split('\n')[0];
                    response = $"{winner} wins with a strong performance.";
                }
                else if (user.Contains("Champion: ", StringComparison.Ordinal))
                {
                    var champion = user.Split("Champion: ", StringSplitOptions.None)[1].Split('\n')[0];
                    response = $"Congratulations to {champion}, our champion.";
                }
                else if (user.Contains("Introduce this match", StringComparison.Ordinal))
                {
                    response = "Two competitors take the stage.";
                }
                else
                {
                    response = "Welcome to the tournament.";
                }
            }
            else if (system.StartsWith("You are ", StringComparison.Ordinal))
            {
                response = "A bright line with a steady rhythm.";
            }
            else
            {
                throw new InvalidOperationException("Unexpected fake streaming prompt.");
            }

            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return response;
        }

        public Task<OllamaHealthResult> GetHealthAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OllamaHealthResult(true, ["host", "judge", "player"], new Dictionary<string, string>(), []));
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
