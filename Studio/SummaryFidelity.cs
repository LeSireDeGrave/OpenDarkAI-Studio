using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio;

internal enum SummaryMismatch { None, Evidence, Values, Names, Relations, Nuance, Grammar, Compression }

internal sealed record ReviewedSummary(string Text, SummaryPassage[] Sources, HashSet<string> RequiredClaims);

internal static partial class SummaryFidelity
{
    [Flags]
    private enum Rule
    {
        None = 0, Condition = 1, Negative = 2, Duty = 4, Restriction = 8,
        Increase = 32, Decrease = 64, RelativePeriod = 128, Sequence = 256, Access = 512
    }

    private static readonly (Rule Rule, Regex Pattern)[] Signals =
    [
        (Rule.Condition, new(@"\b(?:si|quand|lorsque|unless|subject to|sous reserve|a condition|conditionn\w*|subordonn\w*|depend\w*)\b")),
        (Rule.Negative, new(@"\b(?:sans|aucun\w*|jamais|not|never|without|interdit\w*|(?:ne |n')[^.;,]{0,80}\b(?:pas|ni|plus))\b")),
        (Rule.Duty, new(@"\b(?:doivent|doit|devra|devront|oblig\w*|est tenu|sont tenus|se fait au|must|required)\b")),
        (Rule.Restriction, new(@"\b(?:au plus|au moins|maximum|maximal\w*|minimum|minimal\w*|moins de|plus de|un seul|une seule|uniquement|seulement|que si|exclusivement|at most|at least|only|under \d|over \d)\b")),
        (Rule.Increase, new(@"\b(?:hausse|augment\w*|croissance|increase\w*)\b|[+]\s*\d")),
        (Rule.Decrease, new(@"\b(?:baisse|diminu\w*|recul|decrease\w*)\b")),
        (Rule.RelativePeriod, new(@"\b(?:precedent\w*|dernie[re]+|last year|previous year|previous month)\b")),
        (Rule.Sequence, new(@"\b(?:le lendemain|la veille|le jour suivant|apres cette verification|a l'issue de|the next day|after this check)\b")),
        (Rule.Access, new(@"\b(?:rest(?:e|ee|es|ees|ait|ent) ouvert\w*|rest(?:e|ee|es|ees|ait|ent) ferme\w*|acces par|remain\w* open|remain\w* closed|access via)\b"))
    ];

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "dans", "pour", "avec", "cette", "comme", "elle", "elles", "dont", "leur", "leurs", "etre",
        "sont", "sera", "seront", "reste", "restent", "will", "with", "this", "that", "were", "from",
        "have", "they", "their", "there", "also", "and", "then", "only", "some", "other", "plus", "moins"
    };

    private static readonly Dictionary<string, string> NumberWords = new(StringComparer.Ordinal)
    {
        ["un"] = "1", ["une"] = "1", ["one"] = "1", ["deux"] = "2", ["two"] = "2", ["trois"] = "3", ["three"] = "3",
        ["quatre"] = "4", ["four"] = "4", ["cinq"] = "5", ["five"] = "5", ["six"] = "6", ["sept"] = "7", ["seven"] = "7",
        ["huit"] = "8", ["eight"] = "8", ["neuf"] = "9", ["nine"] = "9", ["dix"] = "10", ["ten"] = "10",
        ["onze"] = "11", ["eleven"] = "11", ["douze"] = "12", ["twelve"] = "12"
    };

    private const string Digits = @"[+\-−±]?(?:\d{1,3}(?:[ \u00A0\u202F]\d{3})+|\d+)(?:[,.]\d+)?";
    private const string Units = SummaryMeasures.Units + @"|%|pour cent|€|euros?|eur|\$|dollars?|£|livres sterling|h(?:eures?)?|jours?|semaines?|mois|ans?|ann[ée]es?|kg|km|cm|m²|m3|m³|°c|litres?|visiteurs?|salari[ée]s?|employ[ée]s?|b[ée]n[ée]voles?|agents?|dossiers?|personnes?|places?|postes?|enfants?|passagers?|hours?|days?|years?|visitors?|volunteers?|employees?";
    private const string Months = @"janvier|f[ée]vrier|mars|avril|mai|juin|juillet|ao[uû]t|septembre|octobre|novembre|d[ée]cembre|january|february|march|april|may|june|july|august|september|october|november|december";

    [GeneratedRegex(@"(?<![\p{L}\d])(?:(?<date>\d{1,4}[-/]\d{1,2}[-/]\d{2,4}|\d{1,2}(?:er)?\s+(?:" + Months + @")(?:\s+\d{4})?)(?![\p{L}\d])|(?<time>\d{1,2}:\d{2})(?![\p{L}\d])|(?<value>" + Digits + @")(?![\p{L}\d])(?:\s*(?<unit>" + Units + @")(?![\p{L}\d]))?|(?<word>un|une|one|deux|two|trois|three|quatre|four|cinq|five|six|sept|seven|huit|eight|neuf|nine|dix|ten|onze|eleven|douze|twelve)\s+(?:(?:seul|seule|unique)\s+)?(?<wordunit>" + Units + @")(?![\p{L}\d]))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumericValues();

    [GeneratedRegex(@"(?<value>" + Digits + @")\s*(?<unit>" + Units + @")\s+(?:en|in)\s+(?<year>\d{4})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MeasurePeriods();

    [GeneratedRegex(@"\b(?:en|in)\s+(?<year>\d{4})\s*,?\s+(?<value>" + Digits + @")\s*(?<unit>" + Units + @")(?![\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LeadingPeriods();

    [GeneratedRegex(@"\b(?:si|unless|subject to|sous reserve|a condition(?: que| de)?|conditionn\w*(?: a)?|subordonn\w*(?: a)?|depend\w*(?: de)?)\s+(?<scope>[^,.;!?]{1,220})")]
    private static partial Regex ConditionScopes();

    [GeneratedRegex(@"\p{L}+(?:[-’']\p{L}+)*")]
    private static partial Regex Words();

    [GeneratedRegex(@"^(?:il |elle |ils |elles |ce |cet |cette |ces |cela |les autres |le lendemain\b|la veille\b|this |these |it |they )|\bapres cette verification\b")]
    private static partial Regex ContextReference();

    [GeneratedRegex(@"\b(?:dans|sur|avant|apres|pour|par|hors)\s+(?:(?:ce|cet|cette|ces|le|la|les|un|une|tou(?:s|tes?)|the)\s+|l')*(?<anchor>[\p{L}'-]+)")]
    private static partial Regex ScopeQualifier();

    [GeneratedRegex(@"\b(?:sans|pas|jamais|aucun\w*|exclu\w*|interdit\w*)\b[^,;.!?]*?\b(?:de|du|des)\s+(?:(?:ce|cet|cette|ces|le|la|les)\s+|l')?(?<anchor>[\p{L}'-]+)")]
    private static partial Regex NegativeComplement();

    [GeneratedRegex(@";|\b(?:mais|tandis que|alors que|but|whereas)\b")]
    private static partial Regex PredicateClauses();

    [GeneratedRegex(@"\bsans\b")]
    private static partial Regex Without();

    private const Rule ScopedRules = Rule.Negative | Rule.Duty | Rule.Restriction | Rule.Condition;

    private sealed record Statement(SummaryPassage Passage, HashSet<string> Terms, HashSet<string> Names,
        HashSet<string> Values, Rule Rules, HashSet<string>[] Conditions, SummaryNuance.Claim[] Nuances,
        SummaryMeasures.Measure[] Measures, HashSet<string> Qualifiers);

    internal static SummaryPassage[] RequiredPassages(SummaryPassage[] source, CancellationToken token) =>
        RequiredStatements(source.Select(passage =>
        {
            token.ThrowIfCancellationRequested();
            return Describe(passage);
        }).ToArray()).Select(statement => statement.Passage).ToArray();

    private static IEnumerable<Statement> RequiredStatements(Statement[] source)
    {
        var required = new bool[source.Length];
        for (var index = source.Length - 1; index >= 0; index--)
        {
            var statement = source[index];
            required[index] |= statement.Values.Count > 0 || statement.Names.Count > 0 || statement.Rules != Rule.None ||
                statement.Nuances.Length > 0 || Summary.HasKeyFact(statement.Passage);
            if (index > 0 && required[index] && ContextReference().IsMatch(Fold(statement.Passage.Text)))
                required[index - 1] = true;
        }
        return source.Where((_, index) => required[index]);
    }

    internal static bool IsIncomplete(int coveredEnd, int length, SummaryPassage[] required, IEnumerable<SummaryPassage> included) =>
        coveredEnd < length || !required.ToHashSet().IsSubsetOf(included);

    internal static string Key(string value)
    {
        var text = string.Join(" ", Fold(value).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        // Case folding must not conflate an SI prefix such as mW with MW.
        return string.Join('\u001f', NumericValues().Matches(value).Select(PhysicalValue).OfType<string>().Prepend(text));
    }

    internal static SummaryMismatch Review(string draft, SummaryPassage[] source, CancellationToken token, out ReviewedSummary? result,
        bool allowVerbatim = false, string language = "fr")
    {
        result = null;
        var original = source.Select(Describe).ToArray();
        var claims = Summary.Passages(draft.Trim(), token).DistinctBy(passage => Key(passage.Text)).Select(Describe).ToArray();
        if (claims.Length == 0 || original.Length == 0) return SummaryMismatch.Evidence;

        var names = original.SelectMany(statement => statement.Names).ToHashSet(StringComparer.Ordinal);
        var statedNames = claims.SelectMany(statement => statement.Names).ToHashSet(StringComparer.Ordinal);
        // A proper name may appear at the beginning of a rewritten sentence.
        foreach (var claim in claims)
            statedNames.UnionWith(Words().Matches(Fold(claim.Passage.Text)).Select(match => match.Value).Where(names.Contains));
        if (!names.SetEquals(statedNames)) return SummaryMismatch.Names;

        var values = original.SelectMany(statement => statement.Values).ToHashSet(StringComparer.Ordinal);
        if (!values.SetEquals(claims.SelectMany(statement => statement.Values))) return SummaryMismatch.Values;
        if (SummaryGrammar.HasDefect(draft, source, language)) return SummaryMismatch.Grammar;

        var citationMap = new Dictionary<Statement, Statement[]>();
        foreach (var claim in claims)
        {
            token.ThrowIfCancellationRequested();
            var matches = original.Where(statement => Related(claim, statement)).ToArray();
            if (matches.Length == 0) return SummaryMismatch.Evidence;
            if (claim.Terms.Count(term => matches.Any(statement => statement.Terms.Contains(term))) * 2 < claim.Terms.Count)
                return SummaryMismatch.Evidence;
            if (!SummaryNuance.Covers(claim.Nuances, matches.SelectMany(statement => statement.Nuances)))
                return SummaryMismatch.Nuance;
            if ((claim.Rules & ~CombineRules(matches)) != 0 ||
                !claim.Values.IsSubsetOf(matches.SelectMany(statement => statement.Values)) ||
                !SummaryMeasures.Covers(claim.Measures, matches.SelectMany(statement => statement.Measures)) ||
                !claim.Qualifiers.IsSubsetOf(matches.SelectMany(statement => statement.Qualifiers)) ||
                !ScopesCovered(claim.Conditions, matches.SelectMany(statement => statement.Conditions)))
                return SummaryMismatch.Relations;
            citationMap.Add(claim, matches);
        }

        var requiredClaims = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in RequiredStatements(original))
        {
            token.ThrowIfCancellationRequested();
            var supported = citationMap.Where(pair => pair.Value.Contains(statement)).Select(pair => pair.Key).ToArray();
            if (!SummaryNuance.Covers(statement.Nuances, supported.SelectMany(claim => claim.Nuances)))
                return SummaryMismatch.Nuance;
            var covering = supported.FirstOrDefault(claim => statement.Values.IsSubsetOf(claim.Values) &&
                SummaryMeasures.Covers(statement.Measures, claim.Measures) && statement.Qualifiers.IsSubsetOf(claim.Qualifiers) &&
                ((statement.Rules & (Rule.Sequence | Rule.Access)) == 0 || statement.Terms.IsSubsetOf(claim.Terms)) &&
                ((statement.Rules & ~claim.Rules) == 0) && ScopesCovered(statement.Conditions, claim.Conditions) &&
                statement.Names.IsSubsetOf(Words().Matches(Fold(claim.Passage.Text)).Select(match => match.Value)));
            if (covering is null) return SummaryMismatch.Relations;
            requiredClaims.Add(Key(covering.Passage.Text));
        }
        if (original.Length == 1 && original[0].Passage.Text.Length <= 160 &&
            !original[0].Terms.IsSubsetOf(claims.SelectMany(claim => claim.Terms)))
            return SummaryMismatch.Evidence;
        if (!allowVerbatim && claims.All(claim => original.Any(statement => Key(claim.Passage.Text) == Key(statement.Passage.Text))))
            return SummaryMismatch.Compression;
        result = new ReviewedSummary(string.Join(" ", claims.Select(claim => claim.Passage.Text)),
            citationMap.Values.SelectMany(matches => matches.Select(match => match.Passage))
                .Distinct().OrderBy(passage => passage.Start).ToArray(), requiredClaims);
        return SummaryMismatch.None;
    }

    private static bool Related(Statement left, Statement right)
    {
        var shared = left.Terms.Count(right.Terms.Contains);
        return shared >= Math.Min(2, Math.Min(left.Terms.Count, right.Terms.Count)) && shared > 0 ||
            left.Values.Overlaps(right.Values) && (shared > 0 || left.Names.Overlaps(right.Names)) ||
            SummaryNuance.SamePendingAction(left.Nuances, right.Nuances);
    }

    private static bool ScopesCovered(IEnumerable<HashSet<string>> required, IEnumerable<HashSet<string>> available)
    {
        var options = available.ToArray();
        return required.Where(scope => scope.Count > 0).All(scope =>
            options.Any(candidate => scope.Count(candidate.Contains) >= Math.Min(2, scope.Count)));
    }

    private static Rule CombineRules(IEnumerable<Statement> statements) =>
        statements.Aggregate(Rule.None, (rules, statement) => rules | statement.Rules);

    private static Statement Describe(SummaryPassage passage)
    {
        var text = passage.Text;
        var folded = Fold(text);
        var amounts = NumericValues().Matches(text).Cast<Match>().ToArray();
        var physical = amounts.Select(match => (Match: match, Value: PhysicalValue(match))).ToArray();
        var units = physical.Where(amount => amount.Value is not null).Select(amount => UnitGroup(amount.Match).Index).ToHashSet();
        var names = Words().Matches(text).Skip(1).Where(word => word.Length >= 3 && char.IsUpper(word.Value[0]) &&
                !units.Contains(word.Index))
            .Select(word => Fold(word.Value)).Where(word => !StopWords.Contains(word)).ToHashSet(StringComparer.Ordinal);
        var facts = new HashSet<string>(StringComparer.Ordinal);
        var dates = DescribeDates(text);
        var periodMeasures = MeasurePeriods().Matches(text).Cast<Match>().Concat(LeadingPeriods().Matches(text)).ToArray();
        // A coordinated second measure may inherit the sole unit of the same sentence.
        var possibleUnits = periodMeasures.Select(match => Unit(match.Groups["unit"].Value)).Distinct().ToArray();
        foreach (var (match, measure) in physical)
        {
            var date = match.Groups["date"];
            var time = match.Groups["time"];
            var word = match.Groups["word"];
            if (date.Success) facts.Add("date:" + NormalizedDate(date, dates));
            else if (dates.FirstOrDefault(period => period.FirstAt == match.Index).First is { } first)
                facts.Add("date:" + first);
            else if (time.Success) facts.Add("time:" + time.Value);
            else if (measure is not null) facts.Add(measure);
            else if (word.Success) facts.Add(NumberWords[Fold(word.Value)] + ":" + Unit(match.Groups["wordunit"].Value));
            else
            {
                var number = Number(match.Groups["value"].Value);
                var unit = Unit(match.Groups["unit"].Value);
                if (unit.Length == 0 && possibleUnits.Length == 1 && periodMeasures.Length == 1 &&
                    CoordinatedPeriod(text, match) is { } year && !LooksLikeYear(number))
                {
                    unit = possibleUnits[0];
                    facts.Add(number + ":" + unit + "@" + year);
                }
                facts.Add(number + ":" + unit);
            }
        }
        foreach (var match in periodMeasures)
            facts.Add((PhysicalValue(match) ?? Number(match.Groups["value"].Value) + ":" + Unit(match.Groups["unit"].Value)) +
                "@" + match.Groups["year"].Value);
        facts.UnionWith(dates.Select(period => period.Key));
        var rules = Signals.Where(signal => signal.Pattern.IsMatch(folded))
            .Aggregate(Rule.None, (flags, signal) => flags | signal.Rule);
        var conditions = ConditionScopes().Matches(folded).Select(match =>
        {
            var scope = Terms(match.Groups["scope"].Value);
            scope.Remove("obte");
            scope.Remove("rece");
            return scope;
        }).ToArray();
        var terms = Terms(folded);
        if (dates.Length > 0) terms.ExceptWith(["entr", "betw"]);
        return new(passage, terms, names, facts, rules, conditions, SummaryNuance.Describe(folded, Terms),
            SummaryMeasures.Describe(text, physical, context => Terms(Fold(context))),
            (rules & ScopedRules) == 0 ? [] : Qualifiers(folded));
    }

    private static HashSet<string> Qualifiers(string text)
    {
        var qualifiers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clause in PredicateClauses().Split(text))
        {
            if (!HasScopedRule(clause)) continue;
            var without = Without().Match(clause);
            // A complement in the affirmative main clause does not qualify the following "sans" clause.
            var scope = without.Success && !HasScopedRule(clause[..without.Index]) ? clause[without.Index..] : clause;
            qualifiers.UnionWith(ScopeQualifier().Matches(scope).Concat(NegativeComplement().Matches(scope))
                .SelectMany(match => Terms(match.Groups["anchor"].Value)));
        }
        return qualifiers;
    }

    private static bool HasScopedRule(string text) => Signals.Any(signal => (signal.Rule & ScopedRules) != 0 && signal.Pattern.IsMatch(text));

    private static Group UnitGroup(Match match) => match.Groups["word"].Success ? match.Groups["wordunit"] : match.Groups["unit"];

    private static string? PhysicalValue(Match match)
    {
        var unit = UnitGroup(match);
        if (!unit.Success) return null;
        var number = match.Groups["word"].Success ? NumberWords[Fold(match.Groups["word"].Value)] : Number(match.Groups["value"].Value);
        return SummaryMeasures.Value(number, unit.Value, Fold(unit.Value));
    }

    private static bool LooksLikeYear(string value) =>
        value.Length == 4 && int.TryParse(value, CultureInfo.InvariantCulture, out var number) && number is >= 1900 and <= 2100;

    private static string? CoordinatedPeriod(string text, Match amount)
    {
        var prefix = text[..amount.Index].TrimEnd();
        if (!prefix.EndsWith(" et", StringComparison.OrdinalIgnoreCase) && !prefix.EndsWith(" and", StringComparison.OrdinalIgnoreCase))
            return null;
        var suffix = Regex.Match(text[(amount.Index + amount.Length)..], @"^\s+(?:en|in)\s+(\d{4})\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return suffix.Success ? suffix.Groups[1].Value : null;
    }

    private static HashSet<string> Terms(string folded) => Words().Matches(folded).Select(word =>
    {
        var text = word.Value;
        var apostrophe = text.IndexOf('\'');
        return apostrophe is 1 or 2 ? text[(apostrophe + 1)..] : text;
    })
        .Where(word => word.Length >= 4 && !StopWords.Contains(word))
        .Select(word => word[..4]).ToHashSet(StringComparer.Ordinal);

    private static string Number(string value) => string.Concat(value.Where(character => !char.IsWhiteSpace(character)))
        .TrimStart('+').Replace('−', '-').Replace(',', '.');

    private static string Unit(string value) => Fold(value).TrimEnd('s') switch
    {
        "pour cent" => "%", "euro" or "eur" => "€", "h" or "hour" => "heure",
        "salarie" or "employe" or "employee" => "salarie", "day" => "jour", "year" or "annee" => "an",
        "visitor" => "visiteur", "volunteer" => "benevole", var unit => unit
    };

    private static string Fold(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(character == '’' ? '\'' : character));
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
