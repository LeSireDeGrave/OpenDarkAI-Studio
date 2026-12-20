using System.Text;
using System.Text.RegularExpressions;

namespace Studio;

internal sealed record SummaryPassage(int Start, string Text);

internal static partial class Summary
{
    internal const int ExtractLimit = 120_000;
    internal const int PointLimit = 6;

    [GeneratedRegex(@"[.!?。！？]+(?=\s|$)|[\r\n]+")]
    private static partial Regex Boundaries();

    [GeneratedRegex(@"(?:\r?\n)[ \t]*(?:\r?\n)")]
    private static partial Regex ParagraphBreak();

    [GeneratedRegex(@"\p{L}{4,}")]
    private static partial Regex Words();

    [GeneratedRegex(@"[\p{Nd}%€$£]|\b(?:six|huit|eight|salari\w+|bénévol\w+|condition\w*|si|réserve|subvention\w*|unless|provided|subject to|dependent|sofern|abhängig|siempre que|subvención|a condizione|subordinat\w*)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyFacts();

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

    internal static int CompletePrefix(string source, int maxUnits, int maxBytes)
    {
        var end = Prefix(source, maxUnits, maxBytes);
        if (end == source.Length || end == 0) return end;
        // A trailing clause may qualify the statement immediately before the cut.
        // Include one look-ahead character so punctuation at the cutoff still needs a boundary.
        var last = 0;
        foreach (var boundary in Boundaries().EnumerateMatches(source.AsSpan(0, end + 1)))
        {
            if (boundary.Index + boundary.Length > end) break;
            last = boundary.Index + boundary.Length;
        }
        return last;
    }

    internal static bool HasKeyFact(SummaryPassage passage) => KeyFacts().IsMatch(passage.Text);

    internal static int PortionLength(string source, int maxBytes)
    {
        var end = CompletePrefix(source, ExtractLimit, maxBytes);
        if (end == source.Length) return end;
        var paragraph = 0;
        foreach (var match in ParagraphBreak().EnumerateMatches(source.AsSpan(0, end)))
            paragraph = match.Index + match.Length;
        return paragraph >= end / 3 && paragraph > 0 ? paragraph : end;
    }

    internal static int CondensedCount(SummaryPassage[] passages) =>
        Math.Min(PointLimit, Math.Max((passages.Length + 1) / 2, passages.Count(HasKeyFact)));

    internal static SummaryPassage[] Extract(string source, CancellationToken token, int candidateLimit = 32, bool condense = true)
    {
        var unique = Passages(source, token).Where(p => p.Text.Length <= 1600)
            .DistinctBy(p => p.Text, StringComparer.Ordinal).ToArray();
        var candidates = unique.Select(p => (Passage: p, Words: Words().Matches(p.Text)
            .Select(m => m.Value.ToLowerInvariant()).Distinct().ToArray())).ToArray();
        var counts = candidates.SelectMany(c => c.Words).GroupBy(w => w)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return candidates.Select(c => (c.Passage,
                Score: c.Words.Sum(w => Math.Log(1 + counts[w])) / Math.Sqrt(Math.Max(1, c.Words.Length))))
            .OrderByDescending(c => HasKeyFact(c.Passage)).ThenByDescending(c => c.Score)
            .ThenBy(c => c.Passage.Start).Take(condense ? CondensedCount(unique) : candidateLimit)
            .Select(c => c.Passage).OrderBy(p => p.Start).ToArray();
    }

    internal static SummaryPassage[] Passages(string source, CancellationToken token, int offset = 0)
    {
        var passages = new List<SummaryPassage>();
        var start = 0;
        foreach (var boundary in Boundaries().EnumerateMatches(source))
        {
            token.ThrowIfCancellationRequested();
            AddPassage(boundary.Index + boundary.Length);
        }
        AddPassage(source.Length);
        return [.. passages];

        void AddPassage(int end)
        {
            var span = source.AsSpan(start, end - start);
            var text = span.Trim();
            if (!text.IsEmpty)
                passages.Add(new SummaryPassage(offset + start + span.Length - span.TrimStart().Length, text.ToString()));
            start = end;
        }
    }
}
