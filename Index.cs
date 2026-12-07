using System.Globalization;

using System.Text.RegularExpressions;
using System.Text;

namespace Odai;

public sealed record DocumentInput(string Version, string Title, string Text, string? Origin,
    Chunking? Chunking = null, Dictionary<string, string>? Metadata = null,
    FactAnchor[]? Facts = null, string? ExpectedVersion = null, string? Model = null, string? Provider = null,
    string? Endpoint = null, string? ApiToken = null, bool Reindex = false);
public sealed record Chunking(int Size = 720, int Overlap = 80);
public sealed record FactAnchor(string Subject, string Field, int Start, int Length);
public sealed record SearchInput(string Query, int? Top, int? TimeoutMs, string? Strategy = null,
    string? Model = null, string? Provider = null, string? Endpoint = null, string? ApiToken = null);
public sealed record Citation(string Id, string Document, string Version, string Title, string? Origin,
    string Sha256, int Start, int Length, string Text, double Score,
    IReadOnlyDictionary<string, string>? Metadata = null, double? Lexical = null, double? Vector = null);
public sealed record EvidenceResult(string Status, string Review, Citation[] Sources);
public sealed record IndexUpdate(int Chunks, int EmbeddedChunks, int ReusedChunks);
public sealed record CitationCheck(string CitationId, string Sha256, string Text);
public sealed record ClaimReview(string CitationId, string Status);
public sealed record GroundedInput(string Query, string? Subject, string? Field, CitationCheck[]? Claims, int? TimeoutMs);
public sealed record GroundedAnswer(string Mode, string Status, string Review, string? Answer,
    Citation[] Sources, ClaimReview[] Claims);
public sealed record IndexStats(int Spaces, int Documents, int Chunks, long VectorBytes);

public sealed record ExtractInput(string Text, int? Sentences);
public sealed record ExactExcerpt(int Start, int Length, string Text);
public sealed record ExtractResult(string Status, string Review, ExactExcerpt[] Excerpts)
{
    public string Mode => "EXTRACTIVE";
}

public static partial class ExtractiveSummary
{
    [GeneratedRegex(@"\S[\s\S]*?(?:[.!?]+(?=\s|$)|$)", RegexOptions.CultureInvariant)]
    private static partial Regex Sentence();

    public static ExtractResult From(ExtractInput input)
    {
        var count = input.Sentences ?? 2;
        if (input.Text is not { Length: > 0 and <= 30_000 } || string.IsNullOrWhiteSpace(input.Text) ||
            count is < 1 or > 5)
            throw new ApiFault(400, "invalid_extract", "Texte non vide et nombre d’extraits de 1 à 5 requis.");
        var excerpts = Sentence().Matches(input.Text).Take(count)
            .Select(m => new ExactExcerpt(m.Index, m.Length, m.Value)).ToArray();
        return new("extractive_excerpt", "human_required", excerpts);
    }
}

public sealed class LocalIndex
{
    private sealed record Chunk(int Start, string Text, float[] Vector, HashSet<string> Terms);
    private sealed record Indexed(DocumentInput Data, string Hash, string VectorIdentity, Chunking Chunking, Chunk[] Chunks);
    private readonly Lock gate = new();
    private readonly SemaphoreSlim writes = new(1, 1);
    private readonly Dictionary<(string Owner, string Space), Dictionary<string, Indexed>> indexes = new();

