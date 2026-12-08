using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Odai;

namespace Studio;

internal sealed partial class StudioWindow
{
    private sealed record OllamaRoleChoices(string? Chat, string? Correction, bool UseConversation, string? Embedding)
    {
        internal bool HasChanges => Chat is not null || Correction is not null || UseConversation || Embedding is not null;
    }

    private sealed record OllamaChoice(string Label, string? Tag = null, OllamaCatalogModel? Download = null, bool UseConversation = false)
    {
        public override string ToString() => Label;
    }

    private async Task ShowOllamaSetup(LocalTarget target, LocalProbe initialProbe,
        Action<LocalProbe, OllamaRoleChoices> apply, Func<Task> findFolder, Control trigger)
    {
        if (active is not null || localAiWork is not null) return;
        using var session = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var address = LocalAiSettings.Validate(LocalAiSettings.Ollama, target.Endpoint);
        var empty = initialProbe.OllamaTagCount == 0;
        var title = empty ? "Assistant de première configuration" : "Configuration des modèles Ollama";
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10 };
        var dialog = Dialog(title, layout, 770, 745, scroll: false);
        var chat = Select("Modèle conversationnel");
        var correction = Select("Modèle de correction");
        var embedding = Select("Modèle de recherche documentaire");
        var chatDetails = Label("", appearance.ReadingSize);
        var correctionDetails = Label("", appearance.ReadingSize);
        var embeddingDetails = Label("", appearance.ReadingSize);
        var hardwareInfo = Label("Lecture du matériel…", appearance.ReadingSize);
        var inventoryInfo = Label("", 14, color: Muted);
        var state = Label("", 14, true);
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        var progress = Named(new ProgressBar { Height = 6, IsVisible = false }, "Progression du téléchargement");
        var proceed = Action("Appliquer les choix", true);
        var proceedText = ActionCaption(proceed, "Appliquer les choix");
        var cancel = Action("Arrêter");
        ActionCaption(cancel, "Arrêter");
        var close = Action("Fermer");
        ActionCaption(close, "Fermer");
        var locate = Action("Chercher un dossier de modèles");
        ActionCaption(locate, "Chercher un dossier de modèles");
        layout.Children.Add(Vertical(6, inventoryInfo, Wrap(locate)));
        var textRoles = Vertical(10, Panel(Vertical(7, Label("Conversation", 19, true), chat, chatDetails)),
            Panel(Vertical(7, Label("Correction", 19, true), correction, correctionDetails)));
        var searchRole = Vertical(10, Panel(Vertical(7, Label("Embeddings documentaires", 19, true), embedding, embeddingDetails)),
            Label("Estimations pour un modèle à la fois, avec un contexte de 4 096 tokens. La mémoire libre, le contexte et la prise en charge du GPU par Ollama influencent le chargement.", 14, color: Muted));
        var body = Vertical(12, Panel(Vertical(6, Label("Votre ordinateur", 19, true), hardwareInfo)),
            ResponsiveColumns(textRoles, searchRole, 640));
        Put(layout, new ScrollViewer { Content = body }, 1);
        Put(layout, Vertical(6, state, progress, Wrap(proceed, cancel, close)), 2);
        CancellationTokenSource? work = null;
        var available = initialProbe;
        PcHardware? hardware = null;
        var adjust = false;
        var readingHardware = true;
        var findAfterClose = false;
        var confirming = false;
        var contextSize = int.TryParse(context.Text, out var currentContext) ? currentContext : initial.Context;

        foreach (var box in new[] { chat, correction, embedding })
        {
            box.FontSize = appearance.ReadingSize;
            box.SelectionChanged += (_, _) => { if (!adjust) RefreshChoices(); };
        }

