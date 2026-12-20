using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Odai;

namespace Studio;

internal sealed partial class StudioWindow
{
    private const int SummaryPortionLimit = 12;
    private static readonly JsonElement SummarySchema = JsonSerializer.Deserialize<JsonElement>(
        """{"type":"object","properties":{"summary":{"type":"string"}},"required":["summary"],"additionalProperties":false}""");

    private enum SummaryMode { Written, Faithful, Points }

    private sealed record SummaryResult(string Title, string Source, SummaryPassage[] Faithful, SummaryPassage[] Points, SummaryPassage[] Required,
        int ExtractEnd, ReviewedSummary? Written = null, int WrittenEnd = 0, int Portions = 0, string? Provider = null,
        string? Notice = null, int FaithfulPortions = 0);

    private static string SummaryLabel(SummaryMode mode) => mode switch
    {
        SummaryMode.Written => "Résumé rédigé",
        SummaryMode.Faithful => "Synthèse fidèle",
        _ => "Points essentiels"
    };

    private async Task Summarize(string title, string snapshot, Action<SummaryResult> show)
    {
        if (string.IsNullOrWhiteSpace(snapshot))
        {
            operationStatus.Text = Ui.T("Saisissez un texte à synthétiser.");
            return;
        }

        var target = ChatTarget();
        var hasModel = models.SelectedItem is string;
        var validSettings = TrySettings(out var preferences, reportInvalid: false);
        var useModel = hasModel && validSettings;
        await Run(async token =>
        {
            var end = Summary.CompletePrefix(snapshot, Summary.ExtractLimit, int.MaxValue);
            var result = await Task.Run(() =>
            {
                var input = snapshot[..end];
                var points = Summary.Extract(input, token);
                var required = SummaryFidelity.RequiredPassages(Summary.Passages(input, token), token);
                var faithful = required.Concat(points).Distinct().OrderBy(passage => passage.Start).ToArray();
                return new SummaryResult(title, snapshot, faithful, points, required, end);
            }, token);
            if (!useModel)
                result = result with { Notice = Ui.T(hasModel ? "Réglages IA invalides." : "Aucun modèle conversationnel vérifié.") };
            else
            {
                try { result = await WriteSummary(result, preferences, target, token); }
                catch (Exception e) when (e is ServiceError or IOException or JsonException or InvalidOperationException)
                {
                    if (e is ServiceError service) LocalSession.Current?.Event(service.Message);
                    result = result with { Notice = e is ServiceError failure ? failure.UserMessage : Ui.T("Synthèse IA indisponible.") };
                }
            }
            token.ThrowIfCancellationRequested();
            show(result);
            operationStatus.Text = Ui.T(result.Faithful.Length == 0 && result.Written is null
                ? "Aucun passage exploitable."
                : Incomplete(result, result.Written is null ? SummaryMode.Faithful : SummaryMode.Written)
                    ? "Synthèse incomplète." : "Synthèse prête.");
        }, generates: useModel);
    }

