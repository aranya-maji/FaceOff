using FaceOff_Backend.Contracts;
using FaceOff_Backend.Domain;
using FaceOff_Backend.Options;

namespace FaceOff_Backend.Services.Validation;

public sealed class SetupValidator(LimitsOptions? limits = null)
{
    private readonly LimitsOptions _limits = limits ?? new LimitsOptions();
    private static readonly string[] Aggregations = ["average", "sum", "highest", "median", "trimmed_average"];

    public List<FieldError> Validate(TournamentSetup setup, IReadOnlyCollection<Topic> topics)
    {
        var errors = new List<FieldError>();
        var judges = setup.Judges ?? [];
        var players = setup.Players ?? [];
        ValidateName(setup.HostName, "hostName", errors);

        if (judges.Count < _limits.MinJudges || judges.Count > _limits.MaxJudges)
        {
            errors.Add(new FieldError("judges", $"Judge count must be between {_limits.MinJudges} and {_limits.MaxJudges}."));
        }
        else if (judges.Count % 2 == 0)
        {
            errors.Add(new FieldError("judges", "Judge count must be odd."));
        }

        if (players.Count < _limits.MinPlayers || players.Count > _limits.MaxPlayers)
        {
            errors.Add(new FieldError("players", $"Player count must be between {_limits.MinPlayers} and {_limits.MaxPlayers}."));
        }

        var names = new List<(string? Name, string Field)> { (setup.HostName, "hostName") };
        for (var index = 0; index < judges.Count; index++)
        {
            var judge = judges[index];
            var nameField = $"judges[{index}].name";
            if (judge is null)
            {
                errors.Add(new FieldError(nameField, "Judge is required."));
                continue;
            }

            ValidateName(judge.Name, nameField, errors);
            ValidateText(judge.Persona, $"judges[{index}].persona", _limits.MaxPersonaLength, errors);
            ValidateText(judge.Taste, $"judges[{index}].taste", _limits.MaxTasteLength, errors);
            names.Add((judge.Name, nameField));
        }

        for (var index = 0; index < players.Count; index++)
        {
            var player = players[index];
            var nameField = $"players[{index}].name";
            if (player is null)
            {
                errors.Add(new FieldError(nameField, "Player is required."));
                continue;
            }

            ValidateName(player.Name, nameField, errors);
            ValidateText(player.Persona, $"players[{index}].persona", _limits.MaxPersonaLength, errors);
            ValidateText(player.Taste, $"players[{index}].taste", _limits.MaxTasteLength, errors);
            names.Add((player.Name, nameField));
        }

        foreach (var duplicateGroup in names
                     .Where(item => !string.IsNullOrWhiteSpace(item.Name))
                     .GroupBy(item => item.Name!, StringComparer.OrdinalIgnoreCase)
                     .Where(group => group.Count() > 1))
        {
            foreach (var item in duplicateGroup)
            {
                errors.Add(new FieldError(item.Field, $"The name '{duplicateGroup.Key}' must be unique across the host, judges, and players."));
            }
        }

        if (string.IsNullOrWhiteSpace(setup.Topic) ||
            !topics.Any(topic => string.Equals(topic.Name, setup.Topic, StringComparison.Ordinal)))
        {
            errors.Add(new FieldError("topic", "Topic must match a topic in Topics.json."));
        }

        if (string.IsNullOrWhiteSpace(setup.Aggregation) || !Aggregations.Contains(setup.Aggregation, StringComparer.Ordinal))
        {
            errors.Add(new FieldError("aggregation", "Aggregation must be average, sum, highest, median, or trimmed_average."));
        }
        else if (setup.Aggregation is "median" or "trimmed_average" && judges.Count < 3)
        {
            errors.Add(new FieldError("aggregation", "Median and trimmed_average require at least three judges."));
        }

        return errors;
    }

    private void ValidateName(string? name, string field, List<FieldError> errors)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add(new FieldError(field, "Name is required."));
            return;
        }

        if (name.Length > _limits.MaxNameLength)
        {
            errors.Add(new FieldError(field, $"Name must be {_limits.MaxNameLength} characters or fewer."));
        }

        if (name.Any(character => !char.IsLetterOrDigit(character) && character is not (' ' or '-' or '_' or '\'')))
        {
            errors.Add(new FieldError(field, "Name may contain only letters, digits, spaces, hyphens, underscores, and apostrophes."));
        }
    }

    private static void ValidateText(string? value, string field, int maximumLength, List<FieldError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new FieldError(field, $"{field} is required."));
        }
        else if (value.Length > maximumLength)
        {
            errors.Add(new FieldError(field, $"{field} must be {maximumLength} characters or fewer."));
        }
    }
}
