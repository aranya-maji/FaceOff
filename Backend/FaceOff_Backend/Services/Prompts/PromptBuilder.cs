using System.Globalization;
using System.Text.Json;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Services.Notes;

namespace FaceOff_Backend.Services.Prompts;

public static class PromptBuilder
{
    public static PromptPair BuildJudgeScoring(
        Judge judge,
        string topicName,
        string topicDescription,
        IReadOnlyList<string> judgeNotes,
        string globalStipulation,
        string roundStipulation,
        string entry1,
        string entry2)
    {
        var system = BuildJudgeSystem(judge, topicName, judgeNotes);
        var user = $"Topic: {topicDescription}\n" +
                   $"Rules for this round: {FormatRules(globalStipulation, roundStipulation)}\n" +
                   "Entries that break a rule must score lower.\n\n" +
                   "Score each entry from 0.0 to 10.0, with at most one decimal.\n" +
                   "Give a reason of 50 words or fewer for each.\n\n" +
                   $"ENTRY 1:\n{entry1}\n\n" +
                   $"ENTRY 2:\n{entry2}\n\n" +
                   "Reply with JSON only:\n" +
                   "{\"entry1\":{\"reason\":\"...\",\"score\":0.0},\"entry2\":{\"reason\":\"...\",\"score\":0.0}}";
        return new PromptPair(system, user);
    }

    public static PromptPair BuildTieVote(
        Judge judge,
        string topicName,
        string topicDescription,
        IReadOnlyList<string> judgeNotes,
        string globalStipulation,
        string roundStipulation,
        string entry1,
        string entry2)
    {
        var system = BuildJudgeSystem(judge, topicName, judgeNotes);
        var user = $"Topic: {topicDescription}\n" +
                   $"Rules for this round: {FormatRules(globalStipulation, roundStipulation)}\n\n" +
                   "The two entries ended with equal totals. Choose which entry advances.\n" +
                   "Give a reason of 50 words or fewer.\n\n" +
                   $"ENTRY 1:\n{entry1}\n\n" +
                   $"ENTRY 2:\n{entry2}\n\n" +
                   "Reply with JSON only:\n" +
                   "{\"winner\":1,\"reason\":\"...\"}";
        return new PromptPair(system, user);
    }

    public static PromptPair BuildJudgeLessonUpdate(Judge judge, string topicName, JudgeLessonContext context)
    {
        var system = BuildJudgeSystem(judge, topicName, context.CurrentNotes);
        var example = context.CurrentNotes.Count == 0
            ? "You have no notes yet, so use an empty list for reinforced.\n" +
              "{\"reinforced\":[],\"newLessons\":[\"<one lesson about entries>\"]}"
            : $"Valid note numbers are 1 to {context.CurrentNotes.Count}.\n" +
              $"{{\"reinforced\":[1],\"newLessons\":[\"<one lesson about entries>\"]}}";
        var user = $"Your current notes:\n{FormatNumbered(context.CurrentNotes)}\n\n" +
                   "You just scored this match (labels are anonymous):\n" +
                   $"Entry 1 scored {FormatScore(context.Entry1Score)}: {context.Entry1Reason}\n" +
                   $"Entry 2 scored {FormatScore(context.Entry2Score)}: {context.Entry2Reason}\n" +
                   $"Result: Entry {context.WinningEntry} won.\n\n" +
                   "Update your notes to keep your scoring consistent in later rounds\n" +
                   "(for example what earned a high or low score). Describe qualities of\n" +
                   "entries only. Never mention names of people. Each lesson must be 30 words or fewer.\n\n" +
                   "Reply with JSON only. Use only valid note numbers.\n" +
                   example;
        return new PromptPair(system, user);
    }

    public static PromptPair BuildPlayerEntry(
        Player player,
        string topicName,
        string topicDescription,
        int maxWords,
        IReadOnlyCollection<string> panelJudges,
        string globalStipulation,
        string roundStipulation,
        int playerNumber,
        string? firstPlayerEntry = null)
    {
        if (playerNumber is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(playerNumber), "Player number must be 1 or 2.");
        }

        var system = BuildPlayerSystem(player, topicName, panelJudges);
        var user = $"Topic: {topicDescription}\n" +
                   $"Rules for this round: {FormatRules(globalStipulation, roundStipulation)}\n";
        if (playerNumber == 2)
        {
            user += $"\nYour opponent already performed:\n{firstPlayerEntry ?? string.Empty}\n" +
                    "Write your own original entry. Do not repeat their ideas.\n";
        }

