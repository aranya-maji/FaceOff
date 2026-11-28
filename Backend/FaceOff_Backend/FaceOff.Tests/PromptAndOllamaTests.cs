using System.Net;
using System.Text;
using System.Text.Json;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Ollama;
using FaceOff_Backend.Services.Prompts;
using Microsoft.Extensions.Options;
using Xunit;

namespace FaceOff.Tests;

public sealed class PromptAndOllamaTests
{
    [Fact]
    public void JudgePrompts_KeepCompetitorIdentityOutOfScoringAndLessonPrompts()
    {
        var judge = new Judge { Name = "Rex", Persona = "Strict critic", Taste = "Values originality" };
        var scoring = PromptBuilder.BuildJudgeScoring(judge, "Rap battle", "Original rhymes.", [], "", "", "Entry one", "Entry two");
        var tieVote = PromptBuilder.BuildTieVote(judge, "Rap battle", "Original rhymes.", [], "", "", "Entry one", "Entry two");
        var lesson = PromptBuilder.BuildJudgeLessonUpdate(judge, "Rap battle", new JudgeLessonContext(
            [], 8m, "Vivid imagery.", 7m, "Less focused.", 1));

        foreach (var prompt in new[] { scoring, tieVote, lesson })
        {
            Assert.DoesNotContain("Blaze", prompt.System + prompt.User, StringComparison.Ordinal);
            Assert.DoesNotContain("Nova", prompt.System + prompt.User, StringComparison.Ordinal);
        }

        Assert.Contains("ENTRY 1:", scoring.User);
        Assert.Contains("Result: Entry 1 won.", lesson.User);
        Assert.Contains("Never mention names of people.", lesson.User);
    }

    [Fact]
    public void PlayerPrompts_UseOnlyTopicAndPanelNotesAndIncludeEntryOneForSecondPlayer()
    {
        var player = new Player
        {
            Name = "Nova",
            Persona = "Quick-witted",
            Taste = "Likes wordplay",
            StrongTopics = ["Rap battle"],
            LessonNotes = new Dictionary<string, PlayerTopicNotes>(StringComparer.Ordinal)
            {
                ["Rap battle"] = new PlayerTopicNotes
                {
                    General = ["Use internal rhymes."],
                    JudgeSpecific = new Dictionary<string, List<string>>(StringComparer.Ordinal)
                    {
                        ["Rex"] = ["Avoid repetition."],
                        ["Other Judge"] = ["SECRET OFF-PANEL NOTE"]
                    }
                },
                ["Debate"] = new PlayerTopicNotes { General = ["SECRET OTHER TOPIC NOTE"] }
            }
        };
        var entry = PromptBuilder.BuildPlayerEntry(
            player,
            "Rap battle",
            "Original rhymes.",
            100,
            ["Rex"],
            "No profanity.",
            "One food metaphor.",
            2,
            "Entry one text.");

        Assert.Contains("Entry one text.", entry.User);
        Assert.Contains("Your opponent already performed:", entry.User);
        Assert.Contains("Avoid repetition.", entry.System);
        Assert.DoesNotContain("SECRET", entry.System, StringComparison.Ordinal);
        Assert.Contains("No profanity. One food metaphor.", entry.User);
    }

    [Fact]
    public void PlayerLessonPrompt_IncludesCompetitorNamesEntriesAndCodeComputedResults()
    {
        var player = new Player { Name = "Blaze", Persona = "Bold", Taste = "Likes rhythm" };
        var prompt = PromptBuilder.BuildPlayerLessonUpdate(new PlayerLessonContext(
            player,
            "Rap battle",
            ["Rex"],
            new PlayerTopicNotes { General = ["Avoid repetition."] },
            true,
            "Blaze",
            "Entry A text.",
            "Nova",
            "Entry B text.",
            [new PlayerJudgeScoreContext("Rex", 8m, "Strong", 7m, "Good")],
            "Blaze"));

        Assert.Contains("Avoid repetition.", prompt.System);
        Assert.Contains("You competed.", prompt.User);
        Assert.Contains("Entry A text.", prompt.User);
        Assert.Contains("Rex: Blaze 8 (Strong); Nova 7 (Good)", prompt.User);
        Assert.Contains("Winner: Blaze", prompt.User);
    }

