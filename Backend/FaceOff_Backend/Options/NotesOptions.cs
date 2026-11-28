namespace FaceOff_Backend.Options;

public sealed class NotesOptions
{
    public const string SectionName = "Notes";

    public int PlayerGeneralMaxLessons { get; set; } = 8;
    public int PlayerGeneralMaxWords { get; set; } = 150;
    public int PlayerJudgeSpecificMaxLessons { get; set; } = 3;
    public int PlayerJudgeSpecificMaxWords { get; set; } = 75;
    public int JudgeMaxLessons { get; set; } = 8;
    public int JudgeMaxWords { get; set; } = 150;
    public int LessonMaxWords { get; set; } = 30;
    public int PlayerMaxNewLessons { get; set; } = 3;
    public int JudgeMaxNewLessons { get; set; } = 3;
}