        user += $"Write your entry now. Output only the entry, with no introduction or commentary.\n" +
                $"Keep it STRICTLY UNDER {maxWords} words.";
        return new PromptPair(system, user);
    }

    public static PromptPair BuildPlayerLessonUpdate(PlayerLessonContext context)
    {
        var system = BuildPlayerSystem(context.Player, context.TopicName, context.PanelJudges, context.CurrentNotes);
        var notes = LessonNotesManager.GetPlayerNotesForPrompt(context.CurrentNotes, context.PanelJudges);
        var existingScopes = new List<string>();
        if (notes.General.Count > 0)
        {
            existingScopes.Add("general");
        }

        existingScopes.AddRange(notes.JudgeSpecific.Where(item => item.Value.Count > 0).Select(item => item.Key));
        var user = $"Your current lessons:\n" +
                   $"General: {FormatNumbered(notes.General)}\n";
        foreach (var (judge, judgeNotes) in notes.JudgeSpecific.Where(item => item.Value.Count > 0))
        {
            user += $"About {judge}: {FormatNumbered(judgeNotes)}\n";
        }

        user += $"\nAllowed scopes: {string.Join(", ", new[] { "general" }.Concat(context.PanelJudges))}.\n" +
                "Judge-specific lessons are optional; add them only for what that specific judge clearly liked or disliked.\n";
        var example = existingScopes.Count == 0
            ? "You have no lessons yet, so use {} for reinforced.\n" +
              "{\"reinforced\":{},\"newLessons\":[{\"scope\":\"general\",\"text\":\"<lesson>\"}]}"
            : $"Valid existing lesson numbers by scope: {string.Join("; ", existingScopes.Select(scope => $"{scope}: 1 to {GetLessonCount(notes, scope)}"))}.\n" +
              $"{{\"reinforced\":{{{string.Join(",", existingScopes.Select(scope => $"{JsonSerializer.Serialize(scope)}:[1]"))}}}," +
              "\"newLessons\":[{\"scope\":\"general\",\"text\":\"<lesson>\"}]}";

        user += $"\nA match just finished. {(context.PlayerCompeted ? "You competed." : "You watched.")}\n" +
                $"Entry by {context.PlayerA}: {context.EntryA}\n" +
                $"Entry by {context.PlayerB}: {context.EntryB}\n" +
                $"Scores and judge reasons: {FormatPlayerJudgeScores(context)}\n" +
                $"Winner: {context.Winner}\n\n" +
                "Update your lessons for future rounds. Each lesson is 30 words or fewer.\n" +
                "Reply with JSON only. Include only real panel judge names as scopes.\n" +
                example;
        return new PromptPair(system, user);
    }

    public static PromptPair BuildHostBracket(string hostName, string topicName, IReadOnlyList<string> playerNames, string formatText)
    {
        var system = BuildHostSystem(hostName, topicName);
        var user = $"Players: {string.Join(", ", playerNames)}\n" +
                   $"Requested format: \"{formatText}\"\n\n" +
                   "Choose one structure: \"knockout\", \"round_robin\" or \"round_robin_final\".\n" +
                   "If the request is unclear, pick the closest one and explain in the summary.\n" +
                   "Reply with JSON only:\n" +
                   "{\"structure\":\"knockout\",\"finalists\":2,\"summary\":\"One sentence describing the format.\"}";
        return new PromptPair(system, user);
    }

    public static PromptPair BuildHostOpening(HostOpeningContext context)
    {
        var system = BuildHostSystem(context.HostName, context.TopicName);
        var judges = string.Join("; ", context.Judges.Select(judge => $"{judge.Name}: {judge.Persona}"));
        var players = string.Join("; ", context.Players.Select(player => $"{player.Name}: {player.Persona}"));
        var user = $"Topic: {context.TopicDescription}\n" +
                   $"Judges: {judges}\n" +
                   $"Players: {players}\n" +
                   $"Bracket summary: {context.BracketSummary}\n" +
                   $"Effective stipulations: {context.EffectiveStipulations}\n\n" +
                   "Give the tournament opening narration in 100 words or fewer.";
        return new PromptPair(system, user);
    }

    public static PromptPair BuildHostMatchIntro(HostMatchIntroContext context)
    {
        var system = BuildHostSystem(context.HostName, context.TopicName);
        var user = $"Round: {context.Round}\n" +
                   $"Players: {context.PlayerA} and {context.PlayerB}\n" +
                   $"Effective stipulations: {context.EffectiveStipulations}\n\n" +
                   "Introduce this match in 50 words or fewer.";
        return new PromptPair(system, user);
    }

    public static PromptPair BuildHostResult(HostResultContext context)
    {
        var system = BuildHostSystem(context.HostName, context.TopicName);
        var user = $"Winner: {context.Winner}\n" +
                   $"Loser: {context.Loser}\n" +
                   $"Aggregated values: {context.Winner} {FormatScore(context.WinnerAggregate)}, {context.Loser} {FormatScore(context.LoserAggregate)}\n" +
                   $"Tie vote used: {context.TieVoteUsed.ToString().ToLowerInvariant()}\n\n" +
                   $"Announce the code-computed result, naming {context.Winner} as the winner. Keep it to 80 words or fewer.";
        return new PromptPair(system, user);
    }

    public static PromptPair BuildHostChampion(HostChampionContext context)
    {
        var system = BuildHostSystem(context.HostName, context.TopicName);
        var winningPath = context.Path.Where(item => item.Won).ToArray();
        var path = winningPath.Length == 0
            ? "No wins recorded."
            : string.Join("\n", winningPath.Select(item =>
                $"Round {item.Round} vs {item.Opponent}: won, aggregate {FormatScore(item.ChampionAggregate)}."));
        var user = $"Champion: {context.Champion}\n" +
                   $"Champion's path and match scores:\n{path}\n\n" +
                   $"Announce {context.Champion} as champion in 100 words or fewer.";
        return new PromptPair(system, user);
    }

    private static string BuildJudgeSystem(Judge judge, string topicName, IReadOnlyList<string> notes) =>
        $"You are {judge.Name}, a judge in a {topicName} competition.\n" +
        $"Persona: {judge.Persona}\n" +
        $"Taste: {judge.Taste}\n" +
        "Your notes from earlier rounds of this tournament:\n" +
        $"{FormatNumbered(notes, "none yet")}\n" +
        "Judge honestly according to your persona and taste.\n" +
        "Use your notes only to keep your scoring consistent across rounds.";

    private static string BuildPlayerSystem(
        Player player,
        string topicName,
        IReadOnlyCollection<string> panelJudges,
        PlayerTopicNotes? notesOverride = null)
    {
        var notes = notesOverride is null
            ? LessonNotesManager.GetPlayerNotesForPrompt(player, topicName, panelJudges)
            : LessonNotesManager.GetPlayerNotesForPrompt(notesOverride, panelJudges);
        var judgeNotes = string.Concat(notes.JudgeSpecific.Select(item => $"About {item.Key}: {FormatNumbered(item.Value)}\n"));
        return $"You are {player.Name}, a competitor in a {topicName} competition.\n" +
               $"Persona: {player.Persona}\n" +
               $"Taste: {player.Taste}\n" +
               $"Your strong topics: {(player.StrongTopics.Count == 0 ? "none" : string.Join(", ", player.StrongTopics))}\n" +
               "Lessons you've learned on this topic:\n" +
               $"{FormatNumbered(notes.General, "none yet")}\n" +
               judgeNotes +
               "Apply the lessons where they help, and stay true to your persona.";
    }

    private static string BuildHostSystem(string hostName, string topicName) =>
        $"You are {hostName}, the host of a {topicName} tournament.\n" +
        "You plan the tournament structure. You never score or judge.";

    private static string FormatNumbered(IReadOnlyList<string> lessons, string emptyText = "none yet") =>
        lessons.Count == 0
            ? emptyText
            : string.Join("\n", lessons.Select((lesson, index) => $"{index + 1}. {lesson}"));

    private static string FormatRules(string globalStipulation, string roundStipulation) =>
        string.Join(" ", new[] { globalStipulation, roundStipulation }.Where(value => !string.IsNullOrWhiteSpace(value)));

    private static string FormatPlayerJudgeScores(PlayerLessonContext context) =>
        string.Join("; ", context.JudgeScoresAndReasons.Select(score =>
            $"{score.JudgeName}: {context.PlayerA} {FormatScore(score.PlayerAScore)} ({score.PlayerAReason}); " +
            $"{context.PlayerB} {FormatScore(score.PlayerBScore)} ({score.PlayerBReason})"));

    private static string FormatScore(decimal score) => score.ToString("0.##", CultureInfo.InvariantCulture);

    private static int GetLessonCount(PlayerPromptNotes notes, string scope) =>
        scope == "general" ? notes.General.Count : notes.JudgeSpecific[scope].Count;
}