    public async Task<IndexUpdate> Put(string owner, string space, string id, DocumentInput data, Model model,
        IAiProvider provider, CancellationToken token)
    {
        if (!Identity.ValidId(data.Version) || data.Title is not { Length: > 0 and <= 256 } ||
            data.Text is not { Length: > 0 and <= 30_000 } || string.IsNullOrWhiteSpace(data.Text) || data.Origin?.Length > 512 ||
            data.ExpectedVersion is not null && !Identity.ValidId(data.ExpectedVersion) ||
            data.Metadata is { } metadata && (metadata.Count > 16 ||
                metadata.Any(p => !Identity.ValidId(p.Key) || p.Value is not { Length: <= 256 })) ||
            data.Facts is { } facts && (facts.Length > 32 || facts.Any(f => !ValidAnchor(data.Text, f))))
            throw new ApiFault(400, "invalid_document", "Document, version ou provenance invalide.");
        var settings = data.Chunking ?? new Chunking();
        if (settings.Size is < 128 or > 1600 || settings.Overlap < 0 || settings.Overlap > settings.Size / 2)
            throw new ApiFault(400, "invalid_chunking", "Taille de 128 à 1 600, recouvrement de zéro à la moitié.");
        var parts = Split(data.Text, settings).ToArray();
        if (data.Facts?.Any(f => !parts.Any(p => f.Start >= p.Start && f.Start + f.Length <= p.Start + p.Text.Length)) == true)
            throw new ApiFault(400, "fact_not_indexed", "Chaque fait doit tenir dans un fragment indexé.");
        var key = (owner, space);
        var identity = VectorIdentity(provider, model);
        await writes.WaitAsync(token);
        try
        {
            Dictionary<string, float[]> vectors;
            lock (gate)
            {
                Indexed? previous = null;
                if (indexes.TryGetValue(key, out var existing))
                {
                    existing.TryGetValue(id, out previous);
                    if (existing.Count >= 16 && !existing.ContainsKey(id)) throw Capacity();
                }
                else if (indexes.Keys.Count(k => k.Owner == owner) >= 8) throw Capacity();
                if (previous?.Data.Version == data.Version)
                    throw new ApiFault(409, "version_exists", "Utilisez une nouvelle version pour remplacer le document.");
                if (data.ExpectedVersion is not null && previous?.Data.Version != data.ExpectedVersion)
                    throw new ApiFault(409, "version_conflict", "La version courante diffère de la version attendue.");
                if (existing?.Values.Any(d => d.VectorIdentity != identity) == true &&
                    (!data.Reindex || previous is null || data.ExpectedVersion != previous.Data.Version))
                    throw ReindexRequired();
                var existingChunks = existing?.Values.Sum(d => d.Chunks.Length) ?? 0;
                var netChunks = parts.Length - (previous?.Chunks.Length ?? 0);
                if (existingChunks + netChunks > 512 || indexes.Values.Sum(i => i.Values.Sum(d => d.Chunks.Length)) + netChunks > 4096)
                    throw Capacity();
                vectors = new(StringComparer.Ordinal);
                if (existing is not null && !data.Reindex)
                    foreach (var chunk in existing.Values.Where(d => d.VectorIdentity == identity && d.Chunking == settings)
                        .SelectMany(d => d.Chunks))
                        vectors.TryAdd(chunk.Text, chunk.Vector);
            }
            var missing = parts.Select(p => p.Text).Distinct(StringComparer.Ordinal).Where(t => !vectors.ContainsKey(t)).ToArray();
            foreach (var batch in missing.Chunk(16))
            {
                var response = await provider.Embed(model.Name, batch, token);
                for (var i = 0; i < batch.Length; i++)
                    vectors.Add(batch[i], response.Vectors[i]);
            }
            var chunks = parts.Select(p => new Chunk(p.Start, p.Text, vectors[p.Text], Terms(p.Text))).ToArray();
            if (chunks.Any(c => c.Vector.Length != chunks[0].Vector.Length)) throw ReindexRequired();
            token.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (!indexes.TryGetValue(key, out var docs)) indexes[key] = docs = new(StringComparer.Ordinal);
                if (!data.Reindex && docs.Any(p => p.Key != id && p.Value.VectorIdentity == identity &&
                    p.Value.Chunks[0].Vector.Length != chunks[0].Vector.Length)) throw ReindexRequired();
                docs[id] = new(data with { ApiToken = null }, Convert.ToHexString(Identity.Hash(data.Text)).ToLowerInvariant(),
                    identity, settings, chunks);
            }
            return new(chunks.Length, missing.Length, chunks.Length - missing.Length);
        }
        finally { writes.Release(); }
    }

    public async Task<bool> Delete(string owner, string space, string? id, CancellationToken token)
    {
        await writes.WaitAsync(token);
        try
        {
            lock (gate)
            {
                var key = (owner, space);
                if (id is null) return indexes.Remove(key);
                if (!indexes.TryGetValue(key, out var docs) || !docs.Remove(id)) return false;
                if (docs.Count == 0) indexes.Remove(key);
                return true;
            }
        }
        finally { writes.Release(); }
    }

    public async Task<EvidenceResult> Search(string owner, string space, SearchInput request, Model? model,
        IAiProvider provider, CancellationToken token)
    {
        var top = request.Top ?? 3;
        var strategy = request.Strategy ?? "hybrid";
        if (top is < 1 or > 10 || request.Query is not { Length: > 0 and <= 2_000 } ||
            string.IsNullOrWhiteSpace(request.Query) || strategy is not ("hybrid" or "lexical" or "vector"))
            throw new ApiFault(400, "invalid_search", "Question ou nombre de résultats invalide.");
        var documents = Snapshot(owner, space);
        if (documents.Length == 0) return new("no_evidence", "human_required", []);
        if (model is not null && documents.Any(d => d.Value.VectorIdentity != VectorIdentity(provider, model)))
            throw ReindexRequired();
        var query = model is null ? null : (await provider.Embed(model.Name,
            [provider is Ollama ? "Instruct: Retrouver le document qui répond à la question.\nQuery: " + request.Query :
                request.Query], token)).Vectors[0];
        if (query is not null && documents.Any(d => d.Value.Chunks.Any(c => c.Vector.Length != query.Length)))
            throw ReindexRequired();
        token.ThrowIfCancellationRequested();
        var terms = Terms(request.Query);
        var sources = documents.SelectMany(doc => doc.Value.Chunks.Select(chunk =>
        {
            var lexical = terms.Count == 0 ? 0 : (double)terms.Count(chunk.Terms.Contains) / terms.Count;
            double? vector = query is null ? null : Cosine(query, chunk.Vector);
            var score = strategy switch
            {
                "lexical" => lexical,
                "vector" => vector ?? 0,
                _ => 0.65 * (vector ?? 0) + 0.35 * lexical
            };
            return Cite(doc.Key, doc.Value, chunk.Start, chunk.Text.Length, score, lexical, vector);
        })).Where(item => strategy == "vector" ? item.Vector >= 0.30 : item.Lexical > 0 || item.Vector >= 0.30)
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Id, StringComparer.Ordinal).Take(top).ToArray();
        return new(sources.Length == 0 ? "no_evidence" : "unverified_evidence", "human_required", sources);
    }

    public GroundedAnswer Grounded(string owner, string space, GroundedInput request)
    {
        if (request.Query is not { Length: > 0 and <= 2000 } || string.IsNullOrWhiteSpace(request.Query) ||
            (request.Subject is null) != (request.Field is null) ||
            request.Subject is not null && (!Identity.ValidId(request.Subject) || !Identity.ValidId(request.Field)) ||
            request.Claims is { } claims && (claims.Length > 20 || claims.Any(c => !ValidCheck(c))))
            throw new ApiFault(400, "invalid_grounded", "Question, sélecteur de fait ou propositions invalides.");
        var documents = Snapshot(owner, space);
        Citation[] sources;
        if (request.Subject is not null)
        {
            sources = documents.SelectMany(doc => (doc.Value.Data.Facts ?? [])
                .Where(f => f.Subject == request.Subject && f.Field == request.Field)
                .Select(f => Cite(doc.Key, doc.Value, f.Start, f.Length, 1, fact: true)))
                .DistinctBy(c => c.Id).OrderBy(c => c.Id, StringComparer.Ordinal).ToArray();
        }
        else
        {
            var terms = Terms(request.Query);
            sources = documents.SelectMany(doc => doc.Value.Chunks.Select(chunk => Cite(doc.Key, doc.Value,
                chunk.Start, chunk.Text.Length, terms.Count == 0 ? 0 : (double)terms.Count(chunk.Terms.Contains) / terms.Count)))
                .Where(c => c.Score > 0).OrderByDescending(c => c.Score).ThenBy(c => c.Id, StringComparer.Ordinal)
                .Take(5).ToArray();
        }
        var reviews = (request.Claims ?? []).Select(c => Review(documents, c)).ToArray();
        var values = sources.Select(c => c.Text.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        var status = sources.Length == 0 ? "information_absent" : request.Subject is null ? "answer_unverified"
            : values.Length > 1 ? "conflicting_evidence" : "anchored_answer";
        return new("GROUNDED", status, "human_required", status == "anchored_answer" ? values[0] : null, sources, reviews);
    }

    public ClaimReview Verify(string owner, string space, CitationCheck request)
    {
        if (!ValidCheck(request)) throw new ApiFault(400, "invalid_citation", "Identifiant, digest ou extrait invalide.");
        return Review(Snapshot(owner, space), request);
    }

    public IndexStats Stats(string owner)
    {
        lock (gate)
        {
            var spaces = indexes.Where(pair => pair.Key.Owner == owner).Select(p => p.Value).ToArray();
            var documents = spaces.SelectMany(s => s.Values).ToArray();
            var chunks = documents.SelectMany(d => d.Chunks).ToArray();
            return new(spaces.Length, documents.Length, chunks.Length,
                chunks.Select(c => c.Vector).Distinct().Sum(v => (long)v.Length * sizeof(float)));
        }
    }

    private KeyValuePair<string, Indexed>[] Snapshot(string owner, string space)
    {
        lock (gate)
            return indexes.TryGetValue((owner, space), out var current) ? [.. current] : [];
    }

    private static Citation Cite(string id, Indexed doc, int start, int length, double score,
        double? lexical = null, double? vector = null, bool fact = false) => new(
        CitationId(id, doc.Data.Version, start, length, fact), id, doc.Data.Version, doc.Data.Title,
        doc.Data.Origin, doc.Hash, start, length, doc.Data.Text.Substring(start, length), score,
        doc.Data.Metadata, lexical, vector);

    private static ClaimReview Review(KeyValuePair<string, Indexed>[] documents, CitationCheck check)
    {
        foreach (var doc in documents)
        {
            if (!string.Equals(doc.Value.Hash, check.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
            var spans = doc.Value.Chunks.Select(c => (c.Start, Length: c.Text.Length, Fact: false))
                .Concat((doc.Value.Data.Facts ?? []).Select(f => (f.Start, f.Length, Fact: true)));
            foreach (var span in spans)
            {
                if (CitationId(doc.Key, doc.Value.Data.Version, span.Start, span.Length, span.Fact) == check.CitationId)
                    return new(check.CitationId, doc.Value.Data.Text.AsSpan(span.Start, span.Length).SequenceEqual(check.Text)
                        ? "exact_match" : "unsupported_claim");
            }
        }
        return new(check.CitationId, "unknown_reference");
    }

    private static string CitationId(string document, string version, int start, int length, bool fact) =>
        fact ? $"{document}:{version}:{start}:{length}" : $"{document}:{version}:{start}";

    private static bool ValidCheck(CitationCheck? check) => check is { CitationId.Length: > 0 and <= 160,
        Sha256.Length: 64, Text.Length: > 0 and <= 30_000 } && check.Sha256.All(char.IsAsciiHexDigit);

    private static bool ValidAnchor(string text, FactAnchor? f) => f is not null && Identity.ValidId(f.Subject) &&
        Identity.ValidId(f.Field) && f.Start >= 0 && f.Length is > 0 and <= 256 &&
        f.Start <= text.Length - f.Length && !char.IsLowSurrogate(text[f.Start]) &&
        !char.IsHighSurrogate(text[f.Start + f.Length - 1]) &&
        !string.IsNullOrWhiteSpace(text.Substring(f.Start, f.Length));

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "les", "des", "aux", "est", "une", "dans", "pour", "sur", "quel", "quelle", "quels", "quelles", "avec", "par", "qui"
    };

    private static HashSet<string> Terms(string value)
    {
        var normalized = new string(value.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        return Regex.Matches(normalized, @"[\p{L}\p{Nd}]+", RegexOptions.CultureInvariant)
            .Select(m => m.Value).Where(t => t.Length >= 3 && !StopWords.Contains(t)).ToHashSet(StringComparer.Ordinal);
    }

    public static IEnumerable<(int Start, string Text)> Split(string text, Chunking? settings = null)
    {
        settings ??= new();
        var elements = StringInfo.ParseCombiningCharacters(text);
        // Position en unités UTF-16. Les coupures respectent les éléments de texte Unicode.
        for (var i = 0; i < elements.Length; i += settings.Size - settings.Overlap)
        {
            var next = i + settings.Size;
            var end = next < elements.Length ? elements[next] : text.Length;
            yield return (elements[i], text[elements[i]..end]);
            if (end == text.Length) yield break;
        }
    }

    private static double Cosine(float[] a, float[] b)
    {
        double product = 0, aa = 0, bb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            product += (double)a[i] * b[i];
            aa += (double)a[i] * a[i];
            bb += (double)b[i] * b[i];
        }
        return aa == 0 || bb == 0 ? 0 : product / Math.Sqrt(aa * bb);
    }

    private static ApiFault Capacity() => new(429, "index_capacity", "Capacité de l’index en mémoire atteinte.");
    private static ApiFault ReindexRequired() =>
        new(409, "reindex_required", "L’espace vectoriel a changé. Réindexez les documents.");
    private static string VectorIdentity(IAiProvider provider, Model model) =>
        LocalAddress.Digest($"{provider.VectorIdentity}|{model.Name}|{model.Digest}|unicode-v1|cosine-v1");
}