    private async Task<SummaryResult> WriteSummary(SummaryResult fallback, Settings settings, LocalTarget target, CancellationToken token)
    {
        await EnsureInstance(false, token);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMinutes(2));
        var maxTokens = Math.Min(768, settings.Context / 3);
        var maxBytes = Math.Min(3000, settings.Context - maxTokens - 450);
        var end = 0;
        var count = 0;
        var paragraphs = new List<string>();
        var references = new List<SummaryPassage>();
        var required = fallback.Required.ToHashSet();
        var seenSource = new HashSet<string>(StringComparer.Ordinal);
        var seenClaims = new HashSet<string>(StringComparer.Ordinal);
        var condensed = false;
        var faithfulPortions = 0;
        string? notice = null;
        try
        {
            while (end < fallback.ExtractEnd && count < SummaryPortionLimit)
            {
                budget.Token.ThrowIfCancellationRequested();
                var length = Summary.PortionLength(fallback.Source[end..fallback.ExtractEnd], maxBytes);
                if (length == 0) break;
                var original = Summary.Passages(fallback.Source.Substring(end, length), budget.Token, end)
                    .Where(passage => seenSource.Add(SummaryFidelity.Key(passage.Text)) || required.Contains(passage)).ToArray();
                if (original.Length > 0)
                {
                    var protectedPassages = original.Where(required.Contains).ToArray();
                    // Focus the model on the protected statements in dense portions. Review against the complete portion.
                    var focused = protectedPassages.Length > 0 && (original.Length >= 9 || protectedPassages.Length >= 3)
                        ? protectedPassages : original;
                    var input = string.Join(" ", focused.Select(passage => passage.Text));
                    var draft = await RequestSummary(input, settings, target, maxTokens, SummaryMismatch.None, budget.Token);
                    var mismatch = ReviewPortion(draft, original, protectedPassages, settings.Language, budget.Token, out var reviewed);
                    if (mismatch != SummaryMismatch.None)
                    {
                        draft = await RequestSummary(input, settings, target, maxTokens, mismatch, budget.Token);
                        mismatch = ReviewPortion(draft, original, protectedPassages, settings.Language, budget.Token, out reviewed);
                    }
                    if (reviewed is null)
                    {
                        notice ??= Ui.T(MismatchMessage(mismatch));
                        var local = Summary.Extract(fallback.Source.Substring(end, length), budget.Token)
                            .Select(passage => passage with { Start = passage.Start + end });
                        var exact = protectedPassages.Concat(local).Distinct()
                            .OrderBy(passage => passage.Start)
                            .Where(passage => seenClaims.Add(SummaryFidelity.Key(passage.Text)) || required.Contains(passage)).ToArray();
                        if (exact.Length > 0)
                        {
                            faithfulPortions++;
                            paragraphs.Add(Ui.F("Synthèse fidèle · portion {0}", count + 1) + "\n" +
                                string.Join(" ", exact.Select(passage => passage.Text)));
                            references.AddRange(exact);
                        }
                    }
                    else
                    {
                        var newClaims = Summary.Passages(reviewed.Text, budget.Token)
                            .Where(passage =>
                            {
                                var key = SummaryFidelity.Key(passage.Text);
                                return seenClaims.Add(key) || reviewed.RequiredClaims.Contains(key);
                            })
                            .Select(passage => passage.Text).ToArray();
                        if (newClaims.Length > 0) paragraphs.Add(string.Join(" ", newClaims));
                        condensed |= newClaims.Any(claim => !seenSource.Contains(SummaryFidelity.Key(claim)));
                        references.AddRange(reviewed.Sources);
                    }
                }
                count++;
                end += length;
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            notice = Ui.T("Limite de temps atteinte pour le résumé rédigé.");
        }

        if (paragraphs.Count == 0)
            return fallback with { Notice = notice ?? Ui.T("Aucun passage complet dans le périmètre du modèle.") };
        if (!condensed)
            return fallback with { Notice = notice ?? Ui.T(MismatchMessage(SummaryMismatch.Compression)) };
        return fallback with
        {
            Written = new ReviewedSummary(string.Join("\n\n", paragraphs),
                references.Distinct().OrderBy(passage => passage.Start).ToArray(), []),
            WrittenEnd = end, Portions = count, Provider = ProviderName(target.Provider), Notice = notice,
            FaithfulPortions = faithfulPortions
        };
    }

    private static SummaryMismatch ReviewPortion(string draft, SummaryPassage[] original, SummaryPassage[] required, string language,
        CancellationToken token, out ReviewedSummary? reviewed)
    {
        var mismatch = SummaryFidelity.Review(draft, original, token, out reviewed, language: language);
        if (reviewed is null || required.ToHashSet().IsSubsetOf(reviewed.Sources)) return mismatch;
        reviewed = null;
        return SummaryMismatch.Relations;
    }

