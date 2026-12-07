using System.Globalization;

namespace Odai;

public sealed record DeterministicInput(string Operation, decimal? Left, decimal? Right, decimal? Value,
    string? From, string? To, string? Date, string? EndDate, int? Days, decimal[]? Values, string? Comparison);

public static class Deterministic
{
    private static readonly IReadOnlyDictionary<string, (string Dimension, decimal Factor)> Units =
        new Dictionary<string, (string, decimal)>(StringComparer.Ordinal)
        {
            ["mm"] = ("length", 0.001m), ["cm"] = ("length", 0.01m), ["m"] = ("length", 1m), ["km"] = ("length", 1000m),
            ["g"] = ("mass", 0.001m), ["kg"] = ("mass", 1m), ["s"] = ("time", 1m), ["min"] = ("time", 60m),
            ["h"] = ("time", 3600m), ["day"] = ("time", 86400m)
        };

    public static object Run(DeterministicInput input)
    {
        try
        {
            object result = input.Operation switch
            {
                "add" or "subtract" or "multiply" or "divide" when input.Left is decimal left && input.Right is decimal right =>
                    new Calculation(input.Operation, left, right).Evaluate(),
                "convert" => Convert(input),
                "date_add_days" when input.Days is int days => Iso(input.Date).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                "date_diff_days" => Iso(input.EndDate).DayNumber - Iso(input.Date).DayNumber,
                "statistics" => Stats(input.Values),
                "threshold" when input.Left is decimal value && input.Right is decimal threshold =>
                    input.Comparison switch
                    {
                        "lt" => value < threshold, "lte" => value <= threshold,
                        "eq" => value == threshold, "gte" => value >= threshold, "gt" => value > threshold,
                        _ => throw Invalid()
                    },
                _ => throw Invalid()
            };
            return new { mode = "DETERMINISTIC", result };
        }
        catch (Exception e) when (e is OverflowException or ArgumentOutOfRangeException) { throw Invalid(); }
    }

    private static decimal Convert(DeterministicInput input)
    {
        if (input.Value is not decimal value || input.From is null || input.To is null ||
            !Units.TryGetValue(input.From, out var from) || !Units.TryGetValue(input.To, out var to) ||
            from.Dimension != to.Dimension) throw Invalid();
        return value * from.Factor / to.Factor;
    }

    private static DateOnly Iso(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : throw Invalid();

    private static object Stats(decimal[]? values)
    {
        if (values is not { Length: > 0 and <= 1000 }) throw Invalid();
        var ordered = values.Order().ToArray();
        var mid = ordered.Length / 2;
        var median = ordered[mid];
        if (ordered.Length % 2 == 0)
        {
            var lower = ordered[mid - 1];
            var upper = ordered[mid];
            median = lower < 0 && upper > 0 ? (lower + upper) / 2 : lower + (upper - lower) / 2;
        }
        return new { count = ordered.Length, min = ordered[0], max = ordered[^1], mean = ordered.Average(), median };
    }

    private static ApiFault Invalid() => new(422, "invalid_deterministic", "Opération ou valeurs hors du domaine calculable.");
}
