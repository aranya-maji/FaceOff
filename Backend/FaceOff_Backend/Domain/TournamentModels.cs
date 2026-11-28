namespace FaceOff_Backend.Domain;

public enum AggregationType
{
    average,
    sum,
    highest,
    median,
    trimmed_average
}

public enum TournamentStructure
{
    knockout,
    round_robin,
    round_robin_final
}

public enum TournamentStatus
{
    Drafting,
    BracketReady,
    Ready,
    Running,
    Paused,
    PausedError,
    Completed,
    Cancelled
}

public enum MatchStatus
{
    pending,
    running,
    done
}

public enum StepStatus
{
    pending,
    running,
    done,
    failed
}

public sealed class TournamentSetup
{
    public string? Topic { get; set; }
    public string? HostName { get; set; }
    public string? GlobalStipulation { get; set; }
    public string? FormatText { get; set; }
    public string? Aggregation { get; set; }
    public List<Judge>? Judges { get; set; } = [];
    public List<Player>? Players { get; set; } = [];
}

public sealed class TournamentChart
{
    public TournamentStructure Structure { get; set; }
    public string Summary { get; set; } = string.Empty;
    public TournamentStatus Status { get; set; } = TournamentStatus.BracketReady;
    public string? Champion { get; set; }
    public List<BracketRound> Rounds { get; set; } = [];
    public List<Standing> Standings { get; set; } = [];
    public List<StandingsCoinFlip> StandingsCoinFlips { get; set; } = [];
}

public sealed class BracketRound
{
    public int Round { get; set; }
    public string Stipulation { get; set; } = string.Empty;
    public List<BracketMatch> Matches { get; set; } = [];
}

public sealed class BracketMatch
{
    public string Id { get; set; } = string.Empty;
    public string A { get; set; } = string.Empty;
    public string B { get; set; } = string.Empty;
    public MatchStatus Status { get; set; } = MatchStatus.pending;
    public string? Winner { get; set; }
    public string? FirstPlayer { get; set; }
    public Dictionary<string, decimal> Aggregates { get; set; } = new(StringComparer.Ordinal);
    public bool TieVote { get; set; }
    public List<TournamentStep> Steps { get; set; } = [];
}

public sealed class TournamentStep
{
    public string StepId { get; set; } = string.Empty;
    public StepStatus Status { get; set; } = StepStatus.pending;
}

public sealed class Standing
{
    public int Rank { get; set; }
    public string Player { get; set; } = string.Empty;
    public int Wins { get; set; }
    public decimal TotalScore { get; set; }
}

public sealed record MatchResult(
    string PlayerA,
    string PlayerB,
    string Winner,
    decimal AggregateA,
    decimal AggregateB);

public sealed record StandingsCoinFlip(string PlayerA, string PlayerB, string Winner);

public sealed record StandingsResult(List<Standing> Standings, List<StandingsCoinFlip> CoinFlips);

public sealed record LabelMapping(string Entry1Player, string Entry2Player);

public sealed record JudgeScore(decimal Score, string Reason);

public sealed record JudgeScoreReply(JudgeScore Entry1, JudgeScore Entry2);

public sealed record TieVoteReply(int Winner, string Reason);

public sealed record LessonReply(List<int> Reinforced, List<string> NewLessons);

public sealed record ScopedLesson(string Scope, string Text);

public sealed record PlayerLessonReply(
    Dictionary<string, List<int>> Reinforced,
    List<ScopedLesson> NewLessons);

public sealed record HostBracketReply(string Structure, int Finalists, string Summary);

public sealed record JsonValidationResult<T>(bool IsValid, T? Value, string? Error, int AcceptedItems = 0, int DroppedItems = 0)
{
    public static JsonValidationResult<T> Success(T value, int acceptedItems = 0, int droppedItems = 0) =>
        new(true, value, null, acceptedItems, droppedItems);
    public static JsonValidationResult<T> Failure(string error, int acceptedItems = 0, int droppedItems = 0) =>
        new(false, default, error, acceptedItems, droppedItems);
}
