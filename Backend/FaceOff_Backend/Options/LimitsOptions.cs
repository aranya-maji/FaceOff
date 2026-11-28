namespace FaceOff_Backend.Options;

public sealed class LimitsOptions
{
    public const string SectionName = "Limits";

    public int MinJudges { get; set; } = 3;
    public int MaxJudges { get; set; } = 7;
    public int MinPlayers { get; set; } = 2;
    public int MaxPlayers { get; set; } = 16;
    public int MaxNameLength { get; set; } = 40;
    public int MaxPersonaLength { get; set; } = 300;
    public int MaxTasteLength { get; set; } = 300;
}
