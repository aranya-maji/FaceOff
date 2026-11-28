using FaceOff_Backend.Contracts;
using FaceOff_Backend.Options;

namespace FaceOff_Backend.Services.Validation;

public static class LibraryInputValidator
{
    public static List<FieldError> ValidateProfile(string? name, string? persona, string? taste, LimitsOptions limits)
    {
        var errors = new List<FieldError>();
        if (string.IsNullOrWhiteSpace(name))
        {
            errors.Add(new FieldError("name", "Name is required."));
        }
        else
        {
            if (name.Length > limits.MaxNameLength)
            {
                errors.Add(new FieldError("name", $"Name must be {limits.MaxNameLength} characters or fewer."));
            }

            if (name.Any(character => !char.IsLetterOrDigit(character) && character is not (' ' or '-' or '_' or '\'')))
            {
                errors.Add(new FieldError("name", "Name may contain only letters, digits, spaces, hyphens, underscores, and apostrophes."));
            }
        }

        ValidateText(persona, "persona", limits.MaxPersonaLength, errors);
        ValidateText(taste, "taste", limits.MaxTasteLength, errors);
        return errors;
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
