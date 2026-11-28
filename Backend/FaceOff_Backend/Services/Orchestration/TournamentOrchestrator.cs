using System.Diagnostics;
using System.Text;
using System.Text.Json;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Hubs;
using FaceOff_Backend.Logging;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Bracket;
using FaceOff_Backend.Services.Notes;
using FaceOff_Backend.Services.Ollama;
using FaceOff_Backend.Services.Prompts;
using FaceOff_Backend.Services.Scoring;
using FaceOff_Backend.Services.Storage;
using FaceOff_Backend.Services.Validation;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.SignalR;

namespace FaceOff_Backend.Services.Orchestration;

public sealed class TournamentOrchestrator(
    FileStore fileStore,
    PlayerMerger playerMerger,
    IOllamaClient ollama,
    CallLogger callLogger,
    IOptions<OllamaOptions> ollamaOptions,
    IOptions<NotesOptions> notesOptions,
    IHubContext<TournamentHub>? hubContext = null,
    ILogger<TournamentOrchestrator>? logger = null)
{
    private readonly OllamaOptions _ollamaOptions = ollamaOptions.Value;
    private readonly NotesOptions _notesOptions = notesOptions.Value;
    private readonly LessonNotesManager _lessonNotesManager = new(notesOptions.Value);
    private string? _currentMatchId;
    private string? _currentStepId;
    private int _currentRound;
    private string? _currentHostName;

    public async Task RunAsync(string tournamentId, CancellationToken cancellationToken = default)
    {
        _currentTournamentId = tournamentId;
        var state = await fileStore.GetTournamentStateAsync(tournamentId, cancellationToken)
            ?? throw new DirectoryNotFoundException($"Tournament '{tournamentId}' was not found.");
        var chart = state.Chart ?? throw new InvalidOperationException("The tournament has no bracket chart.");
        _currentHostName = state.Setup.HostName;
        if (chart.Status == TournamentStatus.Completed)
        {
            return;
        }

        try
        {
            chart.Status = TournamentStatus.Running;
            await fileStore.WriteTournamentChartAsync(tournamentId, chart, cancellationToken);
            await SendEventAsync(tournamentId, "StatusChanged", new { tournamentId, status = chart.Status.ToString(), message = (string?)null }, cancellationToken);
            await InitializeWorkingFilesAsync(state, cancellationToken);
            await RunOpeningAsync(state, chart, cancellationToken);

            foreach (var round in chart.Rounds)
            {
                if (chart.Structure == TournamentStructure.round_robin_final &&
                    round.Round == chart.Rounds[^1].Round && chart.Standings.Count == 0)
                {
                    var standings = CalculateStandings(state, chart, includeFinal: false);
                    chart.Standings = standings.Standings;
                    chart.StandingsCoinFlips = standings.CoinFlips;
                    BracketBuilder.ResolveSlots(chart);
                    await fileStore.WriteTournamentChartAsync(tournamentId, chart, cancellationToken);
                    await SendEventAsync(tournamentId, "BracketUpdated", new { tournamentId, chart }, cancellationToken);
                }

                foreach (var match in round.Matches)
                {
                    if (match.Status == MatchStatus.done || match.A == "BYE" || match.B == "BYE")
                    {
                        continue;
                    }

                    await RunMatchAsync(state, chart, round, match, cancellationToken);
                    BracketBuilder.ResolveSlots(chart);
                    await fileStore.WriteTournamentChartAsync(tournamentId, chart, cancellationToken);
                    await SendEventAsync(tournamentId, "BracketUpdated", new { tournamentId, chart }, cancellationToken);
                    await SendEventAsync(tournamentId, "MatchCompleted", new
                    {
                        tournamentId,
                        matchId = match.Id,
                        winner = match.Winner,
                        aggregates = match.Aggregates,
                        tieVoteUsed = match.TieVote
                    }, cancellationToken);
                }
            }

            if (chart.Structure == TournamentStructure.round_robin)
            {
                if (chart.Standings.Count == 0)
                {
                    var standings = CalculateStandings(state, chart, includeFinal: true);
                    chart.Standings = standings.Standings;
                    chart.StandingsCoinFlips = standings.CoinFlips;
                }

                chart.Champion = chart.Standings[0].Player;
            }
            else if (chart.Structure == TournamentStructure.round_robin_final)
            {
                var final = chart.Rounds[^1].Matches.Single();
                chart.Champion = final.Winner;
            }
            else
            {
                chart.Champion = chart.Rounds[^1].Matches.Single().Winner;
            }

            if (string.IsNullOrWhiteSpace(chart.Champion))
            {
                throw new InvalidOperationException("The tournament has no champion.");
            }

            await fileStore.WriteTournamentChartAsync(tournamentId, chart, cancellationToken);
            await RunChampionNarrationAsync(state, chart, cancellationToken);
            await playerMerger.MergeAsync(
                tournamentId,
                state.Setup.Players.Select(player => player.Name).ToArray(),
                cancellationToken);
            chart.Status = TournamentStatus.Completed;
            await fileStore.WriteTournamentChartAsync(tournamentId, chart, cancellationToken);
            await SendEventAsync(tournamentId, "StatusChanged", new { tournamentId, status = chart.Status.ToString(), message = (string?)null }, cancellationToken);
            await SendEventAsync(tournamentId, "TournamentCompleted", new { tournamentId, champion = chart.Champion }, cancellationToken);
        }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            chart.Status = TournamentStatus.PausedError;
            if (_currentMatchId is not null && _currentStepId is not null)
            {
                var failedMatch = chart.Rounds
                    .SelectMany(round => round.Matches)
                    .FirstOrDefault(match => match.Id == _currentMatchId);
                if (failedMatch is not null)
                {
                    EnsureStep(failedMatch, _currentStepId).Status = StepStatus.failed;
                }
            }

            try
            {
                await fileStore.WriteTournamentChartAsync(tournamentId, chart, CancellationToken.None);
            }
            catch (Exception persistenceException) when (persistenceException is IOException or UnauthorizedAccessException)
            {
                logger?.LogError(persistenceException,
                    "Could not persist PausedError state for tournament {TournamentId} after {OriginalError}.",
                    tournamentId, exception.Message);
            }

            await SendEventAsync(tournamentId, "StatusChanged", new { tournamentId, status = chart.Status.ToString(), message = "Tournament stopped with an error." }, CancellationToken.None);
            await SendEventAsync(tournamentId, "ErrorRaised", new
            {
                tournamentId,
                matchId = _currentMatchId,
                stepId = _currentStepId,
                message = exception.Message,
                recoverable = true
            }, CancellationToken.None);
        }
        finally
        {
            _currentTournamentId = null;
            _currentMatchId = null;
            _currentStepId = null;
            _currentHostName = null;
        }
    }

    private async Task InitializeWorkingFilesAsync(TournamentState state, CancellationToken cancellationToken)
    {
        var working = await fileStore.GetWorkingPlayersAsync(state.Id, cancellationToken);
        foreach (var player in state.Setup.Players)
        {
            if (working.Players.Any(existing => string.Equals(existing.Name, player.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            working.Players.Add(new Player
            {
                Name = player.Name,
                Persona = player.Persona,
                Taste = player.Taste,
                StrongTopics = [.. player.StrongTopics]
            });
        }

        await fileStore.WriteWorkingPlayersAsync(state.Id, working, cancellationToken);

        var judgeNotes = await fileStore.GetJudgeNotesAsync(state.Id, cancellationToken);
        foreach (var judge in state.Setup.Judges)
        {
            judgeNotes.TryAdd(judge.Name, []);
        }

        await fileStore.WriteJudgeNotesAsync(state.Id, judgeNotes, cancellationToken);
    }

    private async Task RunOpeningAsync(TournamentState state, TournamentChart chart, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(await fileStore.GetTournamentNarrationAsync(state.Id, "OpeningNarration.txt", cancellationToken)))
        {
            return;
        }

        var context = new HostOpeningContext(
            state.Setup.HostName,
            state.Setup.Topic,
            state.Setup.TopicDescription,
            state.Setup.Judges,
            state.Setup.Players.Select(ToPlayer).ToArray(),
            chart.Summary,
            string.Join(" ", new[] { state.Setup.GlobalStipulation }.Concat(state.Setup.RoundStipulations.Values)
                .Where(value => !string.IsNullOrWhiteSpace(value))));
        var prompt = PromptBuilder.BuildHostOpening(context);
        _currentMatchId = string.Empty;
        _currentStepId = "OPENING_NARRATION";
        _currentRound = 0;
        await SendEventAsync(state.Id, "StepStarted", new
        {
            tournamentId = state.Id,
            round = 0,
            matchId = string.Empty,
            stepId = "OPENING_NARRATION",
            actor = state.Setup.HostName,
            actorRole = "host",
            label = "OPENING_NARRATION"
        }, cancellationToken);
        var narration = await CallStreamAsync(
            "host",
            state.Setup.HostName,
            "OPENING_NARRATION",
            _ollamaOptions.Models.Host,
            prompt,
            _ollamaOptions.Temperatures.Narration,
            text => string.IsNullOrWhiteSpace(text) ? "Narration must not be empty." : null,
            cancellationToken);
        await fileStore.WriteTournamentNarrationAsync(state.Id, "OpeningNarration.txt", narration, cancellationToken);
        await SendEventAsync(state.Id, "StepCompleted", new { tournamentId = state.Id, matchId = string.Empty, stepId = "OPENING_NARRATION", actor = state.Setup.HostName, result = new { narration } }, cancellationToken);
    }

    private async Task RunChampionNarrationAsync(TournamentState state, TournamentChart chart, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(await fileStore.GetTournamentNarrationAsync(state.Id, "ChampionNarration.txt", cancellationToken)))
        {
            return;
        }

        var path = chart.Rounds
            .SelectMany(round => round.Matches.Select(match => (round.Round, Match: match)))
            .Where(item => item.Match.Status == MatchStatus.done && item.Match.Winner is not null &&
                           item.Match.A != "BYE" && item.Match.B != "BYE" &&
                           (item.Match.A == chart.Champion || item.Match.B == chart.Champion))
            .Select(item => new ChampionMatchPath(
                item.Round,
                item.Match.A == chart.Champion ? item.Match.B : item.Match.A,
                item.Match.Aggregates.GetValueOrDefault(chart.Champion!),
                item.Match.Winner == chart.Champion))
            .ToArray();
        var prompt = PromptBuilder.BuildHostChampion(new HostChampionContext(
            state.Setup.HostName,
            state.Setup.Topic,
            chart.Champion!,
            path));
        _currentMatchId = string.Empty;
        _currentStepId = "CHAMPION_NARRATION";
        _currentRound = 0;
        await SendEventAsync(state.Id, "StepStarted", new
        {
            tournamentId = state.Id,
            round = 0,
            matchId = string.Empty,
            stepId = "CHAMPION_NARRATION",
            actor = state.Setup.HostName,
            actorRole = "host",
            label = "CHAMPION_NARRATION"
        }, cancellationToken);
        var narration = await CallStreamAsync(
            "host",
            state.Setup.HostName,
            "CHAMPION_NARRATION",
            _ollamaOptions.Models.Host,
            prompt,
            _ollamaOptions.Temperatures.Narration,
            text => string.IsNullOrWhiteSpace(text) ? "Narration must not be empty." : null,
            cancellationToken);
        await fileStore.WriteTournamentNarrationAsync(state.Id, "ChampionNarration.txt", narration, cancellationToken);
        await SendEventAsync(state.Id, "StepCompleted", new { tournamentId = state.Id, matchId = string.Empty, stepId = "CHAMPION_NARRATION", actor = state.Setup.HostName, result = new { narration } }, cancellationToken);
    }

    private async Task RunMatchAsync(
        TournamentState state,
        TournamentChart chart,
        BracketRound round,
        BracketMatch match,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(match.A) || string.IsNullOrWhiteSpace(match.B) ||
            match.A.StartsWith("WINNER:", StringComparison.Ordinal) || match.A.StartsWith("STANDING:", StringComparison.Ordinal) ||
            match.B.StartsWith("WINNER:", StringComparison.Ordinal) || match.B.StartsWith("STANDING:", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Match '{match.Id}' still contains unresolved slots.");
        }

        match.Status = MatchStatus.running;
        EnsureSteps(state, match);
        await fileStore.WriteTournamentChartAsync(state.Id, chart, cancellationToken);

        var stipulation = EffectiveStipulation(state.Setup.GlobalStipulation, round.Stipulation);
        var introPrompt = PromptBuilder.BuildHostMatchIntro(new HostMatchIntroContext(
            state.Setup.HostName, state.Setup.Topic, round.Round, match.A, match.B, stipulation));
        await RunStepAsync(state.Id, chart, match, "MATCH_INTRO", async () =>
        {
            var intro = await CallStreamAsync(
                "host", state.Setup.HostName, "MATCH_INTRO", _ollamaOptions.Models.Host,
                introPrompt, _ollamaOptions.Temperatures.Narration,
                text => string.IsNullOrWhiteSpace(text) ? "Narration must not be empty." : null,
                cancellationToken);
            await fileStore.WriteMatchNarrationSectionAsync(state.Id, round.Round, match.Id, "MATCH_INTRO", intro, cancellationToken);
        }, cancellationToken);

        await RunStepAsync(state.Id, chart, match, "COIN_FLIP", async () =>
        {
            if (match.FirstPlayer != match.A && match.FirstPlayer != match.B)
            {
                match.FirstPlayer = Random.Shared.Next(2) == 0 ? match.A : match.B;
            }

            await fileStore.WriteTournamentChartAsync(state.Id, chart, cancellationToken);
        }, cancellationToken);

        var secondPlayer = match.FirstPlayer == match.A ? match.B : match.A;
        var firstEntry = await fileStore.GetMatchEntryAsync(state.Id, round.Round, match.Id, match.FirstPlayer!, cancellationToken);
        await RunStepAsync(state.Id, chart, match, "ENTRY_P1", async () =>
        {
            var entry = await GenerateEntryAsync(state, round, match, match.FirstPlayer!, 1, null, cancellationToken);
            await fileStore.WriteMatchEntryAsync(state.Id, round.Round, match.Id, match.FirstPlayer!, entry, cancellationToken);
        }, cancellationToken);
        firstEntry = await fileStore.GetMatchEntryAsync(state.Id, round.Round, match.Id, match.FirstPlayer!, cancellationToken);
        if (firstEntry is null)
        {
            throw new InvalidOperationException($"Entry for '{match.FirstPlayer}' was not persisted.");
        }

        await RunStepAsync(state.Id, chart, match, "ENTRY_P2", async () =>
        {
            var entry = await GenerateEntryAsync(state, round, match, secondPlayer, 2, firstEntry, cancellationToken);
            await fileStore.WriteMatchEntryAsync(state.Id, round.Round, match.Id, secondPlayer, entry, cancellationToken);
        }, cancellationToken);

        var secondEntry = await fileStore.GetMatchEntryAsync(state.Id, round.Round, match.Id, secondPlayer, cancellationToken)
            ?? throw new InvalidOperationException($"Entry for '{secondPlayer}' was not persisted.");
        var entryByPlayer = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [match.FirstPlayer!] = firstEntry,
            [secondPlayer] = secondEntry
        };
        var scores = await fileStore.GetMatchScoresAsync(state.Id, round.Round, match.Id, cancellationToken)
            ?? new MatchScoresFile { MatchId = match.Id, Round = round.Round, FirstPlayer = match.FirstPlayer! };
        if (string.IsNullOrWhiteSpace(scores.LabelMapping.Entry1) || string.IsNullOrWhiteSpace(scores.LabelMapping.Entry2))
        {
            scores.LabelMapping = Random.Shared.Next(2) == 0
                ? new EntryLabelMapping { Entry1 = match.A, Entry2 = match.B }
                : new EntryLabelMapping { Entry1 = match.B, Entry2 = match.A };
            scores.Aggregation = state.Setup.Aggregation;
            await fileStore.WriteMatchScoresAsync(state.Id, round.Round, match.Id, scores, cancellationToken);
        }

        var entry1 = entryByPlayer[scores.LabelMapping.Entry1];
        var entry2 = entryByPlayer[scores.LabelMapping.Entry2];
        foreach (var judge in state.Setup.Judges)
        {
            var stepId = $"JUDGE_SCORE:{judge.Name}";
            await RunStepAsync(state.Id, chart, match, stepId, async () =>
            {
                var allJudgeNotes = await fileStore.GetJudgeNotesAsync(state.Id, cancellationToken);
                var prompt = PromptBuilder.BuildJudgeScoring(
                    judge,
                    state.Setup.Topic,
                    state.Setup.TopicDescription,
                    LessonNotesManager.GetJudgeNotesForPrompt(allJudgeNotes, judge.Name),
                    state.Setup.GlobalStipulation,
                    round.Stipulation,
                    entry1,
                    entry2);
                var result = await CallJsonAsync(
                    "judge", judge.Name, stepId, _ollamaOptions.Models.Judge, prompt,
                    _ollamaOptions.Temperatures.Judge,
                    _ollamaOptions.MaxRetries,
                    JsonReplyValidator.ValidateJudgeScore,
                    json => TruncateScoreReply(json),
                    cancellationToken);
                var playerScores = new Dictionary<string, JudgeScore>(StringComparer.Ordinal)
                {
                    [scores.LabelMapping.Entry1] = result.Entry1,
                    [scores.LabelMapping.Entry2] = result.Entry2
                };
                ReplaceJudgeScores(scores, judge.Name, playerScores);
                await fileStore.WriteMatchScoresAsync(state.Id, round.Round, match.Id, scores, cancellationToken);
            }, cancellationToken);
        }

        await RunStepAsync(state.Id, chart, match, "AGGREGATE", async () =>
        {
            var aggregation = Enum.Parse<AggregationType>(state.Setup.Aggregation, ignoreCase: false);
            var aggregateA = Aggregator.Aggregate(aggregation, scores.Judges.Select(judge => judge.Scores[match.A].Score).ToArray());
            var aggregateB = Aggregator.Aggregate(aggregation, scores.Judges.Select(judge => judge.Scores[match.B].Score).ToArray());
            scores.Aggregation = state.Setup.Aggregation;
            scores.Aggregates = new Dictionary<string, decimal>(StringComparer.Ordinal)
            {
                [match.A] = aggregateA,
                [match.B] = aggregateB
            };
            scores.Tie = Aggregator.Compare(aggregateA, aggregateB) == 0;
            if (scores.Tie)
            {
                foreach (var judge in state.Setup.Judges)
                {
                    EnsureStep(match, $"TIE_VOTE:{judge.Name}");
                }
            }
            else
            {
                scores.Winner = aggregateA > aggregateB ? match.A : match.B;
            }

            await fileStore.WriteMatchScoresAsync(state.Id, round.Round, match.Id, scores, cancellationToken);
            match.Aggregates = new Dictionary<string, decimal>(scores.Aggregates, StringComparer.Ordinal);
            match.TieVote = scores.Tie;
            match.Winner = scores.Winner;
            await fileStore.WriteTournamentChartAsync(state.Id, chart, cancellationToken);
        }, cancellationToken);

        if (scores.Tie)
        {
            foreach (var judge in state.Setup.Judges)
            {
                var stepId = $"TIE_VOTE:{judge.Name}";
                await RunStepAsync(state.Id, chart, match, stepId, async () =>
                {
                    var notes = await fileStore.GetJudgeNotesAsync(state.Id, cancellationToken);
                    var mapping = Random.Shared.Next(2) == 0
                        ? new LabelMapping(match.A, match.B)
                        : new LabelMapping(match.B, match.A);
                    var prompt = PromptBuilder.BuildTieVote(
                        judge,
                        state.Setup.Topic,
                        state.Setup.TopicDescription,
                        LessonNotesManager.GetJudgeNotesForPrompt(notes, judge.Name),
                        state.Setup.GlobalStipulation,
                        round.Stipulation,
                        entryByPlayer[mapping.Entry1Player],
                        entryByPlayer[mapping.Entry2Player]);
                    var vote = await CallJsonAsync(
                        "judge", judge.Name, stepId, _ollamaOptions.Models.Judge, prompt,
                        _ollamaOptions.Temperatures.Judge,
                        _ollamaOptions.MaxRetries,
                        JsonReplyValidator.ValidateTieVote,
                        json => TruncateTieVoteReply(json),
                        cancellationToken);
                    var winner = vote.Winner == 1 ? mapping.Entry1Player : mapping.Entry2Player;
                    ReplaceTieVote(scores, new TieVoteRecord(judge.Name, winner, vote.Reason));
                    await fileStore.WriteMatchScoresAsync(state.Id, round.Round, match.Id, scores, cancellationToken);
                }, cancellationToken);
            }

            scores.Winner = TieVoteCounter.CountWinner(scores.TieVotes.Select(vote => vote.Winner), match.A, match.B);
            await fileStore.WriteMatchScoresAsync(state.Id, round.Round, match.Id, scores, cancellationToken);
        }

        if (scores.Winner is null || !scores.Aggregates.ContainsKey(match.A) || !scores.Aggregates.ContainsKey(match.B))
        {
            throw new InvalidOperationException($"Match '{match.Id}' does not have a persisted result.");
        }

        match.Winner = scores.Winner;
        match.Aggregates = new Dictionary<string, decimal>(scores.Aggregates, StringComparer.Ordinal);
        match.TieVote = scores.Tie;
        await fileStore.WriteTournamentChartAsync(state.Id, chart, cancellationToken);

        var resultPrompt = PromptBuilder.BuildHostResult(new HostResultContext(
            state.Setup.HostName,
            state.Setup.Topic,
            scores.Winner,
            scores.Winner == match.A ? match.B : match.A,
            scores.Aggregates[scores.Winner],
            scores.Aggregates[scores.Winner == match.A ? match.B : match.A],
            scores.Tie));
        await RunStepAsync(state.Id, chart, match, "RESULT_NARRATION", async () =>
        {
            var narration = await CallStreamAsync(
                "host", state.Setup.HostName, "RESULT_NARRATION", _ollamaOptions.Models.Host,
                resultPrompt, _ollamaOptions.Temperatures.Narration,
                text => string.IsNullOrWhiteSpace(text) || !text.Contains(scores.Winner, StringComparison.OrdinalIgnoreCase)
                    ? $"Narration must name the winner '{scores.Winner}'."
                    : null,
                cancellationToken,
                fallback: $"{scores.Winner} wins with an aggregate score of {scores.Aggregates[scores.Winner]:0.##}.");
            await fileStore.WriteMatchNarrationSectionAsync(state.Id, round.Round, match.Id, "RESULT_NARRATION", narration, cancellationToken);
        }, cancellationToken);

        await RunLessonsAsync(state, round, match, scores, entryByPlayer, cancellationToken);
        await UpdateTopicStatsAsync(state, round, match, scores, cancellationToken);
        match.Status = MatchStatus.done;
        await fileStore.WriteTournamentChartAsync(state.Id, chart, cancellationToken);
    }

    private async Task<string> GenerateEntryAsync(
        TournamentState state,
        BracketRound round,
        BracketMatch match,
        string playerName,
        int playerNumber,
        string? firstPlayerEntry,
        CancellationToken cancellationToken)
    {
        var setupPlayer = state.Setup.Players.First(player =>
            string.Equals(player.Name, playerName, StringComparison.OrdinalIgnoreCase));
        var player = ToPlayer(setupPlayer);
        var working = await fileStore.GetWorkingPlayersAsync(state.Id, cancellationToken);
        var savedPlayer = working.Players.FirstOrDefault(item =>
            string.Equals(item.Name, playerName, StringComparison.OrdinalIgnoreCase));
        if (savedPlayer is not null)
        {
            player.LessonNotes = savedPlayer.LessonNotes;
        }

        var prompt = PromptBuilder.BuildPlayerEntry(
            player,
            state.Setup.Topic,
            state.Setup.TopicDescription,
            state.Setup.MaxWords,
            state.Setup.Judges.Select(judge => judge.Name).ToArray(),
            state.Setup.GlobalStipulation,
            round.Stipulation,
            playerNumber,
            firstPlayerEntry);
        return await CallStreamAsync(
            "player", playerName, playerNumber == 1 ? "ENTRY_P1" : "ENTRY_P2", _ollamaOptions.Models.Player,
            prompt, _ollamaOptions.Temperatures.Player,
            text =>
            {
                var entry = ReplyCleaner.CleanEntry(text);
                return string.IsNullOrWhiteSpace(entry)
                    ? "Entry must not be empty."
                    : WordCounter.Count(entry) > state.Setup.MaxWords
                        ? $"Entry must be {state.Setup.MaxWords} words or fewer."
                        : null;
            },
            cancellationToken);
    }

    private async Task RunLessonsAsync(
        TournamentState state,
        BracketRound round,
        BracketMatch match,
        MatchScoresFile scores,
        IReadOnlyDictionary<string, string> entryByPlayer,
        CancellationToken cancellationToken)
    {
        var playerA = match.A;
        var playerB = match.B;
        var entry1Player = scores.LabelMapping.Entry1;
        var entry2Player = scores.LabelMapping.Entry2;
        var entry1 = entryByPlayer[entry1Player];
        var entry2 = entryByPlayer[entry2Player];

        foreach (var judge in state.Setup.Judges)
        {
            var stepId = $"JUDGE_LESSONS:{judge.Name}";
            await RunStepAsync(state.Id, state.Chart!, match, stepId, async () =>
            {
                var judgeNotes = await fileStore.GetJudgeNotesAsync(state.Id, cancellationToken);
                judgeNotes.TryGetValue(judge.Name, out var current);
                current ??= [];
                var ownScore = scores.Judges.First(item => item.Judge == judge.Name).Scores;
                var prompt = PromptBuilder.BuildJudgeLessonUpdate(judge, state.Setup.Topic, new JudgeLessonContext(
                    current,
                    ownScore[entry1Player].Score,
                    ownScore[entry1Player].Reason,
                    ownScore[entry2Player].Score,
                    ownScore[entry2Player].Reason,
                    scores.Winner == entry1Player ? 1 : 2));
                var validation = (string json) => JsonReplyValidator.ValidateJudgeLessons(json, current.Count, _notesOptions, logger);
                var outcome = await TryCallLessonJsonAsync(
                    judge.Name,
                    stepId,
                    _ollamaOptions.Models.Judge,
                    prompt,
                    validation,
                    cancellationToken);
                if (outcome.Value is not null)
                {
                    judgeNotes[judge.Name] = _lessonNotesManager.ApplyJudgeLessons(current, outcome.Value);
                }

                await fileStore.WriteJudgeNotesAsync(state.Id, judgeNotes, cancellationToken);
                await LogLessonUpdateAsync(
                    state.Id, judge.Name, stepId, _ollamaOptions.Models.Judge,
                    outcome.AcceptedItems, outcome.DroppedItems, judgeNotes[judge.Name].Count, outcome.Error, cancellationToken);
            }, cancellationToken);
        }

        foreach (var playerSnapshot in state.Setup.Players)
        {
            var stepId = $"PLAYER_LESSONS:{playerSnapshot.Name}";
            await RunStepAsync(state.Id, state.Chart!, match, stepId, async () =>
            {
                var working = await fileStore.GetWorkingPlayersAsync(state.Id, cancellationToken);
                var player = working.Players.First(item =>
                    string.Equals(item.Name, playerSnapshot.Name, StringComparison.OrdinalIgnoreCase));
                var current = player.LessonNotes.TryGetValue(state.Setup.Topic, out var currentNotes)
                    ? currentNotes
                    : new PlayerTopicNotes();
                var currentScopes = GetLessonScopes(current, state.Setup.Judges.Select(judge => judge.Name).ToArray());
                var scoringContext = scores.Judges.Select(judgeScore =>
                {
                    var scoreA = judgeScore.Scores[playerA];
                    var scoreB = judgeScore.Scores[playerB];
                    return new PlayerJudgeScoreContext(judgeScore.Judge, scoreA.Score, scoreA.Reason, scoreB.Score, scoreB.Reason);
                }).ToArray();
                var prompt = PromptBuilder.BuildPlayerLessonUpdate(new PlayerLessonContext(
                    ToPlayer(playerSnapshot),
                    state.Setup.Topic,
                    state.Setup.Judges.Select(judge => judge.Name).ToArray(),
                    current,
                    playerSnapshot.Name == playerA || playerSnapshot.Name == playerB,
                    playerA,
                    entryByPlayer[playerA],
                    playerB,
                    entryByPlayer[playerB],
                    scoringContext,
                    scores.Winner!));
                var validation = (string json) => JsonReplyValidator.ValidatePlayerLessons(
                    json,
                    currentScopes,
                    state.Setup.Judges.Select(judge => judge.Name).ToArray(),
                    _notesOptions,
                    logger);
                var outcome = await TryCallLessonJsonAsync(
                    playerSnapshot.Name,
                    stepId,
                    _ollamaOptions.Models.Player,
                    prompt,
                    validation,
                    cancellationToken);
                if (outcome.Value is not null)
                {
                    player.LessonNotes[state.Setup.Topic] = _lessonNotesManager.ApplyPlayerLessons(
                        current,
                        outcome.Value,
                        state.Setup.Judges.Select(judge => judge.Name).ToArray());
                }

                await fileStore.WriteWorkingPlayersAsync(state.Id, working, cancellationToken);
                var storedCount = player.LessonNotes.TryGetValue(state.Setup.Topic, out var savedNotes)
                    ? savedNotes.General.Count + savedNotes.JudgeSpecific.Values.Sum(value => value.Count)
                    : 0;
                await LogLessonUpdateAsync(
                    state.Id, playerSnapshot.Name, stepId, _ollamaOptions.Models.Player,
                    outcome.AcceptedItems, outcome.DroppedItems, storedCount, outcome.Error, cancellationToken);
            }, cancellationToken);
        }
    }

    private async Task UpdateTopicStatsAsync(
        TournamentState state,
        BracketRound round,
        BracketMatch match,
        MatchScoresFile scores,
        CancellationToken cancellationToken)
    {
        var working = await fileStore.GetWorkingPlayersAsync(state.Id, cancellationToken);
        foreach (var (playerName, opponent) in new[] { (match.A, match.B), (match.B, match.A) })
        {
            var player = working.Players.First(item =>
                string.Equals(item.Name, playerName, StringComparison.OrdinalIgnoreCase));
            if (!player.TopicStats.TryGetValue(state.Setup.Topic, out var stats))
            {
                stats = [];
                player.TopicStats[state.Setup.Topic] = stats;
            }

            var existing = stats.FirstOrDefault(stat => stat.TournamentId == state.Id && stat.MatchId == match.Id);
            var stat = existing ?? new PlayerTopicStat { TournamentId = state.Id, MatchId = match.Id };
            stat.Round = round.Round;
            stat.Opponent = opponent;
            stat.Score = scores.Aggregates[playerName];
            stat.Won = scores.Winner == playerName;
            if (existing is null)
            {
                stats.Add(stat);
            }
        }

        await fileStore.WriteWorkingPlayersAsync(state.Id, working, cancellationToken);
    }

    private async Task RunStepAsync(
        string tournamentId,
        TournamentChart chart,
        BracketMatch match,
        string stepId,
        Func<Task> action,
        CancellationToken cancellationToken)
    {
        var step = EnsureStep(match, stepId);
        if (step.Status == StepStatus.done)
        {
            return;
        }

        _currentMatchId = match.Id;
        _currentStepId = stepId;
        _currentRound = chart.Rounds.FirstOrDefault(round => round.Matches.Contains(match))?.Round ?? 0;
        step.Status = StepStatus.running;
        await fileStore.WriteTournamentChartAsync(tournamentId, chart, cancellationToken);
        var (actor, actorRole) = GetStepActor(stepId, match);
        await SendEventAsync(tournamentId, "StepStarted", new
        {
            tournamentId,
            round = _currentRound,
            matchId = match.Id,
            stepId,
            actor,
            actorRole,
            label = stepId
        }, cancellationToken);
        try
        {
            await action();
            step.Status = StepStatus.done;
            await fileStore.WriteTournamentChartAsync(tournamentId, chart, cancellationToken);
            var result = await GetStepResultAsync(tournamentId, chart, match, stepId, cancellationToken);
            await SendEventAsync(tournamentId, "StepCompleted", new { tournamentId, matchId = match.Id, stepId, actor, result }, cancellationToken);
        }
        catch
        {
            step.Status = StepStatus.failed;
            await fileStore.WriteTournamentChartAsync(tournamentId, chart, CancellationToken.None);
            throw;
        }
    }

    private (string Actor, string ActorRole) GetStepActor(string stepId, BracketMatch match)
    {
        if (stepId.StartsWith("JUDGE_SCORE:", StringComparison.Ordinal) ||
            stepId.StartsWith("TIE_VOTE:", StringComparison.Ordinal) ||
            stepId.StartsWith("JUDGE_LESSONS:", StringComparison.Ordinal))
        {
            return (stepId[(stepId.IndexOf(':') + 1)..], "judge");
        }

        if (stepId.StartsWith("PLAYER_LESSONS:", StringComparison.Ordinal))
        {
            return (stepId["PLAYER_LESSONS:".Length..], "player");
        }

        if (stepId == "ENTRY_P1")
        {
            return (match.FirstPlayer ?? match.A, "player");
        }

        if (stepId == "ENTRY_P2")
        {
            return (match.FirstPlayer == match.A ? match.B : match.A, "player");
        }

        return (_currentHostName ?? "Host", stepId == "COIN_FLIP" || stepId == "AGGREGATE" ? "system" : "host");
    }

    private async Task<object?> GetStepResultAsync(
        string tournamentId,
        TournamentChart chart,
        BracketMatch match,
        string stepId,
        CancellationToken cancellationToken)
    {
        if (stepId.StartsWith("JUDGE_SCORE:", StringComparison.Ordinal) || stepId.StartsWith("TIE_VOTE:", StringComparison.Ordinal))
        {
            var round = chart.Rounds.First(item => item.Matches.Contains(match)).Round;
            var scores = await fileStore.GetMatchScoresAsync(tournamentId, round, match.Id, cancellationToken);
            var actor = stepId[(stepId.IndexOf(':') + 1)..];
            if (stepId.StartsWith("JUDGE_SCORE:", StringComparison.Ordinal))
            {
                var judge = scores?.Judges.FirstOrDefault(item => item.Judge == actor);
                return judge is null
                    ? null
                    : new { scores = judge.Scores.ToDictionary(item => item.Key, item => new { score = item.Value.Score, reason = item.Value.Reason }) };
            }

            var vote = scores?.TieVotes.FirstOrDefault(item => item.Judge == actor);
            return vote is null ? null : new { winner = vote.Winner, reason = vote.Reason };
        }

        return new { status = "completed" };
    }

    private static void EnsureSteps(TournamentState state, BracketMatch match)
    {
        foreach (var stepId in new[] { "MATCH_INTRO", "COIN_FLIP", "ENTRY_P1", "ENTRY_P2" })
        {
            EnsureStep(match, stepId);
        }

        foreach (var judge in state.Setup.Judges)
        {
            EnsureStep(match, $"JUDGE_SCORE:{judge.Name}");
        }

        EnsureStep(match, "AGGREGATE");
        EnsureStep(match, "RESULT_NARRATION");
        foreach (var judge in state.Setup.Judges)
        {
            EnsureStep(match, $"JUDGE_LESSONS:{judge.Name}");
        }

        foreach (var player in state.Setup.Players)
        {
            EnsureStep(match, $"PLAYER_LESSONS:{player.Name}");
        }
    }

    private static TournamentStep EnsureStep(BracketMatch match, string stepId)
    {
        var step = match.Steps.FirstOrDefault(item => item.StepId == stepId);
        if (step is not null)
        {
            return step;
        }

        step = new TournamentStep { StepId = stepId };
        match.Steps.Add(step);
        return step;
    }

    private async Task<string> CallStreamAsync(
        string role,
        string actor,
        string stepId,
        string model,
        PromptPair prompt,
        decimal temperature,
        Func<string, string?> validate,
        CancellationToken cancellationToken,
        string? fallback = null)
    {
        var feedback = string.Empty;
        var lastResponse = string.Empty;
        var lastError = "No response was received.";
        for (var attempt = 1; attempt <= _ollamaOptions.MaxRetries + 1; attempt++)
        {
            var response = new StringBuilder();
            var stopwatch = Stopwatch.StartNew();
            try
            {
                await foreach (var chunk in ollama.ChatStreamAsync(
                                   model, prompt.System, prompt.User + feedback, temperature, cancellationToken))
                {
                    response.Append(chunk);
                    if ((role is "player" or "host") && _currentTournamentId is { } tournamentId)
                    {
                        await SendEventAsync(tournamentId, "TextDelta", new
                        {
                            tournamentId,
                            matchId = _currentMatchId ?? string.Empty,
                            stepId,
                            actor,
                            text = chunk
                        }, cancellationToken);
                    }
                }

                lastResponse = ReplyCleaner.CleanEntry(response.ToString());
                lastError = validate(lastResponse) ?? string.Empty;
                await LogCallAsync(role, actor, stepId, attempt, model, prompt, feedback, lastResponse, stopwatch, lastError, cancellationToken);
                if (string.IsNullOrEmpty(lastError))
                {
                    return lastResponse;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                lastResponse = response.ToString();
                lastError = exception.Message;
                await LogCallAsync(role, actor, stepId, attempt, model, prompt, feedback, lastResponse, stopwatch, $"call failed: {lastError}", cancellationToken);
            }

            feedback = $"\n\nYour previous response was invalid: {lastError} Please correct it and provide only the requested output.";
            if (attempt <= _ollamaOptions.MaxRetries)
            {
                await SendRetryingAsync(stepId, actor, attempt, lastError, cancellationToken);
            }
        }

        if (fallback is not null)
        {
            return fallback;
        }

        throw new InvalidOperationException($"{stepId} failed after retries: {lastError}");
    }

    private async Task<T> CallJsonAsync<T>(
        string role,
        string actor,
        string stepId,
        string model,
        PromptPair prompt,
        decimal temperature,
        int maxRetries,
        Func<string, JsonValidationResult<T>> validate,
        Func<string, T?>? fallback,
        CancellationToken cancellationToken)
        where T : class
    {
        var feedback = string.Empty;
        var lastResponse = string.Empty;
        var lastError = "No response was received.";
        for (var attempt = 1; attempt <= maxRetries + 1; attempt++)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                lastResponse = await ollama.ChatJsonAsync(
                    model, prompt.System, prompt.User + feedback, temperature, cancellationToken);
                var validation = validate(lastResponse);
                lastError = validation.Error ?? string.Empty;
                await LogCallAsync(role, actor, stepId, attempt, model, prompt, feedback, lastResponse, stopwatch, lastError, cancellationToken);
                if (validation.IsValid)
                {
                    return validation.Value!;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                lastError = exception.Message;
                await LogCallAsync(role, actor, stepId, attempt, model, prompt, feedback, lastResponse, stopwatch, $"call failed: {lastError}", cancellationToken);
            }

            feedback = $"\n\nYour previous response was invalid: {lastError} Please correct it and reply with JSON only.";
            if (attempt <= maxRetries)
            {
                await SendRetryingAsync(stepId, actor, attempt, lastError, cancellationToken);
            }
        }

        var recovered = fallback?.Invoke(lastResponse);
        if (recovered is not null)
        {
            return recovered;
        }

        throw new InvalidOperationException($"{stepId} failed after retries: {lastError}");
    }

    private async Task<LessonCallOutcome<T>> TryCallLessonJsonAsync<T>(
        string actor,
        string stepId,
        string model,
        PromptPair prompt,
        Func<string, JsonValidationResult<T>> validate,
        CancellationToken cancellationToken)
        where T : class
    {
        var feedback = string.Empty;
        var lastError = "No response was received.";
        var lastAccepted = 0;
        var lastDropped = 0;
        for (var attempt = 1; attempt <= _ollamaOptions.MaxRetries + 1; attempt++)
        {
            var stopwatch = Stopwatch.StartNew();
            var response = string.Empty;
            try
            {
                response = await ollama.ChatJsonAsync(
                    model, prompt.System, prompt.User + feedback, _ollamaOptions.Temperatures.Lessons, cancellationToken);
                var validation = validate(response);
                lastError = validation.Error ?? string.Empty;
                lastAccepted = validation.AcceptedItems;
                lastDropped = validation.DroppedItems;
                await LogCallAsync("lessons", actor, stepId, attempt, model, prompt, feedback, response, stopwatch, lastError, cancellationToken);
                if (validation.IsValid)
                {
                    return new LessonCallOutcome<T>(validation.Value, lastAccepted, lastDropped, null);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                lastError = exception.Message;
                await LogCallAsync("lessons", actor, stepId, attempt, model, prompt, feedback, response, stopwatch, $"call failed: {lastError}", cancellationToken);
                var callFailure = $"{stepId} could not be processed: {lastError}";
                logger?.LogWarning("Skipping lesson update for {Actor} at {StepId}: {Reason}", actor, stepId, callFailure);
                return new LessonCallOutcome<T>(null, lastAccepted, lastDropped, callFailure);
            }

            feedback = $"\n\nYour previous response was invalid: {lastError} Please correct it and reply with JSON only.";
            if (attempt <= _ollamaOptions.MaxRetries)
            {
                await SendRetryingAsync(stepId, actor, attempt, lastError, cancellationToken);
            }
        }

        var reason = $"{stepId} failed after retries: {lastError}";
        logger?.LogWarning("Skipping lesson update for {Actor} at {StepId} after retries: {Reason}", actor, stepId, reason);
        return new LessonCallOutcome<T>(null, lastAccepted, lastDropped, reason);
    }

    private Task LogLessonUpdateAsync(
        string tournamentId,
        string actor,
        string stepId,
        string model,
        int accepted,
        int dropped,
        int storedNoteCount,
        string? skippedReason,
        CancellationToken cancellationToken) =>
        callLogger.LogAsync(tournamentId, new CallLogEntry(
            "lessons", actor, stepId, 0, model, string.Empty, string.Empty, 0,
            skippedReason is null ? "lesson update stored" : $"lesson update skipped: {skippedReason}",
            accepted, dropped, storedNoteCount), cancellationToken);

    private sealed record LessonCallOutcome<T>(T? Value, int AcceptedItems, int DroppedItems, string? Error)
        where T : class;

    private async Task LogCallAsync(
        string role,
        string actor,
        string stepId,
        int attempt,
        string model,
        PromptPair prompt,
        string feedback,
        string response,
        Stopwatch stopwatch,
        string validation,
        CancellationToken cancellationToken)
    {
        stopwatch.Stop();
        await callLogger.LogAsync(
            _currentTournamentId ?? throw new InvalidOperationException("No tournament call-log context is active."),
            new CallLogEntry(role, actor, stepId, attempt, model, prompt.System + "\n\n" + prompt.User + feedback,
                response, stopwatch.ElapsedMilliseconds, string.IsNullOrEmpty(validation) ? "valid" : validation),
            cancellationToken);
    }

    private string? _currentTournamentId;

    private Task SendRetryingAsync(string stepId, string actor, int attempt, string reason, CancellationToken cancellationToken)
    {
        if (_currentTournamentId is not { } tournamentId)
        {
            return Task.CompletedTask;
        }

        return SendEventAsync(tournamentId, "StepRetrying", new
        {
            tournamentId,
            matchId = _currentMatchId ?? string.Empty,
            stepId,
            actor,
            attempt,
            reason
        }, cancellationToken);
    }

    private async Task SendEventAsync(string tournamentId, string eventName, object payload, CancellationToken cancellationToken)
    {
        if (hubContext is null)
        {
            return;
        }

        await hubContext.Clients.Group(tournamentId).SendAsync(eventName, payload, cancellationToken);
        logger?.LogInformation("SignalR event {EventName} sent for tournament {TournamentId}.", eventName, tournamentId);
    }

    private static JsonValidationResult<JudgeScoreReply> TryTruncateScoreReply(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(ReplyCleaner.StripCodeFences(json));
            var root = document.RootElement;
            var entry1 = ReadScoreWithTruncatedReason(root, "entry1");
            var entry2 = ReadScoreWithTruncatedReason(root, "entry2");
            return entry1 is null || entry2 is null
                ? JsonValidationResult<JudgeScoreReply>.Failure("Scores could not be recovered.")
                : JsonValidationResult<JudgeScoreReply>.Success(new JudgeScoreReply(entry1, entry2));
        }
        catch (JsonException)
        {
            return JsonValidationResult<JudgeScoreReply>.Failure("Scores could not be recovered.");
        }
    }

    private static JudgeScoreReply? TruncateScoreReply(string json)
    {
        var result = TryTruncateScoreReply(json);
        return result.IsValid ? result.Value : null;
    }

    private static JudgeScore? ReadScoreWithTruncatedReason(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var item) || item.ValueKind != JsonValueKind.Object ||
            !item.TryGetProperty("score", out var scoreElement) || !scoreElement.TryGetDecimal(out var score) ||
            score is < 0m or > 10m || decimal.Round(score, 1) != score ||
            !item.TryGetProperty("reason", out var reasonElement) || reasonElement.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var reason = reasonElement.GetString();
        return string.IsNullOrWhiteSpace(reason) ? null : new JudgeScore(score, TruncateWords(reason, 50));
    }

    private static JsonValidationResult<TieVoteReply> TryTruncateTieVoteReply(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(ReplyCleaner.StripCodeFences(json));
            var root = document.RootElement;
            if (!root.TryGetProperty("winner", out var winnerElement) || !winnerElement.TryGetInt32(out var winner) ||
                winner is not (1 or 2) || !root.TryGetProperty("reason", out var reasonElement) ||
                reasonElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(reasonElement.GetString()))
            {
                return JsonValidationResult<TieVoteReply>.Failure("Vote could not be recovered.");
            }

            return JsonValidationResult<TieVoteReply>.Success(new TieVoteReply(winner, TruncateWords(reasonElement.GetString()!, 50)));
        }
        catch (JsonException)
        {
            return JsonValidationResult<TieVoteReply>.Failure("Vote could not be recovered.");
        }
    }

    private static TieVoteReply? TruncateTieVoteReply(string json)
    {
        var result = TryTruncateTieVoteReply(json);
        return result.IsValid ? result.Value : null;
    }

    private StandingsResult CalculateStandings(TournamentState state, TournamentChart chart, bool includeFinal)
    {
        var rounds = includeFinal ? chart.Rounds : chart.Rounds.Take(chart.Rounds.Count - 1);
        var results = rounds
            .SelectMany(round => round.Matches.Select(match => (round.Round, Match: match)))
            .Where(item => item.Match.Status == MatchStatus.done && item.Match.Winner is not null &&
                           item.Match.A != "BYE" && item.Match.B != "BYE")
            .Select(item => new MatchResult(
                item.Match.A,
                item.Match.B,
                item.Match.Winner!,
                item.Match.Aggregates[item.Match.A],
                item.Match.Aggregates[item.Match.B]))
            .ToArray();
        return StandingsCalculator.Calculate(state.Setup.Players.Select(player => player.Name).ToArray(), results);
    }

    private static void ReplaceJudgeScores(MatchScoresFile scores, string judge, Dictionary<string, JudgeScore> playerScores)
    {
        var existing = scores.Judges.FirstOrDefault(item => item.Judge == judge);
        if (existing is null)
        {
            scores.Judges.Add(new JudgeMatchScores { Judge = judge, Scores = playerScores });
        }
        else
        {
            existing.Scores = playerScores;
        }
    }

    private static void ReplaceTieVote(MatchScoresFile scores, TieVoteRecord vote)
    {
        var index = scores.TieVotes.FindIndex(item => item.Judge == vote.Judge);
        if (index < 0)
        {
            scores.TieVotes.Add(vote);
        }
        else
        {
            scores.TieVotes[index] = vote;
        }
    }

    private static Dictionary<string, IReadOnlyCollection<string>> GetLessonScopes(
        PlayerTopicNotes notes,
        IReadOnlyCollection<string> panelJudges)
    {
        var result = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal)
        {
            ["general"] = notes.General
        };
        foreach (var judge in panelJudges)
        {
            result[judge] = notes.JudgeSpecific.TryGetValue(judge, out var judgeNotes) ? judgeNotes : [];
        }

        return result;
    }

    private static Player ToPlayer(TournamentPlayerSnapshot player) => new()
    {
        Name = player.Name,
        Persona = player.Persona,
        Taste = player.Taste,
        StrongTopics = [.. player.StrongTopics]
    };

    private static string EffectiveStipulation(string global, string round) =>
        string.Join(" ", new[] { global, round }.Where(value => !string.IsNullOrWhiteSpace(value)));

    private static string TruncateWords(string text, int maxWords)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= maxWords ? text.Trim() : string.Join(" ", words.Take(maxWords));
    }
}
