using System.Text.Json;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;
using Microsoft.Extensions.Logging;

namespace FaceOff_Backend.Services.Validation;

public static class JsonReplyValidator
{
    public static JsonValidationResult<JudgeScoreReply> ValidateJudgeScore(string json)
    {
        if (!TryOpenObject(json, out var document, out var error))
        {
            return JsonValidationResult<JudgeScoreReply>.Failure(error!);
        }

        using (document)
        {
            if (!TryReadScore(document.RootElement, "entry1", out var entry1, out error) ||
                !TryReadScore(document.RootElement, "entry2", out var entry2, out error))
            {
                return JsonValidationResult<JudgeScoreReply>.Failure(error!);
            }

            return JsonValidationResult<JudgeScoreReply>.Success(new JudgeScoreReply(entry1!, entry2!));
        }
    }

    public static JsonValidationResult<TieVoteReply> ValidateTieVote(string json)
    {
        if (!TryOpenObject(json, out var document, out var error))
        {
            return JsonValidationResult<TieVoteReply>.Failure(error!);
        }

        using (document)
        {
            var root = document.RootElement;
            if (!root.TryGetProperty("winner", out var winnerElement) || !winnerElement.TryGetInt32(out var winner) || winner is not (1 or 2))
            {
                return JsonValidationResult<TieVoteReply>.Failure("winner must be 1 or 2.");
            }

            if (!TryReadReason(root, "reason", out var reason, out error))
            {
                return JsonValidationResult<TieVoteReply>.Failure(error!);
            }

            return JsonValidationResult<TieVoteReply>.Success(new TieVoteReply(winner, reason!));
        }
    }

