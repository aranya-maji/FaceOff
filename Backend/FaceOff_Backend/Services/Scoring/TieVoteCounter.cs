using FaceOff_Backend.Domain;

namespace FaceOff_Backend.Services.Scoring;

public static class TieVoteCounter
{
    public static string CountWinner(IEnumerable<int> votes, LabelMapping labelMapping)
    {
        ArgumentNullException.ThrowIfNull(votes);
        ArgumentNullException.ThrowIfNull(labelMapping);

        var voteList = votes.ToArray();
        if (voteList.Length == 0 || voteList.Length % 2 == 0)
        {
            throw new ArgumentException("The vote count must be a positive odd number.", nameof(votes));
        }

        if (voteList.Any(vote => vote is not (1 or 2)))
        {
            throw new ArgumentOutOfRangeException(nameof(votes), "Each vote must select Entry 1 or Entry 2.");
        }

        var entryOneVotes = voteList.Count(vote => vote == 1);
        return entryOneVotes > voteList.Length / 2
            ? labelMapping.Entry1Player
            : labelMapping.Entry2Player;
    }

    public static string CountWinner(IEnumerable<string> playerVotes, string playerA, string playerB)
    {
        ArgumentNullException.ThrowIfNull(playerVotes);
        var votes = playerVotes.ToArray();
        if (votes.Length == 0 || votes.Length % 2 == 0)
        {
            throw new ArgumentException("The vote count must be a positive odd number.", nameof(playerVotes));
        }

        if (string.Equals(playerA, playerB, StringComparison.Ordinal) ||
            votes.Any(vote => vote != playerA && vote != playerB))
        {
            throw new ArgumentException("Each vote must select one of the two match players.", nameof(playerVotes));
        }

        return votes.Count(vote => vote == playerA) > votes.Length / 2 ? playerA : playerB;
    }
}
