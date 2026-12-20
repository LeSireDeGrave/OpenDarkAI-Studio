using System.Text.RegularExpressions;

namespace Studio;

internal static class SummaryNuance
{
    internal enum Kind
    {
        Considered, Planned, Approved, Completed, Duty, Advice, Possible,
        Met, Unmet, Unverified, Hypothesis, Forecast, Negative, PartialNegative, NotYet,
        If, Unless, OnlyIf, When
    }

    internal sealed record Claim(Kind Kind, HashSet<string> Subject, HashSet<string>? Condition = null,
        Kind? GuardPolarity = null, Kind? GuardState = null, string? PendingAction = null);

    private static readonly (Kind Kind, Regex Cue)[] Cues =
    [
        (Kind.Considered, new(@"\b(?:envisag\w*|a l'etude|a l'examen|considering|under consideration)\b")),
        (Kind.Planned, new(@"\b(?:prevue?s?|prevoit|prevoient|planifi\w*|programmee?s?|planned|scheduled)\b")),
        (Kind.Approved, new(@"\b(?:approuve\w*|adoptee?s?|validee?s?|autorisee?s?|approved|authori[sz]ed)\b")),
        (Kind.Completed, new(@"\b(?:realisee?s?|achevee?s?|mise?s? en (?:service|oeuvre)|versee?s?|completed|implemented|paid)\b")),
        (Kind.Duty, new(@"\b(?:doit|doivent|devra|devront|obligatoire\w*|exigee?s?|est tenu|sont tenus|must|required)\b")),
        (Kind.Advice, new(@"\b(?:devrait|devraient|conseillee?s?|recommand\w*|should|recommended)\b")),
        (Kind.Possible, new(@"\b(?:peut|peuvent|pourrait|pourraient|possible\w*|pourra|pourront|may|might|could|permitted)\b")),
        (Kind.Unmet, new(@"\b(?:(?:non|pas) (?:remplie?s?|satisfaite?s?|accordee?s?|obtenue?s?|recue?s?)|refusee?s?|unmet|denied)\b")),
        (Kind.Met, new(@"\b(?:remplie?s?|satisfaite?s?|accordee?s?|obtenue?s?|fulfilled|granted|met)\b")),
        (Kind.Unverified, new(@"\b(?:reste(?:nt)? a (?<action>verifier|confirmer|obtenir|effectuer|realiser|faire|instruire|traiter|statuer|examiner|determiner)|en attente|(?:n'est|ne sont) pas encore (?:connu|confirme|accorde|obtenu)e?s*|inconnue?s?|non confirmee?s?|unconfirmed|unknown|pending|still (?:to be|needs? to be) (?<action>checked|performed|reviewed|confirmed))\b")),
        (Kind.Hypothesis, new(@"\b(?:hypothese\w*|suppos\w*|presumee?s?|selon une estimation|hypothes\w*|assum\w*)\b")),
        (Kind.Forecast, new(@"\b(?:prevision\w*|projection\w*|devrait atteindre|devrait s'elever|forecasts?|projected|expected to reach)\b")),
        (Kind.NotYet, new(@"\b(?:pas encore|not yet)\b")),
        (Kind.PartialNegative, new(@"\b(?:pas tou(?:s|tes?)|pas toujours|pas entierement|pas integralement|pas partout|pas necessairement|tou(?:s|tes?)\b[^,;.!?]{1,80}\b(?:ne\s|n')[^,;.!?]{0,40}\bpas|not all|not always|not entirely|not necessarily)\b")),
        (Kind.Negative, new(@"\b(?:ne\s|n')[^,;.!?]*?\b(?:pas|ni|plus)\b|\b(?:aucun\w*|jamais|sans|exclu\w*|hors|non|not|never|without)\b"))
    ];

    private static readonly Regex Guard = new(
        @"\b(?<only>ne (?:[^,;.!?]{1,80}?)\bque si|uniquement si|seulement si|que si|sous reserve(?: d'| de| que)?|a condition(?: d'| de| que)?|conditionn\w*(?: a| par)?|subordonn\w*(?: a)?|depend\w*(?: de)?|only if|subject to)\s*|\b(?<unless>sauf si|a moins que|unless)\s+|^(?<unless>sans|en l'absence d'|en l'absence de|without)\s*|\b(?<when>quand|lorsque|when)\s+|\b(?<if>si|if)\s+");
    private static readonly Regex PredicateBreak = new(
        @"[,;:]|\b(?:mais|tandis que|alors que|but|whereas)\b|\b(?:et|and)\s+(?=(?:(?:le|la|les|un|une|des|son|sa|ses|ils?|elles?|the|a)\b|[ld]'))");
    private static readonly Regex FunctionWords = new(
        @"\b(?:etre|avoir|etait|etaient|avait|avaient|sera|seront|seraient|serait|reste\w*|cette|dans|pour|avec|sans|dont|leur\w*|elle\w*|plus|moins|aucun\w*|jamais|deja|encore|seule?ment|uniquement|will|would|with|this|that|were|from|have|they|their|there|also|only|then|been|never)\b");

