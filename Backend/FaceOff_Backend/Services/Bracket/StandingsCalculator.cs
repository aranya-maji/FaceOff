using FaceOff_Backend.Domain;

namespace FaceOff_Backend.Services.Bracket;

public static class StandingsCalculator
{
    public static StandingsResult Calculate(
        IReadOnlyCollection<string> players,
        IEnumerable<MatchResult> matchResults,
        Random? random = null)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(matchResults);
        random ??= Random.Shared;

        if (players.Count == 0 || players.Distinct(StringComparer.OrdinalIgnoreCase).Count() != players.Count)
        {
            throw new ArgumentException("Players must be non-empty and unique.", nameof(players));
        }

        var stats = players.ToDictionary(
            name => name,
            name => new MutableStanding(name),
            StringComparer.Ordinal);

        foreach (var match in matchResults)
        {
            if (!stats.TryGetValue(match.PlayerA, out var playerA) || !stats.TryGetValue(match.PlayerB, out var playerB))
            {
                throw new ArgumentException("Every match participant must be in the player list.", nameof(matchResults));
            }

            if (string.Equals(match.PlayerA, match.PlayerB, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("A player cannot play themself.", nameof(matchResults));
            }

            if (match.Winner != match.PlayerA && match.Winner != match.PlayerB)
            {
                throw new ArgumentException("The match winner must be one of the participants.", nameof(matchResults));
            }

            playerA.TotalScore += match.AggregateA;
            playerB.TotalScore += match.AggregateB;
            if (match.Winner == match.PlayerA)
            {
                playerA.Wins++;
            }
            else
            {
                playerB.Wins++;
            }
        }

        var ordered = stats.Values
            .OrderByDescending(standing => standing.Wins)
            .ThenByDescending(standing => standing.TotalScore)
            .ThenBy(standing => standing.Player, StringComparer.Ordinal)
            .ToList();
        var coinFlips = new List<StandingsCoinFlip>();
        var start = 0;
        while (start < ordered.Count)
        {
            var end = start + 1;
            while (end < ordered.Count &&
                   ordered[end].Wins == ordered[start].Wins &&
                   ordered[end].TotalScore == ordered[start].TotalScore)
            {
                end++;
            }

            if (end - start == 2)
            {
                var first = ordered[start];
                var second = ordered[start + 1];
                var winner = random.Next(2) == 0 ? first : second;
                var loser = ReferenceEquals(winner, first) ? second : first;
                ordered[start] = winner;
                ordered[start + 1] = loser;
                coinFlips.Add(new StandingsCoinFlip(first.Player, second.Player, winner.Player));
            }
            else if (end - start > 2)
            {
                var tied = ordered.GetRange(start, end - start);
                for (var index = tied.Count - 1; index > 0; index--)
                {
                    var swapIndex = random.Next(index + 1);
                    (tied[index], tied[swapIndex]) = (tied[swapIndex], tied[index]);
                }

                for (var index = 0; index < tied.Count - 1; index++)
                {
                    coinFlips.Add(new StandingsCoinFlip(
                        tied[index].Player,
                        tied[index + 1].Player,
                        tied[index].Player));
                }

                ordered.RemoveRange(start, end - start);
                ordered.InsertRange(start, tied);
            }

            start = end;
        }

        var standings = ordered.Select((standing, index) => new Standing
        {
            Rank = index + 1,
            Player = standing.Player,
            Wins = standing.Wins,
            TotalScore = standing.TotalScore
        }).ToList();

        return new StandingsResult(standings, coinFlips);
    }

    private sealed class MutableStanding(string player)
    {
        public string Player { get; } = player;
        public int Wins { get; set; }
        public decimal TotalScore { get; set; }
    }
}