        dialog.Opened += async (_, _) =>
        {
            close.Focus();
            try
            {
                hardware = await Task.Run(() => PcHardware.Read(session.Token), session.Token);
                session.Token.ThrowIfCancellationRequested();
                var adapters = hardware.Adapters.Select(gpu => Ui.F("{0} · VRAM dédiée {1}", gpu.Name, Memory(gpu.Dedicated)))
                    .Distinct().ToArray();
                hardwareInfo.Text = Ui.F("RAM disponible {0} sur {1}", Memory(hardware.FreeRam), Memory(hardware.TotalRam)) + "\n" +
                    (adapters.Length > 0 ? string.Join("\n", adapters) : hardware.Gpu is { Length: > 0 } gpu
                        ? Ui.F("{0} · VRAM dédiée {1}", gpu, Ui.T("Non disponible"))
                        : Ui.T("GPU et VRAM dédiée non mesurés."));
                readingHardware = false;
                Populate(useDefaults: true);
            }
            catch (OperationCanceledException) when (session.IsCancellationRequested) { }
        };
        dialog.Closed += (_, _) => session.Cancel();
        dialog.Closing += (_, e) =>
        {
            if (work is null) return;
            e.Cancel = true;
            Stop();
        };
        close.Click += (_, _) => dialog.Close();
        locate.Click += (_, _) => { findAfterClose = true; dialog.Close(); };
        cancel.Click += (_, _) => Stop();
        proceed.Click += async (_, _) =>
        {
            if (readingHardware || work is not null || confirming || localAiWork is not null) return;
            var roles = SelectedRoles();
            var downloads = SelectedDownloads();
            if (!roles.HasChanges) return;
            if (downloads.Length > 0)
            {
                confirming = true;
                bool accepted;
                try { accepted = await ConfirmOllamaDownloads(dialog, downloads); }
                finally { confirming = false; }
                if (!accepted || session.IsCancellationRequested) return;
            }
            await InstallAndSelect(roles, downloads);
        };
        Populate(useDefaults: true);
        await dialog.ShowDialog(this);
        if (findAfterClose && !shuttingDown) await findFolder();
        if (!shuttingDown) trigger.Focus();

        OllamaRoleChoices SelectedRoles() => new((chat.SelectedItem as OllamaChoice)?.Tag,
            (correction.SelectedItem as OllamaChoice)?.Tag, (correction.SelectedItem as OllamaChoice)?.UseConversation == true,
            (embedding.SelectedItem as OllamaChoice)?.Tag);
        OllamaCatalogModel[] SelectedDownloads() => new[] { chat, correction, embedding }
            .Select(box => (box.SelectedItem as OllamaChoice)?.Download).OfType<OllamaCatalogModel>().DistinctBy(model => model.Tag).ToArray();

        void Populate(bool useDefaults = false)
        {
            adjust = true;
            Assign(chat, isEmbedding: false, useDefaults && localAi.ChatProvider == LocalAiSettings.Ollama ? localAi.ChatModel : null);
            Assign(correction, isEmbedding: false, useDefaults ? localAi.CorrectionModel : null, forCorrection: true);
            Assign(embedding, isEmbedding: true, useDefaults && localAi.EmbeddingProvider == LocalAiSettings.Ollama ? localAi.EmbeddingModel : null);
            adjust = false;
            inventoryInfo.Text = available.OllamaTagCount == 0
                ? Ui.T("Ollama est connecté. Son inventaire de modèles est vide.")
                : Ui.F("{0} modèle(s) local(aux) déclaré(s) par Ollama.", available.Models.Length);
            RefreshChoices();

            void Assign(ComboBox selector, bool isEmbedding, string? preferred, bool forCorrection = false)
            {
                var previous = selector.SelectedItem as OllamaChoice;
                var supported = isEmbedding ? "embedding" : "completion";
                var installed = available.Models.Where(m => Compatible(m, supported))
                    .OrderBy(m => m.Model.Name, StringComparer.Ordinal).ToArray();
                var offered = OllamaCatalogModel.Models.Where(m => m.Embedding == isEmbedding &&
                    !available.Models.Any(existing => existing.Model.Name == m.Tag)).ToArray();
                var recommended = offered.Where(model => model.FitsContext(contextSize) && model.Fit(hardware) > 0)
                    .OrderByDescending(model => model.Fit(hardware)).ThenByDescending(model => model.PackageGb).FirstOrDefault();
                var choices = new List<OllamaChoice> { new(Ui.T("Aucun changement")) };
                if (forCorrection) choices.Add(new(Ui.T("Utiliser le modèle de conversation"), UseConversation: true));
                choices.AddRange(installed.Select(model =>
                    new OllamaChoice(Ui.F("{0} · installé", model.Model.Name), model.Model.Name)));
                choices.AddRange(offered.Select(model => new OllamaChoice(
                    Ui.F(model == recommended ? "{0} · suggéré" : "{0} · à télécharger", model.Tag), model.Tag, model)));
                selector.ItemsSource = choices;
                var selected = previous is { Tag: not null } || previous is { UseConversation: true } || (previous is not null && !useDefaults)
                    ? choices.FirstOrDefault(choice => choice.Tag == previous.Tag && choice.UseConversation == previous.UseConversation)
                    : null;
                // Preserve installed preferences. An empty inventory can suggest a shared conversation/correction model.
                selector.SelectedItem = selected ??
                    choices.FirstOrDefault(choice => preferred is not null && choice.Tag == preferred && choice.Download is null) ??
                    (useDefaults && available.OllamaTagCount == 0
                        ? forCorrection ? choices[1] : choices.FirstOrDefault(choice => recommended is not null && choice.Download == recommended)
                        : useDefaults && !forCorrection ? choices.FirstOrDefault(choice => choice.Tag is not null && choice.Download is null)
                        : null) ?? choices[0];
            }
        }

