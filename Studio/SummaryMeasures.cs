using System.Text.RegularExpressions;

namespace Studio;

internal static partial class SummaryMeasures
{
    // SI symbols are case-sensitive. Prefixes use exact powers of ten.
    private const string ConvertedSymbols = "kWh|MWh|mWh|Wh|kAh|mAh|Ah|kW|MW|mW|W|kV|mV|V|kA|mA|A|kHz|MHz|Hz|kΩ|MΩ|Ω|kPa|Pa";
    private const string LiteralSymbols = @"m[²³]|mL|mm|mg|ms|µs|μs|ns|kVA|kvar|var|VA|dB|eV|mol|bar|mbar|mmHg|°[CF]|[A-Z]{1,5}|[gsm]";
    internal const string Units = @"(?-i:" + ConvertedSymbols + "|" + LiteralSymbols +
        @")(?:[²³]|\^[+-]?\d+)?(?:\s*[/·⋅]\s*[\p{L}°][\p{L}\p{N}°^⁻-]*)*|amp[eè]res?[- ]heures?|watts?[- ]heures?|volts?|amp[eè]res?|watts?";

    internal sealed record Measure(string Value, HashSet<string> Context);

    private static readonly Dictionary<string, (string Unit, int Scale)> Symbols = new(StringComparer.Ordinal)
    {
        ["V"] = ("volt", 0), ["mV"] = ("volt", -3), ["kV"] = ("volt", 3),
        ["A"] = ("ampere", 0), ["mA"] = ("ampere", -3), ["kA"] = ("ampere", 3),
        ["W"] = ("watt", 0), ["mW"] = ("watt", -3), ["kW"] = ("watt", 3), ["MW"] = ("watt", 6),
        ["Wh"] = ("watt-hour", 0), ["mWh"] = ("watt-hour", -3), ["kWh"] = ("watt-hour", 3), ["MWh"] = ("watt-hour", 6),
        ["Ah"] = ("ampere-hour", 0), ["mAh"] = ("ampere-hour", -3), ["kAh"] = ("ampere-hour", 3),
        ["Hz"] = ("hertz", 0), ["kHz"] = ("hertz", 3), ["MHz"] = ("hertz", 6),
        ["Ω"] = ("ohm", 0), ["kΩ"] = ("ohm", 3), ["MΩ"] = ("ohm", 6),
        ["Pa"] = ("pascal", 0), ["kPa"] = ("pascal", 3)
    };

    [GeneratedRegex(@"(?:[,;:](?!\d)|[()]|\b(?:et|ou|mais|and|or|but)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Boundaries();

    [GeneratedRegex(@"^(?:" + LiteralSymbols + ")$", RegexOptions.CultureInvariant)]
    private static partial Regex LiteralUnit();

    internal static string? Value(string number, string symbol, string foldedUnit)
    {
        if (symbol.IndexOfAny(['/', '·', '⋅', '^']) >= 0 || (symbol.Length > 0 && symbol[^1] is '²' or '³' && symbol is not ("m²" or "m³")))
            return number + ":" + string.Concat(symbol.Where(character => !char.IsWhiteSpace(character)));
        if (!Symbols.TryGetValue(symbol, out var measure))
        {
            measure = foldedUnit switch
            {
                "volt" or "volts" => ("volt", 0),
                "ampere" or "amperes" => ("ampere", 0),
                "watt" or "watts" => ("watt", 0),
                "watt-heure" or "watt-heures" or "watts-heures" or "watt heure" or "watt heures" or "watts heures"
                    => ("watt-hour", 0),
                "ampere-heure" or "ampere-heures" or "amperes-heures" or "ampere heure" or "ampere heures" or "amperes heures"
                    => ("ampere-hour", 0),
                "°c" or "kg" or "km" or "cm" or "m²" or "m³" or "m3" or "litre" or "litres"
                    => (foldedUnit switch { "m3" => "m³", "litres" => "litre", _ => foldedUnit }, 0),
                _ => LiteralUnit().IsMatch(symbol) ? ("symbol:" + symbol, 0) : default
            };
        }
        if (measure.Unit is null) return null;

        var prefix = number.StartsWith('-') || number.StartsWith('±') ? number[..1] : "";
        var unsigned = number[prefix.Length..];
        var point = unsigned.IndexOf('.');
        var fractionalDigits = point < 0 ? 0 : unsigned.Length - point - 1;
        var digits = unsigned.Replace(".", "", StringComparison.Ordinal).TrimStart('0');
        if (digits.Length == 0) return "0:" + measure.Unit;
        var significant = digits.TrimEnd('0');
        var exponent = measure.Scale - fractionalDigits + digits.Length - significant.Length;
        return FormattableString.Invariant($"{prefix}{significant}e{exponent}:{measure.Unit}");
    }

    internal static Measure[] Describe(string text, (Match Match, string? Value)[] amounts, Func<string, HashSet<string>> terms)
    {
        var physical = amounts.Where(amount => amount.Value is not null).ToArray();
        if (physical.Length == 0) return [];
        var boundaries = Boundaries().Matches(text).Cast<Match>().ToArray();
        var measures = new Measure[physical.Length];
        for (var index = 0; index < physical.Length; index++)
        {
            var (amount, value) = physical[index];
            var end = amount.Index + amount.Length;
            var from = index == 0 ? 0 : physical[index - 1].Match.Index + physical[index - 1].Match.Length;
            var to = index + 1 == physical.Length ? text.Length : physical[index + 1].Match.Index;
            foreach (var boundary in boundaries)
            {
                if (boundary.Index + boundary.Length <= amount.Index) from = Math.Max(from, boundary.Index + boundary.Length);
                else if (boundary.Index >= end) { to = Math.Min(to, boundary.Index); break; }
            }
            var context = terms(text[from..amount.Index] + " " + text[end..to]);
            context.ExceptWith(["regl", "fixe", "vaut", "egal", "mesu"]);
            measures[index] = new(value!, context);
        }
        return measures;
    }

    internal static bool Covers(IEnumerable<Measure> required, IEnumerable<Measure> available)
    {
        var options = available.ToArray();
        return required.All(measure => options.Any(candidate =>
            measure.Value == candidate.Value && measure.Context.SetEquals(candidate.Context)));
    }
}
