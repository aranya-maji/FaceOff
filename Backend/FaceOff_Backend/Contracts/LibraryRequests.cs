namespace FaceOff_Backend.Contracts;

public sealed class CreateJudgeRequest
{
    public string? Name { get; set; }
    public string? Persona { get; set; }
    public string? Taste { get; set; }
}

public sealed class CreatePlayerRequest
{
    public string? Name { get; set; }
    public string? Persona { get; set; }
    public string? Taste { get; set; }
    public List<string>? StrongTopics { get; set; }
}

public sealed record FieldError(string Field, string Message);
