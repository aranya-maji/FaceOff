using FaceOff_Backend.Contracts;

namespace FaceOff_Backend.Domain;

public sealed class TournamentSetupSnapshot
{
    public string Id { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public string Topic { get; set; } = string.Empty;
    public string TopicDescription { get; set; } = string.Empty;
    public int MaxWords { get; set; }
    public string HostName { get; set; } = string.Empty;
    public string GlobalStipulation { get; set; } = string.Empty;
    public string FormatText { get; set; } = string.Empty;
    public string Aggregation { get; set; } = string.Empty;
    public int Scale { get; set; } = 10;
    public List<Judge> Judges { get; set; } = [];
    public List<TournamentPlayerSnapshot> Players { get; set; } = [];
    public Dictionary<string, string> RoundStipulations { get; set; } = new(StringComparer.Ordinal);
}

public sealed class TournamentPlayerSnapshot
{
    public string Name { get; set; } = string.Empty;
    public string Persona { get; set; } = string.Empty;
    public string Taste { get; set; } = string.Empty;
    public List<string> StrongTopics { get; set; } = [];
}

public sealed class TournamentState
{
    public string Id { get; set; } = string.Empty;
    public TournamentSetupSnapshot Setup { get; set; } = new();
    public TournamentChart? Chart { get; set; }
    public TournamentStatus Status { get; set; } = TournamentStatus.Drafting;
}

public sealed record TournamentOperationResult(
    TournamentState? State,
    IReadOnlyList<FieldError> Errors,
    bool NotFound = false,
    bool Conflict = false)
{
    public bool Succeeded => State is not null && Errors.Count == 0;
}
