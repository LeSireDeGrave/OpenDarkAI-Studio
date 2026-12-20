from pathlib import Path


here = Path(__file__).resolve().parent
root = here.parents[1]
scratch = root / ".qualification-synthese-diagnostic"
scratch.mkdir(exist_ok=True)
studio = root / "Studio"


def insert(text, before, replacement):
    if text.count(before) != 1:
        raise ValueError(f"Ancre introuvable ou non unique : {before}")
    return text.replace(before, replacement)


code = (studio / "SummaryFidelity.cs").read_text(encoding="utf-8-sig")
code = insert(code, "    internal static SummaryMismatch Review(", """    internal static object? Diagnostic { get; private set; }

    private static object Inspect(Statement statement) => new
    {
        statement.Passage, statement.Terms, statement.Names, statement.Values, Rules = statement.Rules.ToString(),
        statement.Conditions, statement.Nuances, statement.Measures, statement.Qualifiers
    };

    private static SummaryMismatch Reject(SummaryMismatch verdict, string rule, object evidence)
    {
        Diagnostic = new { rule, evidence };
        return verdict;
    }

    internal static SummaryMismatch Review(""")
code = insert(code, "        result = null;", "        Diagnostic = null;\n        result = null;")
for before, after in [
    ("if (claims.Length == 0 || original.Length == 0) return SummaryMismatch.Evidence;",
     'if (claims.Length == 0 || original.Length == 0) return Reject(SummaryMismatch.Evidence, "nonempty_passages", new { Draft = draft });'),
    ("if (!names.SetEquals(statedNames)) return SummaryMismatch.Names;",
     'if (!names.SetEquals(statedNames)) return Reject(SummaryMismatch.Names, "name_sets", new { Missing = names.Except(statedNames), Added = statedNames.Except(names) });'),
    ("if (!values.SetEquals(claims.SelectMany(statement => statement.Values))) return SummaryMismatch.Values;",
     """var statedValues = claims.SelectMany(statement => statement.Values).ToHashSet(StringComparer.Ordinal);
        if (!values.SetEquals(statedValues)) return Reject(SummaryMismatch.Values, "value_unit_date_period_sets",
            new { Missing = values.Except(statedValues), Added = statedValues.Except(values), Source = original.Select(Inspect), Candidate = claims.Select(Inspect) });"""),
    ("if (SummaryGrammar.HasDefect(draft, source, language)) return SummaryMismatch.Grammar;",
     'if (SummaryGrammar.HasDefect(draft, source, language)) return Reject(SummaryMismatch.Grammar, SummaryGrammar.RuleTriggered, new { Candidate = SummaryGrammar.Trigger, Source = source });'),
    ("if (matches.Length == 0) return SummaryMismatch.Evidence;",
     'if (matches.Length == 0) return Reject(SummaryMismatch.Evidence, "claim_without_lexical_match", new { Candidate = Inspect(claim), Source = original.Select(Inspect) });'),
    ("* 2 < claim.Terms.Count)\n                return SummaryMismatch.Evidence;",
     '* 2 < claim.Terms.Count)\n                return Reject(SummaryMismatch.Evidence, "claim_lexical_coverage_below_half", new { Candidate = Inspect(claim), Source = matches.Select(Inspect) });'),
    ("matches.SelectMany(statement => statement.Nuances)))\n                return SummaryMismatch.Nuance;",
     'matches.SelectMany(statement => statement.Nuances)))\n                return Reject(SummaryMismatch.Nuance, "candidate_nuance_not_supported", new { Candidate = Inspect(claim), Source = matches.Select(Inspect) });'),
    ("""            if ((claim.Rules & ~CombineRules(matches)) != 0 ||
                !claim.Values.IsSubsetOf(matches.SelectMany(statement => statement.Values)) ||
                !SummaryMeasures.Covers(claim.Measures, matches.SelectMany(statement => statement.Measures)) ||
                !claim.Qualifiers.IsSubsetOf(matches.SelectMany(statement => statement.Qualifiers)) ||
                !ScopesCovered(claim.Conditions, matches.SelectMany(statement => statement.Conditions)))
                return SummaryMismatch.Relations;""",
     """            string? mismatch =
                (claim.Rules & ~CombineRules(matches)) != 0 ? "candidate_relation_marker_added" :
                !claim.Values.IsSubsetOf(matches.SelectMany(statement => statement.Values)) ? "candidate_value_relation_not_supported" :
                !SummaryMeasures.Covers(claim.Measures, matches.SelectMany(statement => statement.Measures)) ? "candidate_measure_context_not_supported" :
                !claim.Qualifiers.IsSubsetOf(matches.SelectMany(statement => statement.Qualifiers)) ? "candidate_qualifier_not_supported" :
                !ScopesCovered(claim.Conditions, matches.SelectMany(statement => statement.Conditions)) ? "candidate_condition_not_supported" : null;
            if (mismatch is not null) return Reject(SummaryMismatch.Relations, mismatch,
                new { Candidate = Inspect(claim), Source = matches.Select(Inspect), UnsupportedMarkers = (claim.Rules & ~CombineRules(matches)).ToString() });"""),
    ("supported.SelectMany(claim => claim.Nuances)))\n                return SummaryMismatch.Nuance;",
     'supported.SelectMany(claim => claim.Nuances)))\n                return Reject(SummaryMismatch.Nuance, "source_nuance_not_preserved", new { Source = Inspect(statement), Candidate = supported.Select(Inspect) });'),
    ("if (covering is null) return SummaryMismatch.Relations;",
     """if (covering is null) return Reject(SummaryMismatch.Relations, "source_relation_not_preserved",
                new
                {
                    Source = Inspect(statement), Candidate = supported.Select(Inspect),
                    Checks = supported.Select(claim => new
                    {
                        claim.Passage, Values = statement.Values.IsSubsetOf(claim.Values),
                        Measures = SummaryMeasures.Covers(statement.Measures, claim.Measures),
                        Qualifiers = statement.Qualifiers.IsSubsetOf(claim.Qualifiers),
                        AccessOrSequence = (statement.Rules & (Rule.Sequence | Rule.Access)) == 0 || statement.Terms.IsSubsetOf(claim.Terms),
                        Rules = (statement.Rules & ~claim.Rules) == 0,
                        Conditions = ScopesCovered(statement.Conditions, claim.Conditions),
                        Names = statement.Names.IsSubsetOf(Words().Matches(Fold(claim.Passage.Text)).Select(match => match.Value))
                    })
                });"""),
    ("!original[0].Terms.IsSubsetOf(claims.SelectMany(claim => claim.Terms)))\n            return SummaryMismatch.Evidence;",
     '!original[0].Terms.IsSubsetOf(claims.SelectMany(claim => claim.Terms)))\n            return Reject(SummaryMismatch.Evidence, "short_source_terms_missing", new { Source = Inspect(original[0]), Candidate = claims.Select(Inspect) });'),
    ("return SummaryMismatch.Compression;", 'return Reject(SummaryMismatch.Compression, "all_claims_verbatim", new { Source = original.Select(Inspect), Candidate = claims.Select(Inspect) });'),
]:
    code = insert(code, before, after)