    internal static Claim[] Describe(string text, Func<string, HashSet<string>> terms)
    {
        var claims = new List<Claim>();
        var guards = Guard.Matches(text);
        foreach (Match guard in guards)
        {
            var before = text[..guard.Index];
            var after = text[(guard.Index + guard.Length)..].TrimEnd('.', '!', '?');
            var boundary = after.IndexOfAny([',', ';']);
            var prefix = string.IsNullOrWhiteSpace(before) && boundary >= 0;
            var condition = boundary < 0 ? after : after[..boundary];
            var outcome = prefix ? after[(boundary + 1)..] : BeforeGuard(before, guard);
            var kind = guard.Groups["only"].Success ? Kind.OnlyIf : guard.Groups["unless"].Success ? Kind.Unless :
                guard.Groups["when"].Success ? Kind.When : Kind.If;
            claims.Add(new(kind, Anchors(outcome, terms), Anchors(condition, terms), Polarity(condition), GuardState(condition),
                Action(Cues.First(item => item.Kind == Kind.Unverified).Cue.Match(condition))));
        }

        // A hypothetical state inside a guard is not an assertion that the state has been reached.
        // Its markers are still compared as part of the guard's condition.
        var predicateText = guards.Count == 0 ? text : WithoutGuards(text, guards);
        foreach (var (kind, cue) in Cues)
        foreach (Match match in cue.Matches(predicateText))
        {
            var (scope, inherited) = PredicateScope(predicateText, match);
            if (kind is Kind.Met or Kind.Unmet && Cues.First(item => item.Kind == Kind.Unverified).Cue.IsMatch(scope)) continue;
            if (kind == Kind.Negative && Polarity(scope) != Kind.Negative) continue;
            if (kind == Kind.Met && Polarity(scope) is not null) continue;
            if (kind == Kind.Advice && Cues.First(item => item.Kind == Kind.Forecast).Cue.IsMatch(scope)) continue;
            var subject = Anchors(scope, terms);
            claims.Add(new(kind, subject.Count > 0 ? subject : Anchors(inherited, terms), PendingAction: Action(match)));
        }
        return claims.ToArray();
    }

    internal static bool Covers(IEnumerable<Claim> required, IEnumerable<Claim> available)
    {
        var options = available.ToArray();
        return required.All(claim => options.Any(candidate => claim.Kind == candidate.Kind && claim.GuardPolarity == candidate.GuardPolarity &&
            claim.GuardState == candidate.GuardState && claim.PendingAction == candidate.PendingAction &&
            SamePredicate(claim.Subject, candidate.Subject) && (claim.Condition is null ||
                candidate.Condition is not null && claim.Condition.Count > 0 && claim.Condition.SetEquals(candidate.Condition))));
    }

    internal static bool SamePendingAction(IEnumerable<Claim> left, IEnumerable<Claim> right) =>
        left.Any(claim => claim.Kind == Kind.Unverified && claim.PendingAction is not null &&
            right.Any(candidate => candidate.Kind == claim.Kind && candidate.PendingAction == claim.PendingAction &&
                claim.Subject.Count > 0 && claim.Subject.SetEquals(candidate.Subject)));

    private static string? Action(Match match) => match.Groups["action"].Value switch
    {
        "" => null,
        "faire" or "effectuer" or "realiser" or "performed" => "effectuer",
        "checked" => "verifier",
        "confirmed" => "confirmer",
        var action => action
    };

    private static bool SamePredicate(HashSet<string> left, HashSet<string> right)
    {
        var shortest = Math.Min(left.Count, right.Count);
        return shortest > 0 && left.Count(right.Contains) * 4 >= shortest * 3;
    }

    private static Kind? Polarity(string text)
    {
        if (Cues.First(item => item.Kind == Kind.PartialNegative).Cue.IsMatch(text)) return Kind.PartialNegative;
        if (Cues.First(item => item.Kind == Kind.NotYet).Cue.IsMatch(text)) return Kind.NotYet;
        if (Cues.First(item => item.Kind == Kind.Negative).Cue.IsMatch(text) ||
            Cues.First(item => item.Kind == Kind.Unmet).Cue.IsMatch(text)) return Kind.Negative;
        return null;
    }

    private static Kind? GuardState(string text)
    {
        Kind[] states = [Kind.Unverified, Kind.Unmet, Kind.Completed, Kind.Approved, Kind.Met, Kind.Planned, Kind.Considered];
        foreach (var state in states)
            if (Cues.First(item => item.Kind == state).Cue.IsMatch(text)) return state;
        return null;
    }

    private static string BeforeGuard(string before, Match guard) =>
        guard.Value.StartsWith("ne ", StringComparison.Ordinal) ?
            before + " " + guard.Value[3..guard.Value.LastIndexOf("que si", StringComparison.Ordinal)] : before;

    private static string WithoutGuards(string text, MatchCollection guards)
    {
        var clauses = new List<string>();
        var start = 0;
        foreach (Match guard in guards)
        {
            if (guard.Index < start) continue;
            clauses.Add(BeforeGuard(text[start..guard.Index], guard));
            var after = guard.Index + guard.Length;
            var boundary = text.IndexOfAny([',', ';'], after);
            start = boundary < 0 ? text.Length : boundary + 1;
        }
        clauses.Add(text[start..]);
        return string.Join(";", clauses);
    }

    private static (string Scope, string Inherited) PredicateScope(string text, Match cue)
    {
        var start = 0;
        var previous = "";
        var end = text.Length;
        foreach (Match boundary in PredicateBreak.Matches(text))
        {
            if (boundary.Index < cue.Index)
            {
                previous = text[start..boundary.Index];
                start = boundary.Index + boundary.Length;
            }
            else if (boundary.Index >= cue.Index + cue.Length) { end = boundary.Index; break; }
        }
        return (text[start..end], previous);
    }

    private static HashSet<string> Anchors(string text, Func<string, HashSet<string>> terms)
    {
        foreach (var (_, cue) in Cues.Where(item => item.Kind != Kind.Negative))
            text = cue.Replace(text, " ");
        return terms(FunctionWords.Replace(text, " "));
    }
}