        void RefreshChoices()
        {
            Describe(chat, chatDetails);
            Describe(correction, correctionDetails);
            Describe(embedding, embeddingDetails);
            var downloading = SelectedDownloads().Length > 0;
            var action = downloading ? "Télécharger et utiliser" : "Appliquer les choix";
            proceedText.Text = Ui.T(action);
            AutomationProperties.SetName(proceed, Ui.T(action));
            ToolTip.SetTip(proceed, Ui.T(action));
            proceed.IsEnabled = !readingHardware && work is null && SelectedRoles().HasChanges;
            cancel.IsVisible = progress.IsVisible = work is not null && downloading;
            cancel.IsEnabled = work is { IsCancellationRequested: false };
            foreach (var control in new Control[] { chat, correction, embedding }) control.IsEnabled = !readingHardware && work is null;
            locate.IsEnabled = work is null;
        }

        void Describe(ComboBox selector, TextBlock output)
        {
            output.Text = "";
            if (selector.SelectedItem is not OllamaChoice { Tag: { } tag } choice) return;
            if (choice.Download is { } candidate)
            {
                output.Text = Ui.F("Téléchargement ≈ {0:N2} Go", candidate.PackageGb) + " · " + Estimate(candidate);
                return;
            }
            var installed = available.Models.FirstOrDefault(m => m.Model.Name == tag);
            if (installed is null) return;
            output.Text = Ui.F("Taille installée {0:N2} Go · capacités déclarées : {1}",
                installed.Model.Size / 1e9, string.Join(", ", installed.Options.Capabilities.Select(CapabilityLabel)));
            var known = OllamaCatalogModel.Models.FirstOrDefault(model => model.Tag == tag &&
                Math.Abs(model.PackageGb - installed.Model.Size / 1e9) < 0.1);
            output.Text += "\n" + (known is null ? Ui.T("Besoins mémoire non estimés pour ce modèle.") : Estimate(known));
        }

        string Estimate(OllamaCatalogModel candidate) =>
            Ui.F("RAM ≈ {0:N1} Gio · VRAM ≈ {1:N1} Gio", candidate.RamGib, candidate.VramGib) + "\n" +
            Ui.T(!candidate.FitsContext(contextSize) ? "Le contexte choisi dépasse la base de cette estimation." : candidate.Fit(hardware) switch
            {
                2 => "La capacité vidéo mesurée couvre l’estimation. Accélération à vérifier avec Ollama.",
                1 => "La RAM disponible couvre l’estimation pour un chargement sur processeur.",
                0 => "La mémoire disponible mesurée est inférieure à l’estimation.",
                _ => "Mémoire disponible inconnue. Adéquation à vérifier."
            });

        async Task InstallAndSelect(OllamaRoleChoices requested, OllamaCatalogModel[] downloads)
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
            work = localAiWork = request;
            var completed = 0;
            string? problem = null;
            RefreshChoices();
            SetBusy(true);
            progress.IsIndeterminate = true;
            try
            {
                foreach (var candidate in downloads)
                {
                    var step = completed + 1;
                    var prefix = Ui.F("{0}/{1} · {2}", step, downloads.Length, candidate.Tag);
                    state.Text = processingStatus.Text = prefix + " · " + Ui.T("Préparation du téléchargement");
                    var clock = Stopwatch.StartNew();
                    await OllamaSetupApi.Pull(address, candidate, frame =>
                    {
                        if (clock.ElapsedMilliseconds < 120) return;
                        clock.Restart();
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (!ReferenceEquals(work, request) || request.IsCancellationRequested || completed != step - 1) return;
                            progress.IsIndeterminate = frame is not { Completed: long, Total: > 0 };
                            if (!progress.IsIndeterminate) progress.Value = frame.Completed!.Value * 100d / frame.Total!.Value;
                            state.Text = processingStatus.Text = prefix + " · " + DownloadState(frame);
                        });
                    }, request.Token);
                    completed++;
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            { problem = Ui.T("Téléchargement interrompu. Les modèles déjà installés sont conservés."); }
            catch (Exception e) when (e is OperationCanceledException or ServiceError or HttpRequestException or
                JsonException or IOException or InvalidOperationException)
            { problem = PullError(e); }
            finally
            {
                try
                {
                    if (!session.IsCancellationRequested)
                    {
                        // Reread capabilities after a success, error or cancellation, including partial installations.
                        await EnsureInstance(false, session.Token);
                        available = await ProbeLocal(target, session.Token);
                        if (available.Models.Length == 0)
                            available = available with { OllamaTagCount = await OllamaSetupApi.InventoryCount(address, session.Token) };
                        var verified = request.IsCancellationRequested ? new OllamaRoleChoices(null, null, false, null) : new OllamaRoleChoices(
                            Verified(requested.Chat, "completion"), Verified(requested.Correction, "completion"),
                            requested.UseConversation && problem is null, Verified(requested.Embedding, "embedding"));
                        apply(available, verified);
                        if (problem is null && requested != verified)
                            problem = Ui.T("Certaines capacités n’ont pas pu être confirmées. Les rôles concernés ont été conservés.");
                        Populate();
                    }
                }
                catch (Exception e) when (e is ServiceError or HttpRequestException or OperationCanceledException or
                    InvalidOperationException or JsonException or IOException or UnauthorizedAccessException)
                {
                    problem = string.Join(" ", new[] { problem, Ui.T("Inventaire ou choix non actualisés. Revérifiez Ollama.") }
                        .Where(text => !string.IsNullOrEmpty(text)));
                }
                finally
                {
                    work = localAiWork = null;
                    processingStatus.Text = "";
                    SetBusy(false);
                    state.Text = problem ?? Ui.T(downloads.Length > 0 ? "Installation terminée. Les modèles compatibles sont sélectionnés."
                        : "Les choix compatibles sont enregistrés.");
                    operationStatus.Text = state.Text;
                    RefreshChoices();
                }
            }

