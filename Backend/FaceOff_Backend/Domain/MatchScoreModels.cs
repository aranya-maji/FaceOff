namespace FaceOff_Backend.Domain;

public sealed class MatchScoresFile
{
    public string MatchId { get; set; } = string.Empty;
    public int Round { get; set; }
    public string FirstPlayer { get; set; } = string.Empty;
    public EntryLabelMapping LabelMapping { get; set; } = new();
    public List<JudgeMatchScores> Judges { get; set; } = [];
    public string Aggregation { get; set; } = string.Empty;
    public Dictionary<string, decimal> Aggregates { get; set; } = new(StringComparer.Ordinal);
    public bool Tie { get; set; }
    public List<TieVoteRecord> TieVotes { get; set; } = [];
    public string? Winner { get; set; }
}

public sealed class EntryLabelMapping
{
    public string Entry1 { get; set; } = string.Empty;
    public string Entry2 { get; set; } = string.Empty;
}

public sealed class JudgeMatchScores
{
    public string Judge { get; set; } = string.Empty;
    public Dictionary<string, JudgeScore> Scores { get; set; } = new(StringComparer.Ordinal);
}

public sealed record TieVoteRecord(string Judge, string Winner, string Reason);
