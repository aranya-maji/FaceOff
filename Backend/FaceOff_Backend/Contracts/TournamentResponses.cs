using FaceOff_Backend.Domain;

namespace FaceOff_Backend.Contracts;

public sealed record TournamentHistoryItem(
    string Id,
    string Topic,
    TournamentStatus Status,
    DateTimeOffset CreatedAt,
    string? Champion,
    TournamentStructure Structure,
    int PlayerCount,
    int JudgeCount);

public sealed record TournamentMatchDetails(
    string Id,
    int Round,
    string PlayerA,
    string PlayerB,
    string? EntryA,
    string? EntryB,
    string? FirstPlayer,
    IReadOnlyList<JudgeMatchScores> Judges,
    IReadOnlyDictionary<string, decimal> Aggregates,
    bool Tie,
    IReadOnlyList<TieVoteRecord> TieVotes,
    string? Narration);
