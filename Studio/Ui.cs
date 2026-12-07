using System.Globalization;
using Avalonia.Platform;

namespace Studio;

internal static class Ui
{
    internal static readonly string[] Languages = ["fr", "en", "de", "es", "it"];
    private static string current = "fr";
    internal static CultureInfo Culture => CultureInfo.GetCultureInfo(current);
    internal static string Name(string id) => id switch
    { "en" => "English", "de" => "Deutsch", "es" => "Español", "it" => "Italiano", _ => "Français" };
    private static readonly Dictionary<string, string[]> entries = new(StringComparer.Ordinal);

    internal static void Load(string? language)
    {
        current = Languages.Contains(language) ? language! : "fr";
        using var stream = AssetLoader.Open(new Uri("avares://OpenDarkAI.Studio/Assets/interface.tsv"));
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            var cells = line.Split('\t');
            if (cells.Length == 5) entries.Add(cells[0], cells);
        }
    }

    internal static string T(string french)
    {
        var index = Array.IndexOf(Languages, current);
        return entries.TryGetValue(french, out var variants) && !string.IsNullOrEmpty(variants[index])
            ? variants[index] : french;
    }

    internal static string F(string french, params object?[] values) => string.Format(Culture, T(french), values);
}
