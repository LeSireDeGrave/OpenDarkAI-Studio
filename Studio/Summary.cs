using System.Text;
using System.Text.RegularExpressions;

namespace Studio;

internal sealed record SummaryPassage(int Start, string Text, string? Wording = null);

internal static partial class Summary
{
    internal const int ExtractLimit = 120_000;

    [GeneratedRegex(@"[.!?。！？]+(?=\s|$)|[\r\n]+")]
    private static partial Regex Boundaries();

    [GeneratedRegex(@"\p{L}{4,}")]
    private static partial Regex Words();

    internal static int Prefix(string source, int maxUnits, int maxBytes)
    {
        var low = 0;
        var high = Math.Min(source.Length, maxUnits);
        while (low < high)
        {
            var middle = low + (high - low + 1) / 2;
            if (Encoding.UTF8.GetByteCount(source.AsSpan(0, middle)) <= maxBytes) low = middle;
            else high = middle - 1;
        }
        if (low < source.Length && low > 0 && char.IsHighSurrogate(source[low - 1])) low--;
        return low;
    }

    internal static SummaryPassage[] Extract(string source, CancellationToken token)
    {
        var passages = new List<SummaryPassage>();
        var start = 0;
        foreach (var boundary in Boundaries().EnumerateMatches(source))
        {
            token.ThrowIfCancellationRequested();
            AddPassages(boundary.Index + boundary.Length);
        }
        AddPassages(source.Length);
        var candidates = passages.Select(p => (Passage: p, Words: Words().Matches(p.Text)
            .Select(m => m.Value.ToLowerInvariant()).Distinct().ToArray())).ToArray();
        var counts = candidates.SelectMany(c => c.Words).GroupBy(w => w)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return candidates.Select(c => (c.Passage,
                Score: c.Words.Sum(w => Math.Log(1 + counts[w])) / Math.Sqrt(Math.Max(1, c.Words.Length))))
            .OrderByDescending(c => c.Score).ThenBy(c => c.Passage.Start).Take(5)
            .Select(c => c.Passage).OrderBy(p => p.Start).ToArray();

        void AddPassages(int end)
        {
            while (start < end)
            {
                token.ThrowIfCancellationRequested();
                var next = Math.Min(start + 480, end);
                if (next < end)
                {
                    if (char.IsHighSurrogate(source[next - 1])) next--;
                    var split = next;
                    while (split > start + 320 && !char.IsWhiteSpace(source[split - 1])) split--;
                    if (split > start + 320) next = split;
                }
                var span = source.AsSpan(start, next - start);
                var text = span.Trim();
                if (!text.IsEmpty)
                    passages.Add(new SummaryPassage(start + span.Length - span.TrimStart().Length, text.ToString()));
                start = next;
            }
        }
    }
}