(scratch / "Fidelite.cs").write_text(code, encoding="utf-8")

grammar = (studio / "SummaryGrammar.cs").read_text(encoding="utf-8-sig")
grammar = insert(grammar, "    internal static bool HasDefect", """    internal static string RuleTriggered { get; private set; } = "";
    internal static string Trigger { get; private set; } = "";

    private static bool Flag(string rule, string passage)
    {
        RuleTriggered = rule;
        Trigger = passage;
        return true;
    }

    internal static bool HasDefect""")
for before, after in [
    ("if (IncompleteIfClause().IsMatch(text)) return true;",
     'if (IncompleteIfClause().Match(text) is { Success: true } incomplete) return Flag("if_without_finite_verb", incomplete.Value);'),
    ("if (!plural) return true;", 'if (!plural) return Flag("plural_participle_agreement", match.Value);'),
    ('(article is "le" or "un") && feminine)\n                return true;',
     '(article is "le" or "un") && feminine)\n                return Flag("participle_agreement", match.Value);'),
    ("sourceGenders[0] != feminine) return true;", 'sourceGenders[0] != feminine) return Flag("elided_article_participle_agreement", match.Value);'),
]:
    grammar = insert(grammar, before, after)
(scratch / "Grammaire.cs").write_text(grammar, encoding="utf-8")

for template in ("Diagnostic.cs", "Diagnostic.csproj"):
    (scratch / template).write_bytes((here / (template + ".in")).read_bytes())
print(scratch / "Diagnostic.csproj")