    [Fact]
    public void LessonPrompts_UseOnlyCurrentNotesAndActualPanelNames()
    {
        var judgePrompt = PromptBuilder.BuildJudgeLessonUpdate(
            new Judge { Name = "Jacob", Persona = "Careful", Taste = "Originality" },
            "Rap battle",
            new JudgeLessonContext([], 8m, "Fresh.", 7m, "Less fresh.", 1));
        Assert.Contains("You have no notes yet, so use an empty list for reinforced.", judgePrompt.User);
        Assert.Contains("{\"reinforced\":[],\"newLessons\":[\"<one lesson about entries>\"]}", judgePrompt.User);

        var playerPrompt = PromptBuilder.BuildPlayerLessonUpdate(new PlayerLessonContext(
            new Player { Name = "Fabio", Persona = "Poet", Taste = "Imagery" },
            "Rap battle",
            ["Martinez", "Jacob", "Eric"],
            new PlayerTopicNotes(),
            true,
            "Fabio",
            "Entry A",
            "Marco",
            "Entry B",
            [],
            "Marco"));
        Assert.Contains("Allowed scopes: general, Martinez, Jacob, Eric.", playerPrompt.User);
        Assert.Contains("You have no lessons yet, so use {} for reinforced.", playerPrompt.User);
        Assert.DoesNotContain("Rex", playerPrompt.User, StringComparison.Ordinal);
    }

    [Fact]
    public void HostPrompts_ContainNoLessonsEntriesOrModelGeneratedScores()
    {
        var opening = PromptBuilder.BuildHostOpening(new HostOpeningContext(
            "Max", "Rap battle", "Topic description.",
            [new Judge { Name = "Rex", Persona = "Strict", Taste = "SECRET TASTE" }],
            [new Player { Name = "Blaze", Persona = "Bold", Taste = "SECRET PLAYER TASTE" }],
            "Knockout.", "No profanity."));
        var result = PromptBuilder.BuildHostResult(new HostResultContext("Max", "Rap battle", "Blaze", "Nova", 8.25m, 7m, false));
        var champion = PromptBuilder.BuildHostChampion(new HostChampionContext(
            "Max", "Rap battle", "Blaze", [new ChampionMatchPath(1, "Nova", 8.25m, true)]));
        var bracket = PromptBuilder.BuildHostBracket("Max", "Rap battle", ["Blaze", "Nova"], "Knockout");

        foreach (var prompt in new[] { opening, result, champion, bracket })
        {
            Assert.DoesNotContain("SECRET", prompt.System + prompt.User, StringComparison.Ordinal);
            Assert.DoesNotContain("ENTRY 1", prompt.System + prompt.User, StringComparison.Ordinal);
        }

        Assert.Contains("Aggregated values: Blaze 8.25, Nova 7", result.User);
        Assert.Contains("Tie vote used: false", result.User);
        Assert.Contains("Choose one structure", bracket.User);
    }

    [Fact]
    public async Task ChatJsonAsync_SendsJsonModeOptionsAndReturnsRawContent()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"message\":{\"content\":\"{\\\"ok\\\":true}\"}}", Encoding.UTF8, "application/json")
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434/") };
        var client = CreateClient(httpClient);

        var reply = await client.ChatJsonAsync("test-model", "system", "user", 0.3m);
        using var request = JsonDocument.Parse(handler.LastRequestBody!);
        var root = request.RootElement;

        Assert.Equal("{\"ok\":true}", reply);
        Assert.Equal("test-model", root.GetProperty("model").GetString());
        Assert.Equal("json", root.GetProperty("format").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal(0.3m, root.GetProperty("options").GetProperty("temperature").GetDecimal());
        Assert.Equal(2048, root.GetProperty("options").GetProperty("num_ctx").GetInt32());
        Assert.Equal("30m", root.GetProperty("keep_alive").GetString());
    }

    [Fact]
    public async Task ChatStreamAsync_EmitsTextChunksFromOllamaNdjson()
    {
        var content = "{\"message\":{\"content\":\"Hello\"},\"done\":false}\n" +
                      "{\"message\":{\"content\":\" world\"},\"done\":false}\n" +
                      "{\"message\":{\"content\":\"\"},\"done\":true}\n";
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/x-ndjson")
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434/") };
        var client = CreateClient(httpClient);
        var chunks = new List<string>();

        await foreach (var chunk in client.ChatStreamAsync("test-model", "system", "user", 0.9m))
        {
            chunks.Add(chunk);
        }

        Assert.Equal(["Hello", " world"], chunks);
        using var request = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.True(request.RootElement.GetProperty("stream").GetBoolean());
        Assert.False(request.RootElement.TryGetProperty("format", out _));
    }

    private static OllamaClient CreateClient(HttpClient httpClient) =>
        new(httpClient, Options.Create(new OllamaOptions
        {
            NumCtx = 2048,
            KeepAlive = "30m"
        }));

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public string? LastRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond(request);
        }
    }
}
