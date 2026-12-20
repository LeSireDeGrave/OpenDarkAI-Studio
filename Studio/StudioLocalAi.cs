using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Odai;

namespace Studio;

internal sealed partial class StudioWindow
{
    private static readonly JsonSerializerOptions LocalWire = new(JsonSerializerDefaults.Web);
    private LocalAiSettings localAi = LocalAiSettings.Load();
    private string? lmToken;
    private CancellationTokenSource? localAiWork;
    private static readonly string[] ProviderNames = ["Ollama", "LM Studio"];

    private LocalTarget ChatTarget() => localAi.Target(localAi.ChatProvider, lmToken);
    private LocalTarget EmbeddingTarget() => localAi.Target(localAi.EmbeddingProvider, lmToken);
    private static string ProviderName(string? id) => id == LocalAiSettings.LmStudio ? "LM Studio" : "Ollama";
    private static string ProviderId(int index) => index == 1 ? LocalAiSettings.LmStudio : LocalAiSettings.Ollama;
    private static bool UseLegacyOllama(LocalTarget target) => target.Provider == LocalAiSettings.Ollama &&
        target.Endpoint == LocalAddress.Ollama;

    private async Task<LocalProbe> ProbeLocal(LocalTarget target, CancellationToken token, bool inventory = true)
    {
        var result = await connection.Json(HttpMethod.Post, "v1/local-ai/probe", target with { Inventory = inventory }, token);
        return result.Deserialize<LocalProbe>(LocalWire) ?? throw new JsonException();
    }

    private static string LocalApiState(string code) => Ui.T(code switch
    {
        "provider_refused" => "Connexion refusée · serveur arrêté ou port incorrect.",
        "provider_unavailable" => "Serveur injoignable.",
        "provider_authentication" => "Authentification du fournisseur requise ou jeton refusé.",
        "unexpected_provider" or "provider_protocol" => "Service inattendu ou réponse API invalide.",
        "trial_timeout" => "Délai de l’essai dépassé.",
        "timeout" => "Délai de vérification dépassé.",
        "queue_full" => "Core est occupé (HTTP 429). Réessayez manuellement plus tard.",
        "invalid_local_address" => "Adresse locale invalide. Utilisez HTTP sur 127.0.0.1, localhost ou [::1].",
        "invalid_executable" => "Chemin d’exécutable invalide.",
        "provider_start_failed" => "Le programme n’a pas pu démarrer.",
        "lm_cli_unverified" or "lm_enable_server" => "Dans LM Studio, ouvrez Developer et choisissez Start server, puis revérifiez.",
        "start_busy" => "Un autre Studio démarre déjà un fournisseur. Revérifiez après quelques instants.",
        "ollama_running_for_folder" => "Ollama est déjà ouvert. Quittez-le depuis sa zone de notification, puis relancez-le avec le dossier choisi.",
        "ollama_folder_missing" => "Le dossier choisi ne contient plus d’inventaire Ollama exploitable.",
        "cancelled" => "Traitement arrêté.",
        _ => new ServiceError(code).UserMessage
    });