    public static JsonValidationResult<LessonReply> ValidateJudgeLessons(
        string json,
        int existingLessonCount,
        NotesOptions? options = null,
        ILogger? logger = null)
    {
        options ??= new NotesOptions();
        if (!TryOpenObject(json, out var document, out var error))
        {
            return JsonValidationResult<LessonReply>.Failure(error!);
        }

        using (document)
        {
            var root = document.RootElement;
            root.TryGetProperty("reinforced", out var reinforcedElement);
            root.TryGetProperty("newLessons", out var newLessonsElement);
            var reinforced = new List<int>();
            var newLessons = new List<string>();
            var accepted = 0;
            var dropped = 0;
            if (reinforcedElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in reinforcedElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var index) && index >= 1 && index <= existingLessonCount)
                    {
                        reinforced.Add(index);
                        accepted++;
                    }
                    else
                    {
                        dropped++;
                        logger?.LogDebug("Ignoring invalid reinforced judge lesson number {LessonNumber}; valid range is 1 to {LessonCount}.", item.GetRawText(), existingLessonCount);
                    }
                }
            }
            else if (reinforcedElement.ValueKind != JsonValueKind.Undefined)
            {
                dropped++;
                logger?.LogDebug("Ignoring malformed reinforced judge lesson list.");
            }

            if (newLessonsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in newLessonsElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
                    {
                        dropped++;
                        logger?.LogDebug("Dropping a malformed or empty new judge lesson.");
                        continue;
                    }

                    if (newLessons.Count >= options.JudgeMaxNewLessons)
                    {
                        dropped++;
                        logger?.LogDebug("Dropping judge lesson because the update limit is {LessonLimit}.", options.JudgeMaxNewLessons);
                        continue;
                    }

                    var lesson = TruncateLesson(item.GetString()!, options.LessonMaxWords, out var truncated);
                    if (truncated)
                    {
                        logger?.LogDebug("Truncated a judge lesson to {WordLimit} words.", options.LessonMaxWords);
                    }

                    newLessons.Add(lesson);
                    accepted++;
                }
            }
            else if (newLessonsElement.ValueKind != JsonValueKind.Undefined)
            {
                dropped++;
                logger?.LogDebug("Ignoring malformed new judge lessons list.");
            }

            if (accepted == 0)
            {
                return JsonValidationResult<LessonReply>.Failure(
                    $"No valid lesson items remained after cleaning (0 accepted, {dropped} dropped).", accepted, dropped);
            }

            return JsonValidationResult<LessonReply>.Success(new LessonReply(reinforced, newLessons), accepted, dropped);
        }
    }

    public static JsonValidationResult<PlayerLessonReply> ValidatePlayerLessons(
        string json,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> currentLessons,
        IReadOnlyCollection<string> panelJudges,
        NotesOptions? options = null,
        ILogger? logger = null)
    {
        options ??= new NotesOptions();
        if (!TryOpenObject(json, out var document, out var error))
        {
            return JsonValidationResult<PlayerLessonReply>.Failure(error!);
        }

        using (document)
        {
            var root = document.RootElement;
            root.TryGetProperty("reinforced", out var reinforcedElement);
            var allowedScopes = new HashSet<string>(panelJudges, StringComparer.Ordinal) { "general" };
            var reinforced = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var accepted = 0;
            var dropped = 0;
            if (reinforcedElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var scope in reinforcedElement.EnumerateObject())
                {
                    if (!allowedScopes.Contains(scope.Name))
                    {
                        var invalidCount = scope.Value.ValueKind == JsonValueKind.Array ? scope.Value.GetArrayLength() : 1;
                        dropped += invalidCount;
                        logger?.LogDebug("Ignoring reinforced lesson values for unknown player lesson scope {Scope}.", scope.Name);
                        continue;
                    }

                    var existing = currentLessons.TryGetValue(scope.Name, out var lessons) ? lessons.Count : 0;
                    if (scope.Value.ValueKind != JsonValueKind.Array)
                    {
                        dropped++;
                        logger?.LogDebug("Ignoring malformed reinforced lesson values for scope {Scope}.", scope.Name);
                        continue;
                    }

                    var indexes = new List<int>();
                    foreach (var item in scope.Value.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var index) && index >= 1 && index <= existing)
                        {
                            indexes.Add(index);
                            accepted++;
                        }
                        else
                        {
                            dropped++;
                            logger?.LogDebug("Ignoring invalid reinforced player lesson number {LessonNumber} for scope {Scope}; valid range is 1 to {LessonCount}.", item.GetRawText(), scope.Name, existing);
                        }
                    }

                    reinforced[scope.Name] = indexes;
                }
            }
            else if (reinforcedElement.ValueKind != JsonValueKind.Undefined)
            {
                dropped++;
                logger?.LogDebug("Ignoring malformed player reinforced lesson scopes.");
            }

            root.TryGetProperty("newLessons", out var newLessonsElement);
            if (newLessonsElement.ValueKind != JsonValueKind.Array && newLessonsElement.ValueKind != JsonValueKind.Undefined)
            {
                dropped++;
                logger?.LogDebug("Ignoring malformed new player lessons list.");
            }
            var newLessons = new List<ScopedLesson>();
            if (newLessonsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in newLessonsElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object ||
                        !item.TryGetProperty("scope", out var scopeElement) || scopeElement.ValueKind != JsonValueKind.String ||
                        !item.TryGetProperty("text", out var textElement) || textElement.ValueKind != JsonValueKind.String)
                    {
                        dropped++;
                        logger?.LogDebug("Dropping a malformed player lesson item.");
                        continue;
                    }

                    var scope = scopeElement.GetString()!;
                    var text = textElement.GetString()!;
                    if (!allowedScopes.Contains(scope))
                    {
                        dropped++;
                        logger?.LogDebug("Dropping player lesson with unknown scope {Scope}.", scope);
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(text))
                    {
                        dropped++;
                        logger?.LogDebug("Dropping an empty player lesson in scope {Scope}.", scope);
                        continue;
                    }

                    if (newLessons.Count >= options.PlayerMaxNewLessons)
                    {
                        dropped++;
                        logger?.LogDebug("Dropping player lesson because the update limit is {LessonLimit}.", options.PlayerMaxNewLessons);
                        continue;
                    }

                    var lesson = TruncateLesson(text, options.LessonMaxWords, out var truncated);
                    if (truncated)
                    {
                        logger?.LogDebug("Truncated a player lesson to {WordLimit} words.", options.LessonMaxWords);
                    }

                    newLessons.Add(new ScopedLesson(scope, lesson));
                    accepted++;
                }
            }

            if (accepted == 0)
            {
                return JsonValidationResult<PlayerLessonReply>.Failure(
                    $"No valid lesson items remained after cleaning (0 accepted, {dropped} dropped).", accepted, dropped);
            }

            return JsonValidationResult<PlayerLessonReply>.Success(new PlayerLessonReply(reinforced, newLessons), accepted, dropped);
        }
    }

    private static string TruncateLesson(string lesson, int maxWords, out bool truncated)
    {
        var words = lesson.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        truncated = words.Length > maxWords;
        return truncated ? string.Join(" ", words.Take(maxWords)) : lesson.Trim();
    }

    public static JsonValidationResult<HostBracketReply> ValidateHostBracket(string json)
    {
        if (!TryOpenObject(json, out var document, out var error))
        {
            return JsonValidationResult<HostBracketReply>.Failure(error!);
        }

        using (document)
        {
            var root = document.RootElement;
            if (!root.TryGetProperty("structure", out var structureElement) || structureElement.ValueKind != JsonValueKind.String ||
                !Enum.TryParse<TournamentStructure>(structureElement.GetString(), ignoreCase: false, out var structure) ||
                !Enum.GetNames<TournamentStructure>().Contains(structureElement.GetString(), StringComparer.Ordinal))
            {
                return JsonValidationResult<HostBracketReply>.Failure("structure must be knockout, round_robin, or round_robin_final.");
            }

            if (!root.TryGetProperty("finalists", out var finalistsElement) || !finalistsElement.TryGetInt32(out var finalists) || finalists != 2)
            {
                return JsonValidationResult<HostBracketReply>.Failure("finalists must be 2.");
            }

            if (!root.TryGetProperty("summary", out var summaryElement) || summaryElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(summaryElement.GetString()))
            {
                return JsonValidationResult<HostBracketReply>.Failure("summary is required.");
            }

            return JsonValidationResult<HostBracketReply>.Success(
                new HostBracketReply(structure.ToString(), finalists, summaryElement.GetString()!));
        }
    }

    private static bool TryOpenObject(string json, out JsonDocument document, out string? error)
    {
        try
        {
            document = JsonDocument.Parse(ReplyCleaner.StripCodeFences(json));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                document.Dispose();
                document = null!;
                error = "The JSON reply must be an object.";
                return false;
            }

            error = null;
            return true;
        }
        catch (JsonException)
        {
            document = null!;
            error = "The reply is not valid JSON.";
            return false;
        }
    }

    private static bool TryReadScore(JsonElement root, string propertyName, out JudgeScore? score, out string? error)
    {
        score = null;
        if (!root.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.Object)
        {
            error = $"{propertyName} is required and must be an object.";
            return false;
        }

        if (!element.TryGetProperty("score", out var scoreElement) || !scoreElement.TryGetDecimal(out var value) ||
            value < 0m || value > 10m || decimal.Round(value, 1) != value)
        {
            error = $"{propertyName}.score must be from 0.0 to 10.0 with at most one decimal place.";
            return false;
        }

        if (!TryReadReason(element, "reason", out var reason, out error))
        {
            error = $"{propertyName}.{error}";
            return false;
        }

        score = new JudgeScore(value, reason!);
        return true;
    }

    private static bool TryReadReason(JsonElement element, string propertyName, out string? reason, out string? error)
    {
        reason = null;
        if (!element.TryGetProperty(propertyName, out var reasonElement) || reasonElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(reasonElement.GetString()))
        {
            error = $"{propertyName} is required.";
            return false;
        }

        reason = reasonElement.GetString()!;
        if (WordCounter.Count(reason) > 50)
        {
            error = $"{propertyName} must be 50 words or fewer.";
            return false;
        }

        error = null;
        return true;
    }

    private static bool TryReadIndexes(JsonElement root, string propertyName, int existingLessonCount, out List<int>? indexes, out string? error)
    {
        indexes = null;
        if (!root.TryGetProperty(propertyName, out var element))
        {
            error = $"{propertyName} is required.";
            return false;
        }

        return TryReadIndexes(element, existingLessonCount, out indexes, out error);
    }

    private static bool TryReadIndexes(JsonElement element, int existingLessonCount, out List<int>? indexes, out string? error)
    {
        indexes = null;
        if (element.ValueKind != JsonValueKind.Array)
        {
            error = "must be an array of existing lesson numbers.";
            return false;
        }

        var values = new List<int>();
        foreach (var item in element.EnumerateArray())
        {
            if (!item.TryGetInt32(out var index) || index < 1 || index > existingLessonCount)
            {
                error = $"lesson numbers must be between 1 and {existingLessonCount}.";
                return false;
            }

            values.Add(index);
        }

        indexes = values;
        error = null;
        return true;
    }

    private static bool TryReadStringArray(JsonElement root, string propertyName, out List<string> values, out string? error)
    {
        values = [];
        if (!root.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.Array)
        {
            error = $"{propertyName} must be an array.";
            return false;
        }

        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
            {
                error = $"{propertyName} must contain non-empty strings.";
                return false;
            }

            values.Add(item.GetString()!);
        }

        error = null;
        return true;
    }
}
