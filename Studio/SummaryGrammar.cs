using System.Text.RegularExpressions;

namespace Studio;

internal static partial class SummaryGrammar
{
    [GeneratedRegex(@"\b(?<article>une|la|un|le|les|des|l')\s*(?<noun>[\p{L}-]+)\s+(?:(?:est|sont|reste|restent|était|étaient|sera|seront)\s+|(?:a|ont)\s+été\s+)?(?<stem>prévu|envisagé|approuvé|autorisé|planifié|réalisé|accordé|demandé|signé|recommandé|confirmé|adopté)(?<gender>e?)(?<plural>s?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Agreement();

    [GeneratedRegex(@"\bsi\s+(?:un|une|le|la|les|des)\s+[\p{L}-]+\s+(?:(?:manquant|incomplet|indisponible|absent|nécessaire|obligatoire)(?:e?s?)|[\p{L}-]+[éû]e?s?)\s*(?=[,;.!?]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IncompleteIfClause();

    internal static bool HasDefect(string text, IEnumerable<SummaryPassage> source, string language)
    {
        if (language != "fr") return false;
        var matches = Agreement().Matches(text.Replace('’', '\''));
        if (IncompleteIfClause().IsMatch(text)) return true;
        if (matches.Count == 0) return false;

        var references = source.SelectMany(passage => Agreement().Matches(passage.Text.Replace('’', '\''))).ToArray();
        foreach (Match match in matches)
        {
            var article = match.Groups["article"].Value.ToLowerInvariant();
            var feminine = match.Groups["gender"].Length > 0;
            var plural = match.Groups["plural"].Length > 0;
            if (article is "les" or "des")
            {
                if (!plural) return true;
                continue;
            }
            if (plural || (article is "la" or "une") && !feminine || (article is "le" or "un") && feminine)
                return true;
            if (article != "l'") continue;

            var noun = match.Groups["noun"].Value;
            var sourceGenders = references.Where(reference => string.Equals(reference.Groups["noun"].Value, noun,
                StringComparison.OrdinalIgnoreCase)).Select(reference => reference.Groups["gender"].Length > 0).Distinct().ToArray();
            if (sourceGenders.Length == 1 && sourceGenders[0] != feminine) return true;
        }
        return false;
    }
}
