using FaceOff_Backend.Domain;

namespace FaceOff_Backend.Services.Scoring;

public static class Aggregator
{
    public static decimal Aggregate(AggregationType aggregationType, IReadOnlyCollection<decimal> scores)
    {
        if (scores.Count == 0)
        {
            throw new ArgumentException("At least one score is required.", nameof(scores));
        }

        var ordered = scores.Order().ToArray();
        decimal result = aggregationType switch
        {
            AggregationType.average => scores.Average(),
            AggregationType.sum => scores.Sum(),
            AggregationType.highest => ordered[^1],
            AggregationType.median when ordered.Length % 2 == 1 => ordered[ordered.Length / 2],
            AggregationType.median => throw new ArgumentException("Median requires an odd number of scores.", nameof(scores)),
            AggregationType.trimmed_average when ordered.Length >= 3 => ordered[1..^1].Average(),
            AggregationType.trimmed_average => throw new ArgumentException("Trimmed average requires at least three scores.", nameof(scores)),
            _ => throw new ArgumentOutOfRangeException(nameof(aggregationType), aggregationType, "Unknown aggregation type.")
        };

        return decimal.Round(result, 2);
    }

    public static decimal Aggregate(string aggregationType, IReadOnlyCollection<decimal> scores)
    {
        if (!Enum.TryParse<AggregationType>(aggregationType, ignoreCase: false, out var parsed) ||
            !Enum.GetNames<AggregationType>().Contains(aggregationType, StringComparer.Ordinal))
        {
            throw new ArgumentException("Unknown aggregation type.", nameof(aggregationType));
        }

        return Aggregate(parsed, scores);
    }

    public static int Compare(decimal first, decimal second) =>
        decimal.Compare(decimal.Round(first, 2), decimal.Round(second, 2));
}
