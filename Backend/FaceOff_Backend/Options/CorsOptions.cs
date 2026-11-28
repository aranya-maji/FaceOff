namespace FaceOff_Backend.Options;

public sealed class CorsOptions
{
    public const string SectionName = "Cors";

    public string[] Origins { get; set; } = ["http://localhost:5173"];
}
