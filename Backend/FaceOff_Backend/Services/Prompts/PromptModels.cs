using FaceOff_Backend.Domain;

namespace FaceOff_Backend.Services.Prompts;

public sealed record PromptPair(string System, string User);

public sealed record JudgeLessonContext(
    IReadOnlyList<string> CurrentNotes,
    decimal Entry1Score,
    string Entry1Reason,
    decimal Entry2Score,
    string Entry2Reason,
    int WinningEntry);

public sealed record PlayerJudgeScoreContext(
    string JudgeName,
    decimal PlayerAScore,
    string PlayerAReason,
    decimal PlayerBScore,
    string PlayerBReason);

public sealed record PlayerLessonContext(
    Player Player,
    string TopicName,
    IReadOnlyCollection<string> PanelJudges,
    PlayerTopicNotes CurrentNotes,
    bool PlayerCompeted,
    string PlayerA,
    string EntryA,
    string PlayerB,
    string EntryB,
    IReadOnlyList<PlayerJudgeScoreContext> JudgeScoresAndReasons,
    string Winner);

public sealed record HostOpeningContext(
    string HostName,
    string TopicName,
    string TopicDescription,
    IReadOnlyList<Judge> Judges,
    IReadOnlyList<Player> Players,
    string BracketSummary,
    string EffectiveStipulations);

public sealed record HostMatchIntroContext(
    string HostName,
    string TopicName,
    int Round,
    string PlayerA,
    string PlayerB,
    string EffectiveStipulations);

public sealed record HostResultContext(
    string HostName,
    string TopicName,
    string Winner,
    string Loser,
    decimal WinnerAggregate,
    decimal LoserAggregate,
    bool TieVoteUsed);

public sealed record ChampionMatchPath(
    int Round,
    string Opponent,
    decimal ChampionAggregate,
    bool Won);

public sealed record HostChampionContext(
    string HostName,
    string TopicName,
    string Champion,
    IReadOnlyList<ChampionMatchPath> Path);
