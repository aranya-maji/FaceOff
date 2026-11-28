using FaceOff_Backend.Domain;

namespace FaceOff_Backend.Services.Bracket;

public sealed class BracketBuilder
{
    public TournamentChart Build(
        TournamentStructure structure,
        IReadOnlyList<string> players,
        string summary,
        Random? random = null)
    {
        ArgumentNullException.ThrowIfNull(players);
        random ??= Random.Shared;
        if (players.Count < 2 || players.Any(string.IsNullOrWhiteSpace) ||
            players.Distinct(StringComparer.OrdinalIgnoreCase).Count() != players.Count)
        {
            throw new ArgumentException("At least two uniquely named players are required.", nameof(players));
        }

        var chart = new TournamentChart { Structure = structure, Summary = summary };
        switch (structure)
        {
            case TournamentStructure.knockout:
                BuildKnockout(chart, players, random);
                break;
            case TournamentStructure.round_robin:
                BuildRoundRobin(chart, players, addFinal: false);
                break;
            case TournamentStructure.round_robin_final:
                BuildRoundRobin(chart, players, addFinal: true);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(structure));
        }

        var errors = Validate(chart, players);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        return chart;
    }

    public static List<string> Validate(TournamentChart chart, IReadOnlyCollection<string> players)
    {
        var errors = new List<string>();
        if (players.Count < 2 || players.Distinct(StringComparer.OrdinalIgnoreCase).Count() != players.Count)
        {
            errors.Add("The player list must contain at least two unique players.");
            return errors;
        }

        if (chart.Rounds.Count == 0)
        {
            errors.Add("The chart must contain at least one round.");
            return errors;
        }

        var playerSet = new HashSet<string>(players, StringComparer.Ordinal);
        var matchesById = new Dictionary<string, (int Round, BracketMatch Match)>(StringComparer.Ordinal);
        var seenPlayers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var round in chart.Rounds)
        {
            foreach (var match in round.Matches)
            {
                if (!matchesById.TryAdd(match.Id, (round.Round, match)))
                {
                    errors.Add($"Match id '{match.Id}' is duplicated.");
                }

                ValidateSlot(match.A, "a", round.Round, chart.Structure, chart.Rounds.Count, playerSet, matchesById, seenPlayers, errors);
                ValidateSlot(match.B, "b", round.Round, chart.Structure, chart.Rounds.Count, playerSet, matchesById, seenPlayers, errors);
                if (match.A == "BYE" || match.B == match.A)
                {
                    errors.Add($"Match '{match.Id}' has an invalid or self-play slot.");
                }
            }
        }

        foreach (var player in players)
        {
            if (!seenPlayers.Contains(player))
            {
                errors.Add($"Player '{player}' does not appear in the bracket.");
            }
        }

        if (chart.Structure is TournamentStructure.knockout or TournamentStructure.round_robin_final &&
            chart.Rounds[^1].Matches.Count != 1)
        {
            errors.Add("The last round must contain one match.");
        }

        if (chart.Structure == TournamentStructure.round_robin_final)
        {
            var final = chart.Rounds[^1].Matches.SingleOrDefault();
            if (final is null || final.A != "STANDING:1" || final.B != "STANDING:2")
            {
                errors.Add("The final must use STANDING:1 and STANDING:2 slots.");
            }
        }

        if (chart.Structure is TournamentStructure.round_robin or TournamentStructure.round_robin_final)
        {
            ValidateRoundRobinPairings(chart, players, errors);
        }

        return errors;
    }

    public static void ResolveSlots(TournamentChart chart)
    {
        var matches = chart.Rounds.SelectMany(round => round.Matches).ToDictionary(match => match.Id, StringComparer.Ordinal);
        foreach (var match in chart.Rounds.SelectMany(round => round.Matches))
        {
            match.A = ResolveSlot(match.A, matches, chart.Standings);
            match.B = ResolveSlot(match.B, matches, chart.Standings);
        }
    }

    private static void BuildKnockout(TournamentChart chart, IReadOnlyList<string> players, Random random)
    {
        var bracketSize = 1;
        while (bracketSize < players.Count)
        {
            bracketSize *= 2;
        }

        var firstRoundMatchCount = players.Count - bracketSize / 2;
        var byeCount = bracketSize / 2 - firstRoundMatchCount;
        var remainingPlayers = players.ToList();
        var byePlayers = new List<string>();
        for (var index = 0; index < byeCount; index++)
        {
            var selectedIndex = random.Next(remainingPlayers.Count);
            byePlayers.Add(remainingPlayers[selectedIndex]);
            remainingPlayers.RemoveAt(selectedIndex);
        }

        var firstRound = new BracketRound { Round = 1 };
        var matchIndex = 1;
        for (var index = 0; index < remainingPlayers.Count; index += 2)
        {
            firstRound.Matches.Add(NewMatch(1, matchIndex++, remainingPlayers[index], remainingPlayers[index + 1]));
        }

        foreach (var byePlayer in byePlayers)
        {
            firstRound.Matches.Add(new BracketMatch
            {
                Id = MatchId(1, matchIndex++),
                A = byePlayer,
                B = "BYE",
                Status = MatchStatus.done,
                Winner = byePlayer
            });
        }

        chart.Rounds.Add(firstRound);
        var previousRoundMatchCount = firstRound.Matches.Count;
        var roundNumber = 2;
        while (previousRoundMatchCount > 1)
        {
            var round = new BracketRound { Round = roundNumber };
            var currentMatchCount = previousRoundMatchCount / 2;
            for (var index = 0; index < currentMatchCount; index++)
            {
                var previousMatchA = MatchId(roundNumber - 1, index * 2 + 1);
                var previousMatchB = MatchId(roundNumber - 1, index * 2 + 2);
                round.Matches.Add(NewMatch(roundNumber, index + 1, $"WINNER:{previousMatchA}", $"WINNER:{previousMatchB}"));
            }

            chart.Rounds.Add(round);
            previousRoundMatchCount = currentMatchCount;
            roundNumber++;
        }
    }

    private static void BuildRoundRobin(TournamentChart chart, IReadOnlyList<string> players, bool addFinal)
    {
        var rotation = players.Cast<string?>().ToList();
        if (rotation.Count % 2 == 1)
        {
            rotation.Add(null);
        }

        var roundCount = rotation.Count - 1;
        var gamesPerRound = rotation.Count / 2;
        for (var roundNumber = 1; roundNumber <= roundCount; roundNumber++)
        {
            var round = new BracketRound { Round = roundNumber };
            for (var pair = 0; pair < gamesPerRound; pair++)
            {
                var first = rotation[pair];
                var second = rotation[rotation.Count - 1 - pair];
                if (first is null || second is null)
                {
                    var restingPlayer = first ?? second!;
                    round.Matches.Add(new BracketMatch
                    {
                        Id = MatchId(roundNumber, pair + 1),
                        A = restingPlayer,
                        B = "BYE",
                        Status = MatchStatus.done
                    });
                }
                else
                {
                    round.Matches.Add(NewMatch(roundNumber, pair + 1, first, second));
                }
            }

            chart.Rounds.Add(round);
            rotation = [rotation[0], rotation[^1], .. rotation.Skip(1).Take(rotation.Count - 2)];
        }

        if (addFinal)
        {
            var finalRoundNumber = chart.Rounds.Count + 1;
            chart.Rounds.Add(new BracketRound
            {
                Round = finalRoundNumber,
                Matches = [NewMatch(finalRoundNumber, 1, "STANDING:1", "STANDING:2")]
            });
        }
    }

    private static BracketMatch NewMatch(int round, int index, string playerA, string playerB) => new()
    {
        Id = MatchId(round, index),
        A = playerA,
        B = playerB
    };

    private static string MatchId(int round, int index) => $"R{round}M{index}";

    private static void ValidateSlot(
        string slot,
        string slotName,
        int currentRound,
        TournamentStructure structure,
        int roundCount,
        HashSet<string> playerSet,
        Dictionary<string, (int Round, BracketMatch Match)> matchesById,
        HashSet<string> seenPlayers,
        List<string> errors)
    {
        if (playerSet.Contains(slot))
        {
            seenPlayers.Add(slot);
            return;
        }

        if (slot == "BYE")
        {
            return;
        }

        if (slot.StartsWith("WINNER:", StringComparison.Ordinal))
        {
            var matchId = slot["WINNER:".Length..];
            if (!matchesById.TryGetValue(matchId, out var previousMatch) || previousMatch.Round >= currentRound)
            {
                errors.Add($"Slot '{slot}' must reference a match in an earlier round.");
            }

            return;
        }

        if (slot.StartsWith("STANDING:", StringComparison.Ordinal))
        {
            var value = slot["STANDING:".Length..];
            if (structure != TournamentStructure.round_robin_final ||
                currentRound != roundCount || value is not ("1" or "2"))
            {
                errors.Add($"Slot '{slot}' is not valid in this chart.");
            }

            return;
        }

        errors.Add($"Slot '{slot}' in {slotName} is not a player or valid reference.");
    }

    private static void ValidateRoundRobinPairings(TournamentChart chart, IReadOnlyCollection<string> players, List<string> errors)
    {
        var rounds = chart.Structure == TournamentStructure.round_robin_final
            ? chart.Rounds.Take(chart.Rounds.Count - 1)
            : chart.Rounds;
        var playedPairs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var match in rounds.SelectMany(round => round.Matches))
        {
            if (match.B == "BYE")
            {
                continue;
            }

            var pair = string.CompareOrdinal(match.A, match.B) < 0
                ? $"{match.A}\0{match.B}"
                : $"{match.B}\0{match.A}";
            if (!playedPairs.Add(pair))
            {
                errors.Add($"Players '{match.A}' and '{match.B}' are paired more than once.");
            }
        }

        var expectedPairCount = players.Count * (players.Count - 1) / 2;
        if (playedPairs.Count != expectedPairCount)
        {
            errors.Add("The round-robin chart must contain every player pairing exactly once.");
        }
    }

    private static string ResolveSlot(
        string slot,
        IReadOnlyDictionary<string, BracketMatch> matches,
        IReadOnlyList<Standing> standings)
    {
        if (slot.StartsWith("WINNER:", StringComparison.Ordinal) &&
            matches.TryGetValue(slot["WINNER:".Length..], out var match) && match.Status == MatchStatus.done && match.Winner is not null)
        {
            return match.Winner;
        }

        if (slot.StartsWith("STANDING:", StringComparison.Ordinal) &&
            int.TryParse(slot["STANDING:".Length..], out var rank))
        {
            return standings.FirstOrDefault(standing => standing.Rank == rank)?.Player ?? slot;
        }

        return slot;
    }
}