            string? Verified(string? name, string capability) => available.Models.Any(model =>
                model.Model.Name == name && Compatible(model, capability)) ? name : null;
        }

        void Stop()
        {
            if (work is not { IsCancellationRequested: false } request) return;
            state.Text = processingStatus.Text = Ui.T("Annulation en cours");
            cancel.IsEnabled = false;
            request.Cancel();
        }

        static string Memory(ulong? bytes) => OllamaCatalogModel.Gib(bytes) is double size ? Ui.F("{0:N1} Gio", size) : Ui.T("Non disponible");
    }

    private static bool Compatible(LocalModel model, string capability) =>
        model.LocalVerified && model.Options.CapabilitiesKnown && model.Options.Capabilities.Contains(capability);

    private static string CapabilityLabel(string capability) => Ui.T(capability switch
    {
        "completion" => "Conversation et correction", "embedding" => "Embeddings documentaires",
        "thinking" => "Réflexion du modèle", "tools" => "Appel d’outils", "vision" => "Vision", _ => capability
    });

    private static string DownloadState(OllamaPullProgress frame)
    {
        if (frame is { Completed: long done, Total: > 0 and long total })
            return Ui.F("Bloc en cours · {0:N1} / {1:N1} Mo", done / 1e6, total / 1e6);
        return Ui.T(frame.Status switch
        {
            "pulling manifest" => "Lecture du manifeste",
            "verifying sha256 digest" => "Vérification des fichiers",
            "writing manifest" => "Enregistrement du modèle",
            _ => "Téléchargement en cours"
        });
    }

    private static string PullError(Exception error) => error switch
    {
        ServiceError { Message: "pull_http", Status: var status } => Ui.F("Ollama a refusé le téléchargement (HTTP {0}).", status),
        ServiceError { Message: "pull_disk" } => Ui.T("Ollama signale un espace disque insuffisant."),
        ServiceError { Message: "pull_provider" } => Ui.T("Ollama a interrompu le téléchargement. Vérifiez le réseau et le journal Ollama."),
        ServiceError { Message: "pull_timeout" } or OperationCanceledException => Ui.T("Ollama ne transmet plus de progression."),
        _ => Ui.T("Le flux de téléchargement a été interrompu. Revérifiez Ollama avant de réessayer.")
    };

    private async Task<bool> ConfirmOllamaDownloads(Window owner, OllamaCatalogModel[] models)
    {
        var submit = Action("Confirmer le téléchargement", true);
        ActionCaption(submit, "Confirmer le téléchargement");
        var back = Action("Revenir aux choix");
        ActionCaption(back, "Revenir aux choix");
        var title = "Confirmer le téléchargement";
        var dialog = Dialog(title, Vertical(10, Label(title, 23, true),
            Label(string.Join("\n", models.Select(model => Ui.F("{0} · environ {1:N2} Go", model.Tag, model.PackageGb))), appearance.ReadingSize),
            Label(Ui.F("Volume total publié ≈ {0:N2} Go. Ollama téléchargera ces modèles et Studio appliquera les choix vérifiés.", models.Sum(model => model.PackageGb))),
            Wrap(submit, back)), 585, 415);
        dialog.Opened += (_, _) => back.Focus();
        submit.Click += (_, _) => dialog.Close(true);
        back.Click += (_, _) => dialog.Close(false);
        return await dialog.ShowDialog<bool>(owner);
    }
}
