using System.Collections.ObjectModel;
using Odai;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Studio;

internal sealed partial class StudioWindow
{
    private sealed class SessionDocument(string id, string title, string text, string? subject, string? field, string? value)
    {
        public string Id { get; } = id;
        public string Title { get; } = title;
        public string Text { get; } = text;
        public string? Subject { get; } = subject;
        public string? Field { get; } = field;
        public string? Value { get; } = value;
        public Guid? IndexedOn { get; set; }
        public string? IndexVersion { get; set; }
        public LocalTarget? IndexedTarget { get; set; }
        public string? IndexedModel { get; set; }
    }

    private sealed record Source(string Document, string Title, int Start, int Length, string Text, string Version,
        string? CitationId, string? Sha256)
    {
        public override string ToString() => Title + " · " +
            (Text.Length > 90 ? Text[..Summary.Prefix(Text, 90, int.MaxValue)] + "…" : Text);
    }

    private sealed record DocumentItem(SessionDocument Document, string State)
    {
        public override string ToString() => $"{Document.Title} · {State}";
    }

    private readonly string space = "studio-" + Guid.NewGuid().ToString("N");
    private readonly List<SessionDocument> documents = [];
    private readonly ObservableCollection<Source> citationItems = [];
    private readonly TextBox documentTitle = Field("Titre du document", "Titre du document"),
        documentInput = Multi("Texte du document", "Collez un texte ou ouvrez un fichier UTF-8…"),
        docSubject = Field("Sujet ancré", "Sujet (ex. halle)"),
        docField = Field("Champ ancré", "Champ (ex. horaire)"),
        docValue = Field("Valeur exacte", "Valeur exacte dans le texte"),
        query = Field("Question aux documents", "Question ou mots à rechercher…"),
        querySubject = Field("Sujet recherché", "Sujet"),
        queryField = Field("Champ recherché", "Champ"),
        sourceText = Multi("Passage dans le texte source", "", true);
    private readonly ListBox docItems = Named(new ListBox { MinHeight = 65, MaxHeight = 125 }, Ui.T("Documents de session"));
    private readonly ListBox citationList = Named(new ListBox { MinHeight = 60, MaxHeight = 138 }, "Citations disponibles");
    private readonly TextBlock documentStatus = Label("Index temporaire. Les textes collés restent dans cette fenêtre.", 13, false, Muted),
        sourceStatus = Label("Sélectionnez un résultat pour ouvrir le passage.", 13, false, Muted);
    private readonly TextBlock documentFeedback = Label("", 14);
    private readonly List<Button> documentSummaryActions = [];
    private bool indexVerified, updatingDocumentList;
    private SessionDocument? extractSource;

