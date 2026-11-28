using FaceOff_Backend.Domain;

namespace FaceOff_Backend.Services.Storage;

public sealed class PlayerMerger(FileStore fileStore)
{
    public Task MergeAsync(
        string tournamentId,
        IReadOnlyCollection<string> participants,
        CancellationToken cancellationToken = default) =>
        fileStore.MergePlayerDataAsync(tournamentId, (current, working) =>
        {
            foreach (var participantName in participants)
            {
                var tournamentPlayer = working.Players.FirstOrDefault(player =>
                    string.Equals(player.Name, participantName, StringComparison.OrdinalIgnoreCase));
                var savedPlayer = current.Players.FirstOrDefault(player =>
                    string.Equals(player.Name, participantName, StringComparison.OrdinalIgnoreCase));
                if (tournamentPlayer is null)
                {
                    throw new InvalidOperationException($"Participant '{participantName}' is missing from player storage.");
                }

                if (savedPlayer is null)
                {
                    savedPlayer = ClonePlayer(tournamentPlayer);
                    current.Players.Add(savedPlayer);
                }

                savedPlayer.LessonNotes = CloneNotes(tournamentPlayer.LessonNotes);
                foreach (var (topic, tournamentStats) in tournamentPlayer.TopicStats)
                {
                    var newStats = tournamentStats
                        .Where(stat => string.Equals(stat.TournamentId, tournamentId, StringComparison.Ordinal))
                        .ToList();
                    if (newStats.Count == 0)
                    {
                        continue;
                    }

                    if (!savedPlayer.TopicStats.TryGetValue(topic, out var savedStats))
                    {
                        savedStats = [];
                        savedPlayer.TopicStats[topic] = savedStats;
                    }

                    foreach (var stat in newStats)
                    {
                        var existing = savedStats.FirstOrDefault(candidate =>
                            candidate.TournamentId == stat.TournamentId && candidate.MatchId == stat.MatchId);
                        if (existing is null)
                        {
                            savedStats.Add(CloneStat(stat));
                        }
                        else
                        {
                            existing.Round = stat.Round;
                            existing.Opponent = stat.Opponent;
                            existing.Score = stat.Score;
                            existing.Won = stat.Won;
                        }
                    }
                }
            }

            return current;
        }, cancellationToken);

    private static Dictionary<string, PlayerTopicNotes> CloneNotes(Dictionary<string, PlayerTopicNotes> source) =>
        source.ToDictionary(
            pair => pair.Key,
            pair => new PlayerTopicNotes
            {
                General = [.. pair.Value.General],
                JudgeSpecific = pair.Value.JudgeSpecific.ToDictionary(
                    judge => judge.Key,
                    judge => new List<string>(judge.Value),
                    StringComparer.Ordinal)
            },
            StringComparer.Ordinal);

    private static PlayerTopicStat CloneStat(PlayerTopicStat stat) => new()
    {
        TournamentId = stat.TournamentId,
        Round = stat.Round,
        MatchId = stat.MatchId,
        Opponent = stat.Opponent,
        Score = stat.Score,
        Won = stat.Won
    };

    private static Player ClonePlayer(Player player) => new()
    {
        Name = player.Name,
        Persona = player.Persona,
        Taste = player.Taste,
        StrongTopics = [.. player.StrongTopics],
        TopicStats = player.TopicStats.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Select(CloneStat).ToList(),
            StringComparer.Ordinal),
        LessonNotes = CloneNotes(player.LessonNotes)
    };
}
