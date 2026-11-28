using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Bracket;
using FaceOff_Backend.Services.Notes;
using FaceOff_Backend.Services.Scoring;
using FaceOff_Backend.Services.Validation;
using Xunit;

namespace FaceOff.Tests;

public sealed class PureLogicTests
{
    [Theory]
    [InlineData(AggregationType.average, 2.00)]
    [InlineData(AggregationType.sum, 6.00)]
    [InlineData(AggregationType.highest, 3.00)]
    [InlineData(AggregationType.median, 2.00)]
    [InlineData(AggregationType.trimmed_average, 2.00)]
    public void Aggregator_AppliesEveryAggregation(AggregationType type, decimal expected)
    {
        Assert.Equal(expected, Aggregator.Aggregate(type, [1m, 2m, 3m]));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    public void Median_UsesMiddleScoreForOddPanels(int judgeCount)
    {
        var scores = Enumerable.Range(1, judgeCount).Select(value => (decimal)value).Reverse().ToArray();
        Assert.Equal((judgeCount + 1) / 2m, Aggregator.Aggregate(AggregationType.median, scores));
    }

    [Fact]
    public void TrimmedAverage_DropsOneHighAndLowScore()
    {
        Assert.Equal(3m, Aggregator.Aggregate(AggregationType.trimmed_average, [10m, 1m, 2m, 3m, 4m]));
        Assert.Equal(3m, Aggregator.Aggregate(AggregationType.trimmed_average, [100m, 1m, 2m, 3m, 4m, 5m, 0m]));
    }

    [Fact]
    public void Aggregator_RoundsToTwoDecimalsBeforeComparison()
    {
        Assert.Equal(1.03m, Aggregator.Aggregate(AggregationType.average, [1.01m, 1.02m, 1.05m]));
        Assert.Equal(0, Aggregator.Compare(7.801m, 7.804m));
        Assert.True(Aggregator.Compare(7.801m, 7.806m) < 0);
    }

    [Fact]
    public void Aggregator_RejectsInvalidInput()
    {
        Assert.Throws<ArgumentException>(() => Aggregator.Aggregate(AggregationType.average, []));
        Assert.Throws<ArgumentException>(() => Aggregator.Aggregate(AggregationType.median, [1m, 2m]));
        Assert.Throws<ArgumentException>(() => Aggregator.Aggregate(AggregationType.trimmed_average, [1m, 2m]));
    }

    [Fact]
    public void TieVoteCounter_MapsFreshEntryLabelsBackToPlayers()
    {
        var winner = TieVoteCounter.CountWinner([2, 1, 2], new LabelMapping("Blaze", "Nova"));
        Assert.Equal("Nova", winner);
        Assert.Equal("Nova", TieVoteCounter.CountWinner(["Nova", "Blaze", "Nova"], "Blaze", "Nova"));
    }

    [Fact]
    public void TieVoteCounter_RequiresOddPanelAndValidLabels()
    {
        Assert.Throws<ArgumentException>(() => TieVoteCounter.CountWinner([1, 2], new LabelMapping("A", "B")));
        Assert.Throws<ArgumentOutOfRangeException>(() => TieVoteCounter.CountWinner([1, 3, 2], new LabelMapping("A", "B")));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(13)]
    [InlineData(16)]
    public void KnockoutBracket_ContainsEveryPlayerAndExpectedByes(int playerCount)
    {
        var players = Enumerable.Range(1, playerCount).Select(index => $"P{index}").ToArray();
        var builder = new BracketBuilder();
        var chart = builder.Build(TournamentStructure.knockout, players, "Knockout format", new Random(12));
        var bracketSize = 1;
        while (bracketSize < playerCount)
        {
            bracketSize *= 2;
        }

        Assert.Empty(BracketBuilder.Validate(chart, players));
        Assert.Equal(bracketSize / 2, chart.Rounds[0].Matches.Count);
        Assert.Equal(bracketSize - playerCount, chart.Rounds[0].Matches.Count(match => match.B == "BYE"));
        Assert.Single(chart.Rounds[^1].Matches);
        var firstRoundPlayers = chart.Rounds[0].Matches
            .SelectMany(match => new[] { match.A, match.B })
            .Where(slot => players.Contains(slot))
            .OrderBy(slot => slot, StringComparer.Ordinal);
        Assert.Equal(players.OrderBy(slot => slot, StringComparer.Ordinal), firstRoundPlayers);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void RoundRobin_UsesEveryPairOnceAndAddsOddPlayerByes(int playerCount)
    {
        var players = Enumerable.Range(1, playerCount).Select(index => $"P{index}").ToArray();
        var chart = new BracketBuilder().Build(TournamentStructure.round_robin, players, "Round robin");
        var playedMatches = chart.Rounds.SelectMany(round => round.Matches).Where(match => match.B != "BYE").ToArray();

        Assert.Empty(BracketBuilder.Validate(chart, players));
        Assert.Equal(playerCount * (playerCount - 1) / 2, playedMatches.Length);
        Assert.Equal(playerCount % 2 == 0 ? 0 : playerCount, chart.Rounds.SelectMany(round => round.Matches).Count(match => match.B == "BYE"));
        Assert.Equal(playerCount % 2 == 0 ? playerCount - 1 : playerCount, chart.Rounds.Count);
    }

    [Fact]
    public void RoundRobinFinal_UsesStandingsSlotsForSingleFinal()
    {
        var players = new[] { "A", "B", "C", "D" };
        var chart = new BracketBuilder().Build(TournamentStructure.round_robin_final, players, "Round robin with final");
        var final = Assert.Single(chart.Rounds[^1].Matches);
        Assert.Equal("STANDING:1", final.A);
        Assert.Equal("STANDING:2", final.B);
        Assert.Empty(BracketBuilder.Validate(chart, players));
    }

    [Fact]
    public void BracketBuilder_ResolvesWinnerAndStandingSlots()
    {
        var chart = new BracketBuilder().Build(TournamentStructure.knockout, ["A", "B", "C", "D"], "Knockout");
        var firstRound = chart.Rounds[0].Matches;
        firstRound[0].Status = MatchStatus.done;
        firstRound[0].Winner = firstRound[0].A;
        firstRound[1].Status = MatchStatus.done;
        firstRound[1].Winner = firstRound[1].B;

        BracketBuilder.ResolveSlots(chart);

        Assert.Equal(firstRound[0].Winner, chart.Rounds[1].Matches[0].A);
        Assert.Equal(firstRound[1].Winner, chart.Rounds[1].Matches[0].B);
    }

    [Fact]
    public void BracketBuilder_ReportsInvalidSelfPlayAndMissingPlayer()
    {
        var chart = new TournamentChart
        {
            Structure = TournamentStructure.knockout,
            Rounds = [new BracketRound
            {
                Round = 1,
                Matches = [new BracketMatch { Id = "R1M1", A = "A", B = "A" }]
            }]
        };

        var errors = BracketBuilder.Validate(chart, ["A", "B"]);
        Assert.Contains(errors, error => error.Contains("self-play", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("B", StringComparison.Ordinal));
    }

    [Fact]
    public void Standings_RankWinsThenTotalScoreThenRecordedCoinFlip()
    {
        var scoreTiebreak = StandingsCalculator.Calculate(
            ["A", "B", "C"],
            [
                new MatchResult("A", "B", "A", 8m, 6m),
                new MatchResult("C", "A", "C", 9m, 7m),
                new MatchResult("B", "C", "B", 10m, 5m)
            ],
            new Random(4));
        Assert.Equal("B", scoreTiebreak.Standings[0].Player);
        Assert.Equal(16m, scoreTiebreak.Standings[0].TotalScore);
        Assert.Empty(scoreTiebreak.CoinFlips);

        var coinFlip = StandingsCalculator.Calculate(["A", "B"], [], new Random(4));
        var tieBreak = Assert.Single(coinFlip.CoinFlips);
        Assert.Equal(tieBreak.Winner, coinFlip.Standings[0].Player);
        Assert.Equal(1, coinFlip.Standings[0].Rank);
        Assert.Contains(tieBreak.Winner, new[] { tieBreak.PlayerA, tieBreak.PlayerB });

        var multiwayTie = StandingsCalculator.Calculate(["A", "B", "C", "D"], [], new Random(7));
        Assert.Equal(4, multiwayTie.Standings.Count);
        Assert.Equal(3, multiwayTie.CoinFlips.Count);
        Assert.Equal(Enumerable.Range(1, 4), multiwayTie.Standings.Select(standing => standing.Rank));
    }

    [Fact]
    public void LessonNotes_MoveReinforcedToEndAndTreatDuplicatesAsReinforced()
    {
        var reinforced = LessonNotesManager.Apply(["A", "B", "C"], [1], [], 8, 150);
        Assert.Equal(["B", "C", "A"], reinforced);

        var duplicate = LessonNotesManager.Apply(["First", "Lesson"], [], [" lesson "], 8, 150);
        Assert.Equal(["First", "Lesson"], duplicate);
    }

    [Fact]
    public void LessonNotes_TrimOldestUntilCapsAreMet()
    {
        var notes = LessonNotesManager.Apply(["old one", "old two"], [], ["new three", "new four"], 2, 4);
        Assert.Equal(["new three", "new four"], notes);
    }

    [Fact]
    public void PlayerNotes_OnlyIncludePanelJudgesForExactTopic()
    {
        var player = new Player
        {
            LessonNotes = new Dictionary<string, PlayerTopicNotes>(StringComparer.Ordinal)
            {
                ["Rap battle"] = new PlayerTopicNotes
                {
                    General = ["Use internal rhymes."],
                    JudgeSpecific = new Dictionary<string, List<string>>(StringComparer.Ordinal)
                    {
                        ["Rex"] = ["Avoid repetition."],
                        ["Mia"] = ["Keep the rhythm." ]
                    }
                }
            }
        };

        var promptNotes = LessonNotesManager.GetPlayerNotesForPrompt(player, "Rap battle", ["Rex"]);
        Assert.Equal(["Use internal rhymes."], promptNotes.General);
        Assert.Equal(["Rex"], promptNotes.JudgeSpecific.Keys);
        Assert.Empty(LessonNotesManager.GetPlayerNotesForPrompt(player, "rap battle", ["Rex"]).General);
    }

    [Fact]
    public void WordCounter_SplitsOnWhitespace()
    {
        Assert.Equal(4, WordCounter.Count(" one\t two\nthree  four "));
        Assert.Equal(0, WordCounter.Count(" \r\n "));
    }

    [Fact]
    public void ReplyCleaner_StripsJsonFencesAndEntryChatter()
    {
        Assert.Equal("{\"winner\":1}", ReplyCleaner.StripCodeFences("```json\n{\"winner\":1}\n```"));
        Assert.Equal("The opening line.\nSecond line.", ReplyCleaner.CleanEntry("Sure! Here's my entry: The opening line.\nSecond line."));
    }

    [Fact]
    public void SetupValidator_ReportsEvenJudgesDuplicateNamesAndInvalidTopic()
    {
        var setup = ValidSetup();
        setup.Judges!.Add(new Judge { Name = "Player One", Persona = "Persona", Taste = "Taste" });
        setup.Players![0].Name = "player one";
        setup.Topic = "Unknown";
        var errors = new SetupValidator().Validate(setup, [new Topic { Name = "Rap battle" }]);

        Assert.Contains(errors, error => error.Field == "judges" && error.Message.Contains("odd", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Message.Contains("unique", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Field == "topic");
    }

    [Fact]
    public void SetupValidator_AcceptsValidSetupAndRejectsBadRanges()
    {
        var validator = new SetupValidator();
        Assert.Empty(validator.Validate(ValidSetup(), [new Topic { Name = "Rap battle" }]));

        var setup = ValidSetup();
        setup.Players = [setup.Players![0]];
        setup.Judges = [];
        var errors = validator.Validate(setup, [new Topic { Name = "Rap battle" }]);
        Assert.Contains(errors, error => error.Field == "judges");
        Assert.Contains(errors, error => error.Field == "players");
    }

    [Fact]
    public void JsonReplyValidator_ValidatesScoresVotesAndBrackets()
    {
        var score = JsonReplyValidator.ValidateJudgeScore("```json\n{\"entry1\":{\"reason\":\"Strong imagery.\",\"score\":8.5},\"entry2\":{\"reason\":\"Less focused.\",\"score\":7}}\n```");
        Assert.True(score.IsValid, score.Error);
        Assert.Equal(8.5m, score.Value!.Entry1.Score);
        Assert.False(JsonReplyValidator.ValidateJudgeScore("{\"entry1\":{\"reason\":\"ok\",\"score\":8.55},\"entry2\":{\"reason\":\"ok\",\"score\":7}} ").IsValid);
        Assert.True(JsonReplyValidator.ValidateTieVote("{\"winner\":2,\"reason\":\"More original.\"}").IsValid);
        Assert.False(JsonReplyValidator.ValidateTieVote("{\"winner\":3,\"reason\":\"More original.\"}").IsValid);
        Assert.True(JsonReplyValidator.ValidateHostBracket("{\"structure\":\"round_robin_final\",\"finalists\":2,\"summary\":\"Everyone plays.\"}").IsValid);
    }

    [Fact]
    public void JsonReplyValidator_ValidatesLessonIndexesScopesAndLimits()
    {
        var judgeLessons = JsonReplyValidator.ValidateJudgeLessons(
            "{\n  \"reinforced\": [1, 3],\n  \"newLessons\": [\"Reward fresh imagery.\"]\n}",
            2);
        Assert.True(judgeLessons.IsValid, judgeLessons.Error);
        Assert.Single(judgeLessons.Value!.Reinforced);
        Assert.Equal(2, judgeLessons.AcceptedItems);
        Assert.Equal(1, judgeLessons.DroppedItems);
        Assert.False(JsonReplyValidator.ValidateJudgeLessons(
            "{\"reinforced\":[3],\"newLessons\":[]}",
            2).IsValid);

        IReadOnlyDictionary<string, IReadOnlyCollection<string>> current =
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal)
            {
                ["general"] = ["one", "two"],
                ["Rex"] = ["note"]
            };
        var playerLessons = JsonReplyValidator.ValidatePlayerLessons(
            "{\"reinforced\":{\"general\":[1],\"Rex\":[1]},\"newLessons\":[{\"scope\":\"Rex\",\"text\":\"Avoid clichés.\"}]}",
            current,
            ["Rex"]);
        Assert.True(playerLessons.IsValid, playerLessons.Error);
        Assert.False(JsonReplyValidator.ValidatePlayerLessons(
            "{\"reinforced\":{},\"newLessons\":[{\"scope\":\"Other\",\"text\":\"Not permitted.\"}]}",
            current,
            ["Rex"]).IsValid);
    }

    private static TournamentSetup ValidSetup() => new()
    {
        Topic = "Rap battle",
        HostName = "Host",
        Aggregation = "average",
        Judges =
        [
            new Judge { Name = "Judge One", Persona = "Persona", Taste = "Taste" },
            new Judge { Name = "Judge Two", Persona = "Persona", Taste = "Taste" },
            new Judge { Name = "Judge Three", Persona = "Persona", Taste = "Taste" }
        ],
        Players =
        [
            new Player { Name = "Player One", Persona = "Persona", Taste = "Taste" },
            new Player { Name = "Player Two", Persona = "Persona", Taste = "Taste" }
        ]
    };
}