    private Control Documents()
    {
        Avalonia.Automation.AutomationProperties.SetLiveSetting(documentFeedback, Avalonia.Automation.AutomationLiveSetting.Polite);
        docItems.SelectionChanged += (_, _) =>
        {
            if (updatingDocumentList || docItems.SelectedItem is not DocumentItem selected) return;
            citationList.SelectedItem = null;
            sourceText.Text = selected.Document.Text;
            sourceText.SelectionStart = sourceText.SelectionEnd = 0;
            sourceStatus.Text = selected.Document.Title;
        };
        citationList.ItemsSource = citationItems;
        citationList.SelectionChanged += async (_, _) =>
        {
            if (citationList.SelectedItem is Source entry)
                await ShowSource(entry);
        };
        var add = Action("Ajouter à l’index", true);
        var open = Action("Ouvrir un texte");
        var reindex = Action("Réindexer");
        var remove = Action("Retirer de l’index");
        var summarize = Action("Synthèse", true);
        var summarizeSelection = Action("Synthétiser la sélection");
        var exact = Action("Extraits exacts");
        var exactSelection = Action("Extraire de la sélection");
        documentSummaryActions.AddRange([summarize, summarizeSelection, exact, exactSelection]);

        var output = Multi("Résultat de synthèse", "", true);
        output.Height = 205;
        readingControls.Add(output);
        var summaryTitle = Label("Résumé rédigé", 19, true);
        var summaryCopy = Action("Copier");
        ActionCaption(summaryCopy, "Copier");
        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        header.Children.Add(summaryTitle);
        Put(header, summaryCopy, 0, 1);
        var summary = new SummaryPresentation(this, (text, title) =>
        {
            output.Text = text;
            summaryTitle.Text = title;
            summaryCopy.IsEnabled = text.Length > 0;
        });
        var summaryCard = Panel(Vertical(8, header, summary.Header, output, summary.Sources));
        summaryCard.IsVisible = false;
        summaryCopy.Click += async (_, _) =>
        {
            if (Clipboard is not { } clipboard || string.IsNullOrEmpty(output.Text)) return;
            try { await clipboard.SetTextAsync(output.Text); operationStatus.Text = Ui.T("Réponse copiée."); }
            catch (Exception) { operationStatus.Text = Ui.T("Presse-papiers indisponible."); }
        };
        summarize.Click += async (_, _) => await Summarize(DraftTitle(), documentInput.Text ?? "", ShowResult);
        summarizeSelection.Click += async (_, _) =>
        {
            if (SelectedDocument() is { } selected)
                await Summarize(selected.Title, selected.Text, ShowResult);
        };
        documentInput.MinHeight = 100;
        documentInput.MaxHeight = 190;
        var anchor = new Expander
        {
            Header = Ui.T("Ancrer une valeur (facultatif)"),
            Content = Vertical(4, Label("Exemple : contrat, statut, signé. La valeur doit apparaître une seule fois dans le texte."),
                docSubject, docField, docValue)
        };
        documentTitle.PlaceholderText = Ui.T("Titre pour la recherche documentaire");
        var preparation = Named(new Expander { Header = Label("Coller ou modifier un texte"), IsExpanded = true,
            Content = Vertical(8, documentInput, Wrap(summarize, exact), documentTitle, Wrap(add), anchor) }, "Coller ou modifier un texte");
        var list = Panel(Vertical(9, Label("Documents de session", 19, true), documentStatus,
            Wrap(open), preparation, docItems, Wrap(summarizeSelection, exactSelection),
            new Expander { Header = Label("Gérer l’index"), Content = Wrap(reindex, remove) }));

        add.Click += async (_, _) => await AddDocument();
        open.Click += async (_, _) => { await OpenTextFile(); if (documentInput.Text?.Length > 0) preparation.IsExpanded = true; };
        reindex.Click += async (_, _) =>
        {
            if (docItems.SelectedItem is not DocumentItem selected) return;
            var target = EmbeddingTarget();
            var model = localAi.EmbeddingModel;
            await Run(async token => { await EnsureInstance(false, token); await Index(selected.Document, target, model, true, token); }, feedback: documentFeedback);
        };
        remove.Click += async (_, _) =>
        {
            if (docItems.SelectedItem is not DocumentItem selected) return;
            await Run(async token =>
            {
                await EnsureInstance(false, token);
                if (selected.Document.IndexedOn == lastInstance)
                {
                    try { await connection.Json(HttpMethod.Delete, DocumentPath(selected.Document), null, token); }
                    catch (ServiceError e) when (e.Status == 404) { }
                }
                documents.Remove(selected.Document);
                ClearCitations();
                UpdateDocumentList();
                documentFeedback.Text = Ui.T("Document retiré de l’index de session. Le fichier source est intact.");
            }, feedback: documentFeedback);
        };
        var search = Action("Rechercher", true);
        var grounded = Action("Réponse à partir des documents");
        foreach (var (button, caption) in new[] { (open, "Ouvrir un texte"), (add, "Ajouter à l’index"),
                     (reindex, "Réindexer"), (remove, "Retirer de l’index"), (summarize, "Synthèse"),
                     (summarizeSelection, "Synthétiser la sélection"), (exactSelection, "Extraire de la sélection"),
                     (search, "Rechercher"), (exact, "Extraits exacts"), (grounded, "Réponse à partir des documents") })
            ActionCaption(button, caption);
        search.Click += async (_, _) => await Search(false);
        grounded.Click += async (_, _) => await Search(true);
        sourceText.Height = 205;
        var source = Panel(Vertical(8, Label("Passage dans le texte source", 19, true), sourceStatus, sourceText));
        var results = Panel(Vertical(8, Label("Recherche et passages", 19, true), query,
            Wrap(search, grounded),
            new Expander { Header = Label("Chercher un champ ancré"), Content = Vertical(4, querySubject, queryField) },
            citationList));
        exact.Click += async (_, _) => await ExtractDocument(DraftTitle(), documentInput.Text ?? "");
        exactSelection.Click += async (_, _) =>
        {
            if (SelectedDocument() is { } selected)
                await ExtractDocument(selected.Title, selected.Text, selected);
        };
        return new ScrollViewer { Content = Vertical(12, Heading("Documents"), documentFeedback,
            ResponsiveColumns(list, Vertical(12, summaryCard, source, results), 720)) };

        void ShowResult(SummaryResult result)
        {
            summary.Show(result);
            summaryCard.IsVisible = true;
            if (summaryCard.IsAttachedToVisualTree())
                Dispatcher.UIThread.Post(() => summaryCard.BringIntoView(), DispatcherPriority.Loaded);
        }

        string DraftTitle() => string.IsNullOrWhiteSpace(documentTitle.Text) ? Ui.T("Texte du document") : documentTitle.Text.Trim();

        SessionDocument? SelectedDocument()
        {
            if (docItems.SelectedItem is DocumentItem selected) return selected.Document;
            documentFeedback.Text = Ui.T("Sélectionnez un document dans la liste de session.");
            return null;
        }

        async Task ExtractDocument(string title, string text, SessionDocument? selected = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                operationStatus.Text = Ui.T("Collez ou ouvrez le texte à traiter.");
                return;
            }
            if (text.Length > 30_000)
            {
                operationStatus.Text = Ui.T("Le texte dépasse 30 000 caractères.");
                return;
            }
            var snapshot = selected ?? new SessionDocument(Guid.NewGuid().ToString("N"), title, text, null, null, null);
            await Run(async token =>
            {
                await EnsureInstance(false, token);
                var result = await connection.Json(HttpMethod.Post, "v1/extract", new { text, sentences = 5 }, token);
                ClearCitations();
                if (selected is null) extractSource = snapshot;
                foreach (var item in result.GetProperty("excerpts").EnumerateArray())
                    citationItems.Add(new Source(snapshot.Id, snapshot.Title, item.GetProperty("start").GetInt32(),
                        item.GetProperty("length").GetInt32(), item.GetProperty("text").GetString()!, "session", null, null));
                documentFeedback.Text = Ui.F("{0} extrait(s) exact(s).", citationItems.Count);
                if (results.IsAttachedToVisualTree())
                    Dispatcher.UIThread.Post(() => results.BringIntoView(), DispatcherPriority.Loaded);
            }, feedback: documentFeedback);
        }
    }

    private async Task OpenTextFile()
    {
        if (active is not null) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = Ui.T("Ouvrir un texte UTF-8"),
                AllowMultiple = false,
                FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType(Ui.T("Textes")) { Patterns = ["*.txt", "*.md", "*.csv", "*.json", "*.log"] }]
            });
            if (files.Count == 0) return;
            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true), true);
            var buffer = new char[30_001];
            var count = await reader.ReadBlockAsync(buffer);
            if (count > 30_000) { documentFeedback.Text = Ui.T("Le texte dépasse 30 000 caractères."); return; }
            documentTitle.Text = Path.GetFileNameWithoutExtension(files[0].Name);
            documentInput.Text = new string(buffer, 0, count);
            operationStatus.Text = Ui.T("Document ouvert. Vous pouvez le synthétiser directement.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        { documentFeedback.Text = Ui.T("Impossible de lire ce fichier texte."); }
    }

    private async Task AddDocument()
    {
        var title = documentTitle.Text?.Trim() ?? "";
        var text = documentInput.Text ?? "";
        var subject = docSubject.Text?.Trim();
        var field = docField.Text?.Trim();
        var value = docValue.Text ?? "";
        if (title.Length is < 1 or > 256 || text.Length is < 1 or > 30_000 || string.IsNullOrWhiteSpace(text))
        { documentFeedback.Text = Ui.T("Indiquez un titre et un texte non vide (30 000 caractères maximum)."); return; }
        var anchor = new[] { subject, field, value }.Any(v => !string.IsNullOrWhiteSpace(v));
        if (anchor && (!Identity.ValidId(subject) || !Identity.ValidId(field) || string.IsNullOrWhiteSpace(value)
            || value.Length > 256 || !text.Contains(value, StringComparison.Ordinal) ||
            text.IndexOf(value, StringComparison.Ordinal) != text.LastIndexOf(value, StringComparison.Ordinal)))
        { documentFeedback.Text = Ui.T("L’ancre exige sujet, champ et une valeur textuelle présente une seule fois."); return; }
        if (documents.Count >= 16) { documentFeedback.Text = Ui.T("La session contient déjà 16 documents."); return; }
        var target = EmbeddingTarget();
        var model = localAi.EmbeddingModel;
        await Run(async token =>
        {
            await EnsureInstance(false, token);
            var doc = new SessionDocument(Guid.NewGuid().ToString("N"), title, text, subject, field, value);
            await Index(doc, target, model, false, token);
            documents.Add(doc);
            UpdateDocumentList();
            docItems.SelectedIndex = documents.Count - 1;
        }, feedback: documentFeedback);
    }

    private async Task Index(SessionDocument doc, LocalTarget target, string? model, bool reindex, CancellationToken token)
    {
        if (target.Provider == LocalAiSettings.LmStudio && model is null) throw new ServiceError("model_missing");
        var facts = !string.IsNullOrEmpty(doc.Value)
            ? new[] { new { doc.Subject, doc.Field, start = doc.Text.IndexOf(doc.Value, StringComparison.Ordinal), length = doc.Value.Length } }
            : null;
        var expectedVersion = doc.IndexedOn == lastInstance ? doc.IndexVersion : null;
        var version = expectedVersion is null ? "v1" : Guid.NewGuid().ToString("N");
        await connection.Json(HttpMethod.Put, DocumentPath(doc), new
        {
            doc.Title, doc.Text, version, facts, target.Provider, target.Endpoint, target.ApiToken, model, reindex, expectedVersion
        }, token);
        doc.IndexedOn = lastInstance;
        doc.IndexVersion = version;
        doc.IndexedTarget = target with { ApiToken = null };
        doc.IndexedModel = model;
        ClearCitations();
        UpdateDocumentList();
        documentFeedback.Text = Ui.F("Document indexé : {0}.", doc.Title);
    }

    private async Task Search(bool grounded)
    {
        if (string.IsNullOrWhiteSpace(query.Text)) { documentFeedback.Text = Ui.T("Saisissez une question ou des mots-clés."); return; }
        var subject = string.IsNullOrWhiteSpace(querySubject.Text) ? null : querySubject.Text.Trim();
        var field = string.IsNullOrWhiteSpace(queryField.Text) ? null : queryField.Text.Trim();
        var question = query.Text;
        var target = EmbeddingTarget();
        var model = localAi.EmbeddingModel;
        if (grounded && ((subject is null) != (field is null) ||
            subject is not null && (!Identity.ValidId(subject) || !Identity.ValidId(field))))
        { documentFeedback.Text = Ui.T("Indiquez ensemble le sujet et le champ, sous forme d’identifiants simples."); return; }
        await Run(async token =>
        {
            await EnsureInstance(false, token);
            var result = grounded
                ? await connection.Json(HttpMethod.Post, $"v1/spaces/{space}/grounded", new { query = question, subject, field }, token)
                : await connection.Json(HttpMethod.Post, $"v1/spaces/{space}/search",
                    new { query = question, target.Provider, target.Endpoint, target.ApiToken, model }, token);
            ClearCitations();
            foreach (var item in result.GetProperty("sources").EnumerateArray())
                citationItems.Add(new Source(item.GetProperty("document").GetString()!, item.GetProperty("title").GetString()!,
                    item.GetProperty("start").GetInt32(), item.GetProperty("length").GetInt32(),
                    item.GetProperty("text").GetString()!, item.GetProperty("version").GetString()!,
                    item.GetProperty("id").GetString(), item.GetProperty("sha256").GetString()));
            documentFeedback.Text = result.GetProperty("status").GetString() switch
            {
                "conflicting_evidence" => Ui.T("Sources contradictoires. Aucune valeur n’a été retenue."),
                "information_absent" or "no_evidence" => Ui.T("Information absente de l’index de session."),
                "anchored_answer" => Ui.F("Valeur citée : {0} · à vérifier dans la source.", result.GetProperty("answer").GetString()),
                _ => Ui.F("{0} passage(s). La réponse reste à vérifier.", citationItems.Count)
            };
        }, feedback: documentFeedback);
    }

    private async Task ShowSource(Source entry)
    {
        var doc = documents.FirstOrDefault(d => d.Id == entry.Document) ??
            (extractSource?.Id == entry.Document ? extractSource : null);
        if (doc is null || entry.Start < 0 || entry.Length < 0 || entry.Start > doc.Text.Length - entry.Length ||
            !doc.Text.AsSpan(entry.Start, entry.Length).SequenceEqual(entry.Text))
        { sourceStatus.Text = Ui.T("Le passage ne correspond plus à la source conservée."); return; }
        sourceText.Text = doc.Text;
        sourceText.SelectionStart = entry.Start;
        sourceText.SelectionEnd = entry.Start + entry.Length;
        sourceText.Focus();
        sourceStatus.Text = Ui.F("Source · {0}", entry.Title);
        if (entry.CitationId is null) return;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            await EnsureInstance(false, limit.Token);
            if (doc.IndexedOn != lastInstance) { sourceStatus.Text += Ui.T(" Réindexation requise."); return; }
            var verified = await connection.Json(HttpMethod.Post, $"v1/spaces/{space}/citations/verify",
                new { entry.CitationId, entry.Sha256, entry.Text }, limit.Token);
            if (!ReferenceEquals(citationList.SelectedItem, entry)) return;
            sourceStatus.Text += verified.GetProperty("status").GetString() == "exact_match"
                ? Ui.T(" Correspondance confirmée avec l’index. Véracité de la source à contrôler.")
                : Ui.T(" Correspondance non confirmée dans l’index.");
        }
        catch (Exception e) when (e is ServiceError or OperationCanceledException or ObjectDisposedException)
        {
            if (ReferenceEquals(citationList.SelectedItem, entry)) sourceStatus.Text += Ui.T(" Vérification dans l’index indisponible.");
        }
    }

    private string DocumentPath(SessionDocument doc) => $"v1/spaces/{space}/documents/{doc.Id}";

    private void ClearCitations()
    {
        citationItems.Clear();
        extractSource = null;
        sourceText.Text = "";
        sourceStatus.Text = Ui.T("Sélectionnez un résultat pour ouvrir le passage.");
    }

    private void MarkUnverified()
    {
        if (!indexVerified) return;
        indexVerified = false;
        UpdateDocumentList();
    }

    private Guid sourceListInstance;
    private void UpdateDocumentList()
    {
        var selection = (docItems.SelectedItem as DocumentItem)?.Document;
        if (indexVerified && sourceListInstance != lastInstance) ClearCitations();
        sourceListInstance = lastInstance;
        var target = EmbeddingTarget() with { ApiToken = null };
        updatingDocumentList = true;
        docItems.ItemsSource = documents.Select(doc => new DocumentItem(doc, doc.IndexedOn != lastInstance || !doc.IndexedOn.HasValue ||
            doc.IndexedTarget != target || doc.IndexedModel != localAi.EmbeddingModel
            ? Ui.T("à réindexer") : indexVerified ? Ui.T("indexé") : Ui.T("index non confirmé"))).ToArray();
        if (selection is not null) docItems.SelectedIndex = documents.IndexOf(selection);
        updatingDocumentList = false;
    }
}