    private async Task<string> RequestSummary(string input, Settings settings, LocalTarget target, int maxTokens,
        SummaryMismatch mismatch, CancellationToken token)
    {
        var language = settings.Language switch { "en" => "anglais", "de" => "allemand", "es" => "espagnol", "it" => "italien", _ => "français" };
        var instruction = $"Fais une synthèse condensée, pas une liste, en {language}. " +
            "Garde les faits essentiels et leurs liens, les noms, tous les nombres, dates et unités avec leur objet. " +
            "Garde les vérifications encore à faire et ce à quoi s’applique chaque obligation ou réserve. " +
            "Respecte le degré de certitude, le stade des projets, les obligations, les négations et le sens des conditions. " +
            "Écris des phrases complètes, avec les accords corrects. Aucun fait ajouté. Omets les détails de diffusion. Rends le texte dans summary.";
        var system = mismatch == SummaryMismatch.None ? instruction : instruction + "\n" + (mismatch switch
        {
            SummaryMismatch.Values => "Corrige la tentative précédente. Ne calcule aucun écart ou total. Répète chaque valeur et son unité explicite avec sa période. Conserve les clauses exactes si nécessaire.",
            SummaryMismatch.Names => "Corrige la tentative précédente. Conserve les noms tels qu’ils figurent dans la source, sans ajouter d’entité.",
            SummaryMismatch.Relations => "Corrige la tentative précédente. Ne précise jamais une période de comparaison absente du texte. Reprends les clauses sensibles telles quelles si nécessaire.",
            SummaryMismatch.Nuance => "Recopie les phrases qui indiquent une condition ou le stade d’un projet, avec le qualificatif exact. Condense les autres faits. Ne déduis aucun total, écart ou période.",
            SummaryMismatch.Grammar => "Recopie les phrases introduites par « si » ou dont l’accord est incertain. Emploie des phrases complètes et un verbe conjugué dans les propositions conditionnelles que tu rédiges.",
            _ => "Réécris le résumé en fusionnant les idées. Laisse de côté la diffusion du document et conserve le sujet précis de chaque fait."
        });
        var id = Guid.NewGuid();
        try
        {
            ReportResponse();
            using var response = await connection.Send(HttpMethod.Post, "v1/chat", new
            {
                model = settings.Model, settings.Context, settings.Language, thinking = "off", temperature = 0,
                target.Provider, target.Endpoint, target.ApiToken,
                timeoutMs = 35_000, maxTokens, system, schema = SummarySchema,
                messages = new[] { new Message("user", input) }
            }, id, token);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
            string? draft = null;
            while (await reader.ReadLineAsync(token) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var frame = JsonDocument.Parse(line);
                var item = frame.RootElement;
                switch (item.GetProperty("type").GetString())
                {
                    case "error": throw new ServiceError(item.GetProperty("code").GetString() ?? "http_error");
                    case "done": return item.GetProperty("reason").GetString() == "stop" ? draft ?? "" : "";
                    case "structured":
                        var value = item.GetProperty("value");
                        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("summary", out var summary) &&
                            summary.ValueKind == JsonValueKind.String) draft = summary.GetString();
                        break;
                }
            }
            throw new ServiceError("incomplete_stream");
        }
        catch (OperationCanceledException)
        {
            await CancelCoreRequest(id);
            throw;
        }
    }

    private static string MismatchMessage(SummaryMismatch mismatch) => mismatch switch
    {
        SummaryMismatch.Values => "Les chiffres, dates ou unités du résumé n’ont pas tous été retrouvés à l’identique.",
        SummaryMismatch.Names => "Les noms du résumé n’ont pas tous pu être reliés à la source.",
        SummaryMismatch.Relations => "Une négation, une condition ou un lien entre les faits n’a pas pu être confirmé.",
        SummaryMismatch.Nuance => "Une modalité, une réserve ou un degré de certitude n’a pas pu être confirmé.",
        SummaryMismatch.Grammar => "Un problème d’accord ou de syntaxe reste détecté dans le résumé.",
        SummaryMismatch.Compression => "Le modèle a repris le texte sans reformulation suffisante.",
        _ => "Des éléments du résumé n’ont pas pu être reliés à un passage source."
    };

    private sealed record SummaryOption(SummaryMode Mode)
    {
        public override string ToString() => Ui.T(SummaryLabel(Mode));
    }

    private static bool Incomplete(SummaryResult result, SummaryMode mode) => mode switch
    {
        SummaryMode.Written => SummaryFidelity.IsIncomplete(result.WrittenEnd, result.Source.Length, result.Required, result.Written?.Sources ?? []),
        SummaryMode.Points => SummaryFidelity.IsIncomplete(result.ExtractEnd, result.Source.Length, result.Required, result.Points),
        _ => SummaryFidelity.IsIncomplete(result.ExtractEnd, result.Source.Length, result.Required, result.Faithful)
    };

    private sealed class SummaryPresentation
    {
        private readonly ComboBox mode = Select("Type de synthèse");
        private readonly TextBlock method = Label("", 13, false, Muted);
        private readonly TextBlock sourcesTitle = Label("", 13, false, Muted);
        private readonly Expander sources = HistoryPanel("Sources et passages exacts");
        private readonly ListBox references = Named(new ListBox { MinHeight = 50, MaxHeight = 116 }, "Références de synthèse");
        private readonly Button open = Action("Ouvrir le passage source");
        private readonly Button copy = Action("Copier avec les sources");
        private readonly Action<string, string> render;

        internal SummaryResult? Result { get; private set; }
        internal SummaryMode Mode => (mode.SelectedItem as SummaryOption)?.Mode ?? SummaryMode.Faithful;
        internal Control Header { get; }
        internal Control Sources => sources;

        internal SummaryPresentation(StudioWindow owner, Action<string, string> render)
        {
            this.render = render;
            mode.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            Header = Vertical(4, mode, method);
            Header.IsVisible = sources.IsVisible = false;
            ActionCaption(open, "Ouvrir le passage source");
            ActionCaption(copy, "Copier avec les sources");
            sources.Content = Vertical(5, sourcesTitle, references, Wrap(open, copy));
            mode.SelectionChanged += (_, _) => Render();
            references.SelectionChanged += (_, _) => open.IsEnabled = references.SelectedIndex >= 0;
            open.Click += async (_, _) => await Open();
            references.DoubleTapped += async (_, _) => await Open();
            references.KeyDown += async (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                await Open();
            };
            copy.Click += async (_, _) =>
            {
                if (Result is not { } result || owner.Clipboard is not { } clipboard) return;
                try
                {
                    var exact = string.Join("\n\n", Passages(result).Select((passage, index) => $"[{index + 1}] {passage.Text}"));
                    await clipboard.SetTextAsync(string.Join("\n", DisplayTitle(result), method.Text, sourcesTitle.Text) + "\n\n" +
                        Compose(result) + "\n\n" + Ui.T("Sources et passages exacts") + "\n\n" + exact);
                    owner.operationStatus.Text = Ui.T("Réponse copiée.");
                }
                catch (Exception) { owner.operationStatus.Text = Ui.T("Presse-papiers indisponible."); }
            };

            async Task Open()
            {
                if (Result is not { } result || references.SelectedIndex < 0 ||
                    references.SelectedIndex >= Passages(result).Length) return;
                var passage = Passages(result)[references.SelectedIndex];
                if (!result.Source.AsSpan(passage.Start, passage.Text.Length).SequenceEqual(passage.Text)) return;
                await owner.ShowDetail(owner, "Passage dans le texte source", result.Title + "\n\n" + passage.Text);
            }
        }

        internal void Show(SummaryResult? result, SummaryMode? display = null)
        {
            Result = result;
            Header.IsVisible = result is not null;
            sources.IsExpanded = false;
            var choices = Enum.GetValues<SummaryMode>().Where(value => value != SummaryMode.Written || result?.Written is not null)
                .Select(value => new SummaryOption(value)).ToArray();
            mode.ItemsSource = choices;
            mode.SelectedItem = choices.FirstOrDefault(choice => choice.Mode == display) ?? choices[0];
            Render();
        }

        private SummaryPassage[] Passages(SummaryResult result) => Mode switch
        {
            SummaryMode.Written => result.Written?.Sources ?? [],
            SummaryMode.Points => result.Points,
            _ => result.Faithful
        };

        private string Compose(SummaryResult result)
        {
            var text = Mode switch
            {
                SummaryMode.Written => result.Written?.Text ?? "",
                SummaryMode.Points => string.Join("\n\n", result.Points.Select(passage => "• " + passage.Text)),
                _ => string.Join("\n\n", result.Faithful.Select(passage => passage.Text))
            };
            return Incomplete(result, Mode) ? Ui.T("Synthèse incomplète.") + "\n\n" + text : text;
        }

        private string DisplayTitle(SummaryResult result) => Ui.T(Mode == SummaryMode.Written && result.FaithfulPortions > 0
            ? "Résumé rédigé et extraits signalés" : SummaryLabel(Mode));

        private void Render()
        {
            if (Result is not { } result)
            {
                sources.IsVisible = false;
                references.ItemsSource = null;
                return;
            }
            var passages = Passages(result);
            var partial = (Mode == SummaryMode.Written ? result.WrittenEnd : result.ExtractEnd) < result.Source.Length;
            method.Text = Mode switch
            {
                SummaryMode.Written => Ui.F("Rédigé avec {0} · contrôles automatiques. Relisez à l’aide des sources.", result.Provider),
                SummaryMode.Faithful => Ui.T("Extraits sélectionnés dans le texte, sans reformulation."),
                _ => Ui.T("Procédé extractif local. Phrases tirées du texte.")
            };
            if (Mode == SummaryMode.Written && result.Portions > 1)
                method.Text += "\n" + Ui.F("{0} portions analysées puis consolidées.", result.Portions);
            if (Mode == SummaryMode.Written && result.FaithfulPortions > 0)
                method.Text += "\n" + Ui.F("{0} portion(s) présentée(s) en synthèse fidèle après contrôle.", result.FaithfulPortions);
            if (partial) method.Text += "\n" + Ui.T("Synthèse partielle. Seul le début du texte a été traité.");
            else if (Incomplete(result, Mode))
                method.Text += "\n" + Ui.T("La synthèse ne couvre pas tous les faits indispensables. Consultez le texte source.");
            if (Mode == SummaryMode.Faithful && result.Written is null)
                method.Text += "\n" + Ui.T("Résumé rédigé indisponible. Synthèse fidèle affichée.");
            if (Mode != SummaryMode.Points && result.Notice is { } notice) method.Text += "\n" + notice;
            if (passages.Length == 0) method.Text += "\n" + Ui.T("Aucun passage exploitable.");
            sourcesTitle.Text = Ui.F("Source · {0}", result.Title);
            sources.IsVisible = passages.Length > 0;
            open.IsEnabled = false;
            references.ItemsSource = passages.Select((passage, index) =>
            {
                var preview = passage.Text.Length > 90 ? passage.Text[..Summary.Prefix(passage.Text, 90, int.MaxValue)] + "…" : passage.Text;
                return $"[{index + 1}] {preview}";
            }).ToArray();
            render(Compose(result), DisplayTitle(result));
        }
    }
}
