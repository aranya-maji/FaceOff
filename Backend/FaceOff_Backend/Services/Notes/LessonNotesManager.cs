using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;
using FaceOff_Backend.Services.Validation;

namespace FaceOff_Backend.Services.Notes;

public sealed class LessonNotesManager(NotesOptions options)
{
    public List<string> ApplyJudgeLessons(IReadOnlyList<string> current, LessonReply update) =>
        Apply(current, update.Reinforced, update.NewLessons, options.JudgeMaxLessons, options.JudgeMaxWords);

    public PlayerTopicNotes ApplyPlayerLessons(
        PlayerTopicNotes current,
        PlayerLessonReply update,
        IReadOnlyCollection<string> panelJudges)
    {
        var result = new PlayerTopicNotes
        {
            General = Apply(
                current.General,
                GetReinforced(update, "general"),
                update.NewLessons.Where(lesson => lesson.Scope == "general").Select(lesson => lesson.Text),
                options.PlayerGeneralMaxLessons,
                options.PlayerGeneralMaxWords),
            JudgeSpecific = current.JudgeSpecific.ToDictionary(
                item => item.Key,
                item => item.Value.ToList(),
                StringComparer.Ordinal)
        };

        foreach (var judge in panelJudges)
        {
            var existing = result.JudgeSpecific.TryGetValue(judge, out var notes) ? notes : [];
            var updated = Apply(
                existing,
                GetReinforced(update, judge),
                update.NewLessons.Where(lesson => lesson.Scope == judge).Select(lesson => lesson.Text),
                options.PlayerJudgeSpecificMaxLessons,
                options.PlayerJudgeSpecificMaxWords);
            result.JudgeSpecific[judge] = updated;
        }

        return result;
    }

    public PlayerTopicNotes ApplyPlayerLessons(
        Player player,
        string topic,
        PlayerLessonReply update,
        IReadOnlyCollection<string> panelJudges)
    {
        var current = player.LessonNotes.TryGetValue(topic, out var notes) ? notes : new PlayerTopicNotes();
        var updated = ApplyPlayerLessons(current, update, panelJudges);
        player.LessonNotes[topic] = updated;
        return updated;
    }

    public static PlayerPromptNotes GetPlayerNotesForPrompt(
        Player player,
        string topic,
        IReadOnlyCollection<string> panelJudges)
    {
        if (!player.LessonNotes.TryGetValue(topic, out var topicNotes))
        {
            return new PlayerPromptNotes([], new Dictionary<string, List<string>>(StringComparer.Ordinal));
        }

        return GetPlayerNotesForPrompt(topicNotes, panelJudges);
    }

    public static PlayerPromptNotes GetPlayerNotesForPrompt(
        PlayerTopicNotes topicNotes,
        IReadOnlyCollection<string> panelJudges)
    {
        var judgeNotes = panelJudges
            .Where(topicNotes.JudgeSpecific.ContainsKey)
            .ToDictionary(judge => judge, judge => topicNotes.JudgeSpecific[judge].ToList(), StringComparer.Ordinal);
        return new PlayerPromptNotes(topicNotes.General.ToList(), judgeNotes);
    }

    public static List<string> GetJudgeNotesForPrompt(
        IReadOnlyDictionary<string, List<string>> judgeNotes,
        string judgeName) =>
        judgeNotes.TryGetValue(judgeName, out var notes) ? notes.ToList() : [];

    public static List<string> Apply(
        IReadOnlyList<string> current,
        IEnumerable<int> reinforced,
        IEnumerable<string> newLessons,
        int maxLessons,
        int maxWords)
    {
        var existing = current.ToList();
        var reinforcedIndexes = reinforced.ToHashSet();
        if (reinforcedIndexes.Any(index => index < 1 || index > existing.Count))
        {
            throw new ArgumentOutOfRangeException(nameof(reinforced), "Reinforced numbers must refer to existing lessons.");
        }

        var updated = existing
            .Where((_, index) => !reinforcedIndexes.Contains(index + 1))
            .Concat(existing.Where((_, index) => reinforcedIndexes.Contains(index + 1)))
            .ToList();

        foreach (var suggested in newLessons)
        {
            var lesson = suggested.Trim();
            if (lesson.Length == 0)
            {
                continue;
            }

            var duplicateIndex = updated.FindIndex(existingLesson =>
                string.Equals(existingLesson.Trim(), lesson, StringComparison.OrdinalIgnoreCase));
            if (duplicateIndex >= 0)
            {
                var duplicate = updated[duplicateIndex];
                updated.RemoveAt(duplicateIndex);
                updated.Add(duplicate);
            }
            else
            {
                updated.Add(lesson);
            }
        }

        while (updated.Count > maxLessons || updated.Sum(WordCounter.Count) > maxWords)
        {
            if (updated.Count == 0)
            {
                break;
            }

            updated.RemoveAt(0);
        }

        return updated;
    }

    private static IReadOnlyCollection<int> GetReinforced(PlayerLessonReply update, string scope) =>
        update.Reinforced.TryGetValue(scope, out var indexes) ? indexes : [];
}

public sealed record PlayerPromptNotes(
    IReadOnlyList<string> General,
    IReadOnlyDictionary<string, List<string>> JudgeSpecific);