    private async Task<LocalProbe> StartLocal(LocalTarget target, string? path, Action starting, CancellationToken token,
        string? modelsDirectory = null, bool requireNewServer = false)
    {
        try { return await CheckExisting(); }
        catch (ServiceError e) when (e.Message == "provider_refused") { }
        if (path is null) throw new ServiceError("invalid_executable");
        var lease = LocalPrograms.TryStartLease() ?? throw new ServiceError("start_busy");
        var launched = false;
        try
        {
            try { return await CheckExisting(); }
            catch (ServiceError e) when (e.Message == "provider_refused") { }
            if (modelsDirectory is not null && await Task.Run(() => OllamaModelFolder.Inspect(modelsDirectory, token), token) is null)
                throw new ServiceError("ollama_folder_missing");
            starting();
            await LocalPrograms.Start(target.Provider!, path, LocalAiSettings.Validate(target.Provider!, target.Endpoint), token, modelsDirectory);
            launched = true;
            using var until = CancellationTokenSource.CreateLinkedTokenSource(token);
            until.CancelAfter(TimeSpan.FromSeconds(16));
            try
            {
                while (true)
                {
                    await Task.Delay(320, until.Token);
                    try { return await ProbeLocal(target, until.Token); }
                    catch (ServiceError e) when (e.Message == "provider_refused") { }
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new ServiceError("timeout"); }
        }
        finally
        {
            // A cancelled wait can leave a newly started server binding its socket.
            if (launched && token.IsCancellationRequested) _ = ReleaseLease(lease);
            else lease.Dispose();
        }

        async Task<LocalProbe> CheckExisting()
        {
            var probe = await ProbeLocal(target, token);
            return requireNewServer ? throw new ServiceError("ollama_running_for_folder") : probe;
        }
    }

    private static async Task ReleaseLease(FileStream lease)
    {
        using (lease) await Task.Delay(TimeSpan.FromSeconds(16)).ConfigureAwait(false);
    }

    private async Task AutoStartOllama()
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(26));
        try
        {
            var target = ChatTarget();
            await EnsureInstance(true, limit.Token);
            var install = await Task.Run(() => LocalPrograms.Detect(LocalAiSettings.Ollama, localAi.OllamaPath), limit.Token);
            await StartLocal(target, install.Path, () => ollamaStatus.Text = Ui.T("Démarrage en cours…"), limit.Token,
                localAi.OllamaModelsDirectory);
        }
        catch (ServiceError e) { operationStatus.Text = LocalApiState(e.Message); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or
            JsonException or System.ComponentModel.Win32Exception or ApiFault)
        { operationStatus.Text = LocalApiState("provider_start_failed"); }
    }

    private void SaveLocalAi(LocalAiSettings updated, string? token)
    {
        updated.Save();
        var oldChat = ChatTarget();
        var oldEmbeddings = EmbeddingTarget() with { ApiToken = null };
        var oldEmbeddingModel = localAi.EmbeddingModel;
        localAi = updated;
        lmToken = token;
        if (oldChat != ChatTarget() || !Equals(models.SelectedItem, updated.ChatModel))
        {
            capabilities.Clear();
            verifiedModels.Clear();
            lastModel = updated.ChatModel;
            models.ItemsSource = null;
            ShowModelNote();
        }
        if (oldEmbeddings != (EmbeddingTarget() with { ApiToken = null }) || oldEmbeddingModel != updated.EmbeddingModel)
        {
            ClearCitations();
            UpdateDocumentList();
            if (documents.Count > 0) documentStatus.Text = Ui.T("Le modèle de recherche a changé. Réindexez les documents de session.");
        }
    }

    private Control LocalAiPage()
    {
        var draft = localAi with { ChatModel = models.SelectedItem as string ?? localAi.ChatModel ??
            (localAi.ChatProvider == LocalAiSettings.Ollama ? initial.Model : null) };
        var chatProvider = Select("Fournisseur de conversation", ProviderNames);
        var embeddingProvider = Select("Fournisseur de recherche documentaire", ProviderNames);
        var inspected = Select("Service à vérifier", ProviderNames);
        chatProvider.SelectedIndex = draft.ChatProvider == LocalAiSettings.LmStudio ? 1 : 0;
        embeddingProvider.SelectedIndex = draft.EmbeddingProvider == LocalAiSettings.LmStudio ? 1 : 0;
        inspected.SelectedIndex = chatProvider.SelectedIndex;
        var chatModel = Select("Modèle conversationnel");
        var correctionModel = Select("Modèle de correction");
        var embeddingModel = Select("Modèle de recherche documentaire");
        var ollamaAddress = Field("Adresse Ollama", "127.0.0.1:11434");
        var lmAddress = Field("Adresse LM Studio", "127.0.0.1:1234/v1");
        ollamaAddress.Text = draft.OllamaAddress;
        lmAddress.Text = draft.LmAddress;
        var secret = Field("Jeton LM Studio (session)", "");
        secret.PasswordChar = '●';
        secret.MaxLength = 1024;
        secret.Text = lmToken;
        var auto = new CheckBox { Content = Ui.T("Démarrer Ollama au lancement de Studio"), IsChecked = draft.AutoStart };
        var prompt = Field("Texte fictif du test", "");
        prompt.MaxLength = 240;
        prompt.Text = Ui.T("Réponds uniquement : test local réussi.");
        var output = Label("", appearance.ReadingSize);
        var installation = Label("", appearance.ReadingSize);
        var api = Label("", appearance.ReadingSize);
        var inventory = Label("", appearance.ReadingSize);
        var exe = Label("", appearance.ReadingSize);
        var detail = Label("", appearance.ReadingSize);
        var state = Label("", appearance.ReadingSize);
        foreach (var item in new[] { state, api, installation, inventory, output })
            AutomationProperties.SetLiveSetting(item, AutomationLiveSetting.Polite);
        readingControls.AddRange([chatProvider, embeddingProvider, inspected, chatModel, correctionModel, embeddingModel,
            ollamaAddress, lmAddress, secret, prompt, auto]);
        readingLabels.AddRange([output, installation, api, inventory, exe, detail, state]);

        var discover = Action("Revérifier");
        var choose = Action("Choisir l’exécutable");
        var start = Action("Démarrer le fournisseur");
        var website = Action("Ouvrir le site officiel");
        var test = Action("Tester la connexion");
        var reply = Action("Tester une réponse");
        var save = Action("Enregistrer", true);
        var setup = Action("Configurer les modèles Ollama", true);
        var findFolder = Action("Chercher un dossier de modèles");
        var startFolder = Action("Démarrer Ollama avec ce dossier");
        var setupHint = Label("", 14, color: Muted);
        var folderInfo = Label("", 14, color: Muted);
        var useConversation = new OllamaChoice(Ui.T("Utiliser le modèle de conversation"), UseConversation: true);
        foreach (var (button, caption) in new[] { (discover, "Revérifier"), (choose, "Choisir l’exécutable"),
                     (start, "Démarrer le fournisseur"), (website, "Ouvrir le site officiel"),
                     (test, "Tester la connexion"), (reply, "Tester une réponse"), (save, "Enregistrer"),
                     (setup, "Configurer les modèles Ollama"), (findFolder, "Chercher un dossier de modèles"),
                     (startFolder, "Démarrer Ollama avec ce dossier") })
            ActionCaption(button, caption);
        start.IsEnabled = reply.IsEnabled = false;
        var details = new Expander
        {
            Header = Ui.T("Détails techniques"), Content = Vertical(8,
                Label("Adresse Ollama", appearance.ReadingSize), ollamaAddress,
                Label("Adresse LM Studio", appearance.ReadingSize), lmAddress, exe, detail)
        };
        var authFields = Vertical(5, Label("Jeton LM Studio (session)", appearance.ReadingSize), secret);
        var testInput = new Expander
        {
            Header = Ui.T("Essai de réponse"), Content = Vertical(8,
                Label("Texte fictif du test"), prompt, Wrap(reply), output)
        };
        var chatAdvice = PcAdviceButton(this, () => PcSettings(Target(ProviderId(chatProvider.SelectedIndex)),
            chatModel.SelectedItem as string, false), chatModel);
        var embeddingAdvice = PcAdviceButton(this, () => PcSettings(Target(ProviderId(embeddingProvider.SelectedIndex)),
            embeddingModel.SelectedItem as string, true), embeddingModel);
        foreach (var selector in new[] { chatModel, embeddingModel }) { selector.MinWidth = 140; selector.MaxWidth = 300; }
        var setupControls = Vertical(8, setupHint, Wrap(setup, findFolder, startFolder), folderInfo);
        var service = Panel(Vertical(9, Label("Service à vérifier", 19, true), inspected,
            ServiceState(installation), ServiceState(api), ServiceState(inventory), Wrap(start, discover, test), setupControls,
            new Expander { Header = Label("Installation et connexion"), Content = Vertical(7,
                authFields, Wrap(choose, website), details) }));
        var roles = Vertical(10,
            Panel(Vertical(8, Label("Conversation", 19, true), Label("Fournisseur de conversation"), chatProvider,
                Label("Modèle conversationnel"), Wrap(chatModel, chatAdvice), testInput)),
            Panel(Vertical(8, Label("Correction", 19, true), Label("Modèle de correction"), correctionModel,
                Label("Le réglage dédié utilise Ollama. En mode partagé, Corriger utilise le modèle de conversation.", 14, color: Muted))),
            Panel(Vertical(8, Label("Recherche documentaire", 19, true),
                Label("Fournisseur de recherche documentaire"), embeddingProvider,
                Label("Modèle de recherche documentaire"), Wrap(embeddingModel, embeddingAdvice))),
            auto, Wrap(save), state);
        var body = Vertical(12, Heading("IA locale"), ResponsiveColumns(service, roles, 760));
        var layout = new ScrollViewer { Content = body };

        var installations = new Dictionary<string, LocalInstallation>();
        var results = new Dictionary<string, (LocalTarget Target, LocalProbe? Probe, string? Error)>();
        var chatChoices = new Dictionary<string, string?>();
        var embeddingChoices = new Dictionary<string, string?>();
        chatChoices[draft.ChatProvider] = draft.ChatModel;
        embeddingChoices[draft.EmbeddingProvider] = draft.EmbeddingModel;
        var correctionChoice = draft.CorrectionModel;
        OllamaModelFolder? selectedFolder = null;
        var updating = false;

        string InspectId() => ProviderId(inspected.SelectedIndex);
        string? AddressText(string provider) => (provider == LocalAiSettings.LmStudio ? lmAddress : ollamaAddress).Text?.Trim();
        LocalTarget Target(string provider) => new(provider,
            LocalAiSettings.Validate(provider, AddressText(provider)).AbsoluteUri,
            provider == LocalAiSettings.LmStudio ? secret.Text?.Trim() : null);
        bool ValidAdviceTarget(string provider)
        {
            try { _ = Target(provider); return true; }
            catch (ApiFault) { return false; }
        }
        bool IsCurrent(string provider, LocalTarget target)
        {
            try { return Target(provider) == target; }
            catch (ApiFault) { return false; }
        }
        LocalProbe? CurrentProbe(string provider) =>
            results.TryGetValue(provider, out var item) && IsCurrent(provider, item.Target) ? item.Probe : null;

        void SetModels(ComboBox selector, string provider, string use, Dictionary<string, string?> choices)
        {
            choices.TryGetValue(provider, out var preferred);
            var probe = CurrentProbe(provider);
            var names = probe?.Models.Where(m => Compatible(m, use))
                .Select(m => m.Model.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            names ??= preferred is null ? [] : [preferred];
            var fallback = use == "embedding" ? "qwen3-embedding:0.6b" : "qwen3.5:9b";
            selector.ItemsSource = names;
            selector.SelectedItem = names.Contains(preferred) ? preferred :
                provider == LocalAiSettings.Ollama && names.Contains(fallback) ? fallback : names.FirstOrDefault();
        }

        void ShowState()
        {
            var provider = InspectId();
            var lm = provider == LocalAiSettings.LmStudio;
            var found = installations.GetValueOrDefault(provider);
            var probe = CurrentProbe(provider);
            var error = results.TryGetValue(provider, out var result) && IsCurrent(provider, result.Target) ? result.Error : null;
            installation.Text = Ui.T(found is null ? "Installation · à vérifier" :
                found.InvalidSavedPath ? (found.Path is null ? "Installation · chemin invalide" : "Installation · chemin invalide, programme retrouvé") :
                found.Path is null ? "Installation · introuvable" : "Installation · localisée");
            api.Text = Ui.F("API · {0}", probe?.Version == "v1/models" ? Ui.T("compatible OpenAI, LM Studio non confirmé") :
                probe is not null ? Ui.T("prête") :
                error is null ? Ui.T("à vérifier") : LocalApiState(error));
            if (lm && probe is null && found?.ApplicationOpen == true)
                api.Text += "\n" + Ui.T("LM Studio est ouvert. Activez le serveur depuis Developer → Start server.");
            else if (lm && error == "provider_refused")
                api.Text += "\n" + LocalApiState("lm_enable_server");
            inventory.Text = probe is null ? Ui.T("Modèles · inventaire indisponible") :
                probe.Models.Length == 0 ? Ui.T(lm || probe.OllamaTagCount == 0 ? "Modèles · aucun modèle" :
                    probe.OllamaTagCount > 0 ? "Modèles présents, compatibilité locale non confirmée." :
                    "Modèles · inventaire indisponible") : Ui.F("Modèles · {0} détecté(s)", probe.Models.Length);
            if (probe?.Models.Any(m => !m.LocalVerified || !m.Options.CapabilitiesKnown) == true)
                inventory.Text += "\n" + Ui.T("Origine locale ou capacités inconnues pour certains modèles.");
            exe.Text = found?.Path is { } path ? Ui.F("Exécutable · {0}", path) : "";
            detail.Text = probe is null ? "" : Ui.F("Version ou API · {0}", probe.Version) + "\n" +
                string.Join("\n", probe.Models.Select(m => m.Model.Name + " · " +
                    (!m.Options.CapabilitiesKnown || !m.LocalVerified ? Ui.T("capacité inconnue") :
                     string.Join(", ", m.Options.Capabilities.Select(CapabilityLabel)))));
            if (lm && probe is not null)
                detail.Text += "\n" + Ui.T("Choisissez des modèles locaux dans LM Studio et gardez LM Link désactivé pour une exécution sur ce poste.");
            if (lm && probe?.Models.Any(m => m.Options.Capabilities.Contains("embedding")) == true)
                detail.Text += "\n" + Ui.T("LM Studio ne fournit pas d’empreinte des poids. Core vérifie un vecteur témoin.");
            authFields.IsVisible = lm;
            start.IsVisible = error == "provider_refused";
            start.IsEnabled = localAiWork is null && start.IsVisible && found?.Path is not null &&
                (!lm || LocalPrograms.IsCli(found.Path));
            var ollama = CurrentProbe(LocalAiSettings.Ollama);
            setupControls.IsVisible = !lm || ollama?.OllamaTagCount == 0;
            setup.IsVisible = setupControls.IsVisible && ollama is not null;
            setup.IsEnabled = localAiWork is null && setup.IsVisible;
            setupHint.Text = ollama?.OllamaTagCount == 0
                ? Ui.T("Inventaire vide. Lancez l’assistant de première configuration ou recherchez vos modèles dans un autre dossier.")
                : !lm && error == "provider_refused" ? Ui.T("Démarrez Ollama pour lire l’inventaire de modèles.") : "";
            startFolder.IsVisible = !lm && selectedFolder is not null;
            startFolder.IsEnabled = localAiWork is null && startFolder.IsVisible && start.IsEnabled;
            folderInfo.Text = selectedFolder is { } folder
                ? Ui.F(folder.CountLimited ? "{0} · au moins {1} manifestes trouvés" : "{0} · {1} manifeste(s) trouvé(s)", folder.Path, folder.Manifests) +
                    (probe is not null ? "\n" + LocalApiState("ollama_running_for_folder") : "")
                : draft.OllamaModelsDirectory is { } configured ? Ui.F("Dossier choisi pour le démarrage de Studio : {0}", configured) : "";
            chatAdvice.IsEnabled = localAiWork is null && ValidAdviceTarget(ProviderId(chatProvider.SelectedIndex));
            embeddingAdvice.IsEnabled = localAiWork is null && ValidAdviceTarget(ProviderId(embeddingProvider.SelectedIndex));
            var p = CurrentProbe(ProviderId(chatProvider.SelectedIndex));
            reply.IsEnabled = localAiWork is null && p?.Models.Any(m =>
                m.Model.Name == chatModel.SelectedItem as string && Compatible(m, "completion")) == true;
        }

        void Update()
        {
            updating = true;
            SetModels(chatModel, ProviderId(chatProvider.SelectedIndex), "completion", chatChoices);
            SetModels(embeddingModel, ProviderId(embeddingProvider.SelectedIndex), "embedding", embeddingChoices);
            var corrections = CurrentProbe(LocalAiSettings.Ollama)?.Models.Where(model => Compatible(model, "completion"))
                .OrderBy(model => model.Model.Name, StringComparer.Ordinal)
                .Select(model => new OllamaChoice(model.Model.Name, model.Model.Name)).ToList() ?? [];
            corrections.Insert(0, useConversation);
            correctionModel.ItemsSource = corrections;
            correctionModel.SelectedItem = correctionChoice is null ? useConversation : corrections.FirstOrDefault(choice => choice.Tag == correctionChoice);
            correctionModel.PlaceholderText = Ui.T("Modèle de correction enregistré indisponible");
            updating = false;
            ShowState();
        }

        async Task Work(Func<CancellationToken, Task> action, int seconds = 28)
        {
            if (shuttingDown || active is not null || localAiWork is not null) return;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, deadline.Token);
            localAiWork = request;
            foreach (var control in new Control[] { discover, choose, start, test, reply, save, inspected, chatProvider,
                         embeddingProvider, chatModel, correctionModel, embeddingModel, ollamaAddress, lmAddress, secret, prompt,
                         chatAdvice, embeddingAdvice, setup, findFolder, startFolder })
                control.IsEnabled = false;
            processingStatus.Text = Ui.T("Préparation");
            SetBusy(true);
            state.Text = "";
            try
            {
                await action(request.Token);
                state.Text = Ui.T("Vérification terminée.");
            }
            catch (OperationCanceledException) { state.Text = LocalApiState(deadline.IsCancellationRequested ? "timeout" : "cancelled"); }
            catch (ServiceError e) { state.Text = LocalApiState(e.Message); }
            catch (ApiFault e) { state.Text = LocalApiState(e.Code); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or
                System.ComponentModel.Win32Exception)
            { state.Text = LocalApiState("provider_start_failed"); }
            finally
            {
                localAiWork = null;
                processingStatus.Text = "";
                SetBusy(false);
                foreach (var control in new Control[] { discover, choose, test, save, inspected, chatProvider,
                             embeddingProvider, chatModel, correctionModel, embeddingModel, ollamaAddress, lmAddress, secret, prompt,
                             chatAdvice, embeddingAdvice, findFolder })
                    control.IsEnabled = true;
                operationStatus.Text = state.Text;
                Update();
            }
        }

        async Task Detect(string provider, bool find, CancellationToken token)
        {
            if (find)
                installations[provider] = await Task.Run(() => LocalPrograms.Detect(provider, draft.Executable(provider)), token);
            var target = Target(provider);
            results.Remove(provider);
            try { results[provider] = (target, await WithTagCount(target, await ProbeLocal(target, token), token), null); }
            catch (ServiceError e) { results[provider] = (target, null, e.Message); }
        }

        async Task RefreshPage(bool find, bool all = false) => await Work(async token =>
        {
            await EnsureInstance(true, token);
            var provider = InspectId();
            await Detect(provider, find, token);
            if (all) await Detect(ProviderId(inspected.SelectedIndex == 0 ? 1 : 0), find, token);
        });

        static async Task<LocalProbe> WithTagCount(LocalTarget target, LocalProbe probe, CancellationToken token)
        {
            if (target.Provider != LocalAiSettings.Ollama || probe.Models.Length != 0) return probe;
            try
            {
                var address = LocalAiSettings.Validate(LocalAiSettings.Ollama, target.Endpoint);
                return probe with { OllamaTagCount = await OllamaSetupApi.InventoryCount(address, token) };
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException ||
                e is OperationCanceledException && !token.IsCancellationRequested)
            { return probe; }
        }

        chatProvider.SelectionChanged += (_, _) => { if (!updating) { inspected.SelectedIndex = chatProvider.SelectedIndex; Update(); } };
        embeddingProvider.SelectionChanged += (_, _) => { if (!updating) { inspected.SelectedIndex = embeddingProvider.SelectedIndex; Update(); } };
        inspected.SelectionChanged += (_, _) => ShowState();
        ollamaAddress.TextChanged += (_, _) => Update();
        lmAddress.TextChanged += (_, _) => Update();
        secret.TextChanged += (_, _) => Update();
        chatModel.SelectionChanged += (_, _) =>
        {
            if (updating) return;
            chatChoices[ProviderId(chatProvider.SelectedIndex)] = chatModel.SelectedItem as string;
            ShowState();
        };
        embeddingModel.SelectionChanged += (_, _) =>
        {
            if (!updating) embeddingChoices[ProviderId(embeddingProvider.SelectedIndex)] = embeddingModel.SelectedItem as string;
        };
        correctionModel.SelectionChanged += (_, _) =>
        {
            if (!updating && correctionModel.SelectedItem is OllamaChoice choice) correctionChoice = choice.Tag;
        };
        discover.Click += async (_, _) => await RefreshPage(true);
        test.Click += async (_, _) => await RefreshPage(false);
        choose.Click += async (_, _) =>
        {
            var provider = InspectId();
            await Work(async token =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = Ui.T("Choisir l’exécutable"), AllowMultiple = false,
                    FileTypeFilter = OperatingSystem.IsWindows()
                        ? [new FilePickerFileType(Ui.T("Exécutables")) { Patterns = ["*.exe"] }] : null
                });
                if (files.Count == 0) return;
                var path = files[0].TryGetLocalPath();
                if (path is null || !LocalPrograms.Valid(provider, path)) throw new ServiceError("invalid_executable");
                draft = provider == LocalAiSettings.Ollama ? draft with { OllamaPath = path } : draft with { LmPath = path };
                await EnsureInstance(true, token);
                await Detect(provider, true, token);
            });
        };
        website.Click += (_, _) =>
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(InspectId() == LocalAiSettings.Ollama
                    ? "https://ollama.com/download/windows" : "https://lmstudio.ai/download") { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception) { state.Text = Ui.T("Impossible d’ouvrir le site officiel."); }
        };
        start.Click += async (_, _) => await StartProvider();
        startFolder.Click += async (_, _) => await StartProvider(selectedFolder);
        findFolder.Click += async (_, _) => await FindFolder();
        setup.Click += async (_, _) =>
        {
            try
            {
                var target = Target(LocalAiSettings.Ollama);
                var probe = CurrentProbe(LocalAiSettings.Ollama);
                if (probe is null) return;
                await ShowOllamaSetup(target, probe, ApplySetup, FindFolder, setup);
                await Refresh(false);

                void ApplySetup(LocalProbe inventory, OllamaRoleChoices choices)
                {
                    results[LocalAiSettings.Ollama] = (target, inventory, null);
                    if (choices.HasChanges)
                    {
                        var updated = localAi with
                        {
                            OllamaAddress = target.Endpoint!,
                            ChatProvider = choices.Chat is null ? localAi.ChatProvider : LocalAiSettings.Ollama,
                            ChatModel = choices.Chat ?? (localAi.ChatProvider == LocalAiSettings.Ollama ? models.SelectedItem as string : null) ?? localAi.ChatModel,
                            CorrectionModel = choices.UseConversation ? null : choices.Correction ?? localAi.CorrectionModel,
                            EmbeddingProvider = choices.Embedding is null ? localAi.EmbeddingProvider : LocalAiSettings.Ollama,
                            EmbeddingModel = choices.Embedding ?? localAi.EmbeddingModel
                        };
                        SaveLocalAi(updated, lmToken);
                        updating = true;
                        if (choices.Chat is not null)
                        {
                            chatChoices[LocalAiSettings.Ollama] = choices.Chat;
                            chatProvider.SelectedIndex = 0;
                        }
                        if (choices.Embedding is not null)
                        {
                            embeddingChoices[LocalAiSettings.Ollama] = choices.Embedding;
                            embeddingProvider.SelectedIndex = 0;
                        }
                        if (choices.Correction is not null || choices.UseConversation) correctionChoice = updated.CorrectionModel;
                        updating = false;
                    }
                    Update();
                }
            }
            catch (ApiFault e) { state.Text = LocalApiState(e.Code); }
        };

        async Task FindFolder()
        {
            if (active is not null || localAiWork is not null || shuttingDown) return;
            try
            {
                var suggestedPath = selectedFolder?.Path ?? draft.OllamaModelsDirectory ??
                    Environment.GetEnvironmentVariable("OLLAMA_MODELS") ??
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama");
                var suggested = Path.IsPathFullyQualified(suggestedPath) &&
                    (!OperatingSystem.IsWindows() || !suggestedPath.StartsWith(@"\\", StringComparison.Ordinal))
                    ? await StorageProvider.TryGetFolderFromPathAsync(suggestedPath) : null;
                var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = Ui.T("Chercher un dossier de modèles"), AllowMultiple = false, SuggestedStartLocation = suggested
                });
                if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
                selectedFolder = await Task.Run(() => OllamaModelFolder.Inspect(path, lifetime.Token), lifetime.Token);
                state.Text = Ui.T(selectedFolder is null ? "Aucun inventaire Ollama exploitable dans ce dossier."
                    : "Dossier de modèles repéré. Les fichiers restent à leur emplacement.");
                ShowState();
            }
            catch (OperationCanceledException) when (shuttingDown) { }
            catch (Exception e) when (LocalSession.StorageError(e) || e is ArgumentException or NotSupportedException)
            { state.Text = Ui.T("Impossible de lire ce dossier de modèles."); }
        }

        async Task StartProvider(OllamaModelFolder? folder = null) => await Work(async token =>
        {
            var provider = InspectId();
            var target = Target(provider);
            await EnsureInstance(true, token);
            try
            {
                var executable = installations.GetValueOrDefault(provider)?.Path;
                var modelsDirectory = provider == LocalAiSettings.Ollama ? folder?.Path ?? draft.OllamaModelsDirectory : null;
                var probe = await WithTagCount(target, await StartLocal(target, executable,
                    () => api.Text = Ui.F("API · {0}", Ui.T("Démarrage en cours…")), token,
                    modelsDirectory, requireNewServer: folder is not null), token);
                results[provider] = (target, probe, null);
                if (folder is not null)
                {
                    SaveLocalAi(localAi with { OllamaAddress = target.Endpoint!, OllamaModelsDirectory = folder.Path,
                        OllamaPath = executable }, lmToken);
                    draft = draft with { OllamaModelsDirectory = folder.Path };
                    selectedFolder = null;
                }
            }
            catch (ServiceError e) when (e.Message is not ("ollama_running_for_folder" or "ollama_folder_missing"))
            { results[provider] = (target, null, e.Message); throw; }
        });
        reply.Click += async (_, _) =>
        {
            testInput.IsExpanded = true;
            testInput.BringIntoView();
            await Work(async token =>
            {
                var target = Target(ProviderId(chatProvider.SelectedIndex));
                if (chatModel.SelectedItem is not string model || string.IsNullOrWhiteSpace(prompt.Text)) return;
                using var animation = AnimateResponse();
                output.Text = "";
                await EnsureInstance(true, token);
                output.Text = (await TestLocalReply(target, model, prompt.Text, token, visibleText: (text, _) =>
                {
                    if (token.IsCancellationRequested) return;
                    processingStatus.Text = Ui.T("Réponse en cours");
                    output.Text = text;
                })).Text;
            }, 45);
        };
        save.Click += async (_, _) =>
        {
            try
            {
                var chat = ProviderId(chatProvider.SelectedIndex);
                var embeddings = ProviderId(embeddingProvider.SelectedIndex);
                var updated = new LocalAiSettings(chat, chatModel.SelectedItem as string,
                    embeddings, embeddingModel.SelectedItem as string, Target(LocalAiSettings.Ollama).Endpoint!,
                    Target(LocalAiSettings.LmStudio).Endpoint!,
                    installations.GetValueOrDefault(LocalAiSettings.Ollama)?.Path ?? draft.OllamaPath,
                    installations.GetValueOrDefault(LocalAiSettings.LmStudio)?.Path ?? draft.LmPath, auto.IsChecked == true);
                SaveLocalAi(updated with { CorrectionModel = correctionChoice, OllamaModelsDirectory = draft.OllamaModelsDirectory },
                    secret.Text?.Trim());
                state.Text = Ui.T("Préférences IA locale enregistrées.");
                await Refresh(true);
            }
            catch (ApiFault e) { state.Text = LocalApiState(e.Code); }
            catch (Exception e) when (LocalSession.StorageError(e))
            { state.Text = Ui.T("Impossible d’enregistrer les préférences."); }
        };
        var visited = false;
        layout.Loaded += async (_, _) =>
        {
            if (active is not null || localAiWork is not null) return;
            var find = !visited;
            visited = true;
            await RefreshPage(find, all: true);
        };
        Update();
        return layout;

        static Border ServiceState(TextBlock text) => new()
        {
            Background = Soft, CornerRadius = new Avalonia.CornerRadius(7),
            Padding = new Avalonia.Thickness(10, 7), Child = text
        };
    }

    private sealed record LocalReply(string Text, double? FirstMs, double? TotalMs, Metrics? Metrics);

    private async Task<LocalReply> TestLocalReply(LocalTarget target, string model, string prompt, CancellationToken token,
        int? context = null, string thinking = "off", string? language = null, double? temperature = null, int maxTokens = 48,
        Action<string, double?>? visibleText = null)
    {
        var id = Guid.NewGuid();
        var clock = Stopwatch.StartNew();
        double? first = null;
        using var animation = visibleText is null ? AnimateResponse() : null;
        try
        {
            using var response = await connection.Send(HttpMethod.Post, "v1/chat", new
            {
                target.Provider, target.Endpoint, target.ApiToken, model, language = language ?? Ui.Culture.TwoLetterISOLanguageName,
                messages = new[] { new Message("user", prompt) }, maxTokens, timeoutMs = 40_000, thinking, context, temperature
            }, id, token);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
            var reply = new StringBuilder();
            while (await reader.ReadLineAsync(token) is { } line)
            {
                using var json = JsonDocument.Parse(line);
                var frame = json.RootElement;
                switch (frame.GetProperty("type").GetString())
                {
                    case "delta":
                        reply.Append(frame.GetProperty("text").GetString());
                        if (reply.Length > 8192) throw new ServiceError("provider_protocol");
                        var text = reply.ToString();
                        if (first is null && !string.IsNullOrWhiteSpace(text)) first = clock.Elapsed.TotalMilliseconds;
                        visibleText?.Invoke(text, first);
                        break;
                    case "done":
                        var total = clock.Elapsed.TotalMilliseconds;
                        var metrics = frame.TryGetProperty("metrics", out var counters) && counters.ValueKind == JsonValueKind.Object
                            ? counters.Deserialize<Metrics>(LocalWire) : null;
                        return new(first is not null ? reply.ToString() : Ui.T("Le modèle a terminé sans texte."), first, total, metrics);
                    case "error":
                        throw new ServiceError(frame.GetProperty("code").GetString() ?? "provider_protocol");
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
}
