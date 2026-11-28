namespace FaceOff_Backend.Domain;

public sealed class Topic
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int MaxWords { get; set; }
}

public sealed class Judge
{
    public string Name { get; set; } = string.Empty;
    public string Persona { get; set; } = string.Empty;
    public string Taste { get; set; } = string.Empty;
}

public sealed class Player
{
    public string Name { get; set; } = string.Empty;
    public string Persona { get; set; } = string.Empty;
    public string Taste { get; set; } = string.Empty;
    public List<string> StrongTopics { get; set; } = [];
    public Dictionary<string, List<PlayerTopicStat>> TopicStats { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, PlayerTopicNotes> LessonNotes { get; set; } = new(StringComparer.Ordinal);
}

public sealed class PlayerTopicStat
{
    public string TournamentId { get; set; } = string.Empty;
    public int Round { get; set; }
    public string MatchId { get; set; } = string.Empty;
    public string Opponent { get; set; } = string.Empty;
    public decimal Score { get; set; }
    public bool Won { get; set; }
}

public sealed class PlayerTopicNotes
{
    public List<string> General { get; set; } = [];
    public Dictionary<string, List<string>> JudgeSpecific { get; set; } = new(StringComparer.Ordinal);
}

public sealed class TopicsFile
{
    public List<Topic> Topics { get; set; } = [];
}

public sealed class JudgesFile
{
    public List<Judge> Judges { get; set; } = [];
}

public sealed class PlayersFile
{
    public List<Player> Players { get; set; } = [];
}
