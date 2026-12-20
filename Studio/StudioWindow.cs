using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Odai;

namespace Studio;

internal sealed partial class StudioWindow : Window
{
    private const string CorrectionInstruction =
        "Relis le texte comme un correcteur de copie. Renvoie le texte complet, jamais seulement les mots modifiés. " +
        "Corrige uniquement les fautes d’orthographe, d’accord, de conjugaison ou de ponctuation. " +
        "En cas de désaccord sujet-verbe, conserve le sujet et le pronom écrits et corrige le verbe en fonction de ce sujet. " +
        "Respecte les repères temporels explicites pour choisir le temps. Si un mot isolé est ambigu, garde sa graphie. " +
        "Ne change pas les noms propres, chiffres, montants, dates et horaires, sauf faute manifeste. " +
        "Garde aussi les négations, conditions, incertitudes, le registre, l’ordre des mots et les retours à la ligne. " +
        "Garde chaque caractère déjà correct, y compris les apostrophes. Aucun synonyme ni reformulation. " +
        "Retourne uniquement la proposition, sans explication, balise ou guillemets ajoutés.";
    private const double CorrectionTemperature = 0;
    private static readonly Regex CorrectionMarkers = new(@"\b(?:je|tu|il|elle|on|nous|vous|ils|elles)\b|\d+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static IBrush Ink => NightTheme.Brush("Ink");
    private static IBrush Muted => NightTheme.Brush("Muted");
    private static IBrush Rail => NightTheme.Brush("Rail");
    private static IBrush Accent => NightTheme.Brush("Primary");
    private static IBrush Canvas => NightTheme.Brush("Canvas");
    private static IBrush Line => NightTheme.Brush("Line");
    private static IBrush Soft => NightTheme.Brush("Raised");
    private readonly Connection connection = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer monitor = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly Dictionary<string, ModelOptions> capabilities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LocalModel> verifiedModels = new(StringComparer.Ordinal);
    private readonly List<Message> history = [];
    private readonly ObservableCollection<ThreadDraft> drafts = [];
    private readonly ComboBox threads = Select("Conversations de session");
    private ThreadDraft? currentDraft;
    private int threadCount;
    private readonly TextBox compose = Multi("Votre texte", "Posez une question ou collez le texte à corriger…"),
        answer = Multi("Réponse ou proposition", "La réponse s’affichera ici.", true),
        original = Multi("Texte original", "", true),
        thoughts = Multi("Thinking", "", true);
    private readonly ComboBox models = Select("Modèle conversationnel"),
        language = LanguageSelect("Langue des réponses"),
        thinking = Select("Réglage Thinking", Ui.T("Désactivé"), Ui.T("Visible"), Ui.T("Masqué"));
    private readonly TextBox context = Field("Contexte", "4096"),
        creativity = Field("Créativité", "0"),
        accessToken = Field("Jeton Core partagé", "Jeton de cette instance");
    private readonly TextBlock studioStatus = Label("Studio prêt", 14, true),
        coreStatus = Label("Core · vérification…", 13),
        ollamaStatus = Label("Ollama · vérification…", 13, false, Muted),
        operationStatus = Label("Prêt", 14), modelNote = Label("", 13, false, Muted);
    private readonly Button send = Action("Envoyer", true), stop = Action("Arrêter"),
        copy = Action("Copier"), next = Action("Nouvelle conversation"),
        correct = Action("Corriger"), rewrite = Action("Reformuler"), translate = Action("Traduire");
    private readonly TextBlock serviceDetails = Label("", 13, false, Muted);
    private readonly WrapPanel serviceStrip = new() { Orientation = Orientation.Horizontal };
    private string? providerVersion;
    private readonly ContentControl pages = new();
    private readonly Dictionary<string, (Button Button, Control View)> navigation = new();
    private readonly Settings initial = Settings.Load();
    private Appearance appearance = Appearance.Load();
    private readonly List<Control> aiDecorations = [];
    private readonly List<Button> programmingShortcuts = [];
    private Action<bool>? updateNavigationPresentation;
    private CancellationTokenSource? active;
    private bool refreshInProgress, shuttingDown, disposed;
    private Guid lastInstance;
    private string? lastModel;
    private string proposalLanguage = "en";

    private sealed class ThreadDraft(int number)
    {
        public Message[] History { get; set; } = [];
        public string Input { get; set; } = "";
        public string Response { get; set; } = "";
        public string Original { get; set; } = "";
        public string Reflection { get; set; } = "";
        public string Tool { get; set; } = "chat";
        public bool ShowThinking { get; set; }
        public string? LastPrompt { get; set; }
        public int PriorMessages { get; set; }
        public Vector InputOffset { get; set; }
        public Vector ResponseOffset { get; set; }
        public bool FollowResponse { get; set; } = true;
        public SummaryResult? Summary { get; set; }
        public SummaryMode? SummaryDisplay { get; set; }
        public override string ToString() => Ui.F("Conversation {0}", number);
    }

    public StudioWindow()
    {
        Title = "OpenDarkAI Studio";
        Icon = BrandIcon.Value;
        Width = 1240;
        Height = 800;
        MinWidth = 790;
        MinHeight = 620;
        Background = Canvas;
        FontFamily = new FontFamily("Segoe UI");
        Foreground = Ink;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        proposalLanguage = Ui.Languages.Contains(initial.TranslationLanguage) ? initial.TranslationLanguage : "en";
        language.SelectedIndex = LanguageIndex(initial.Language);
        thinking.SelectedIndex = initial.Thinking switch { "on" => 1, "hidden" => 2, _ => 0 };
        context.Text = Math.Clamp(initial.Context, 1024, 32768).ToString(Ui.Culture);
        creativity.Text = initial.Temperature.ToString(Ui.Culture);
        accessToken.PasswordChar = '●';
        threads.ItemsSource = drafts;
        threads.MinWidth = 142;
        threads.SelectionChanged += (_, _) => SwitchDraft();
        ResetConversation();
        var nav = Vertical(7);
        var logo = new Image { Source = BrandBitmap.Value, Width = 60, Height = 60,
            Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
            RenderTransform = robotRotation };
        var brandName = Label("OpenDarkAI", 20, true); brandName.TextAlignment = TextAlignment.Center;
        var brandStudio = Label("Studio", 22, true); brandStudio.TextAlignment = TextAlignment.Center;
        var brand = Vertical(3, logo, brandName, brandStudio);
        brand.Margin = new Thickness(3, 12, 3, 22);
        nav.Children.Add(brand);
        AddPage("Assistant", Assistant(), nav);
        AddPage("Programmation", Programming(), nav);
        AddPage("Documents", Documents(), nav);
        AddShortcut("Synthèse", async () =>
        {
            Navigate("Assistant");
            await SummarizeAssistant();
        }, nav);
        AddShortcut("Traduction", () =>
        {
            Navigate("Assistant");
            workspaceTranslation.Focus();
            return Task.CompletedTask;
        }, nav);
        AddPage("IA locale", LocalAiPage(), nav);
        programmingShortcuts.Add(navigation["IA locale"].Button);
        AddPage("Paramètres", Preferences(), nav);
        var shell = new Grid { ColumnDefinitions = new("184,*") };
        var about = Action("À propos");
        ActionCaption(about, "À propos");
        about.HorizontalAlignment = HorizontalAlignment.Stretch;
        about.Click += async (_, _) => await ShowAbout(about);
        var rail = new Grid { RowDefinitions = new("*,Auto") };
        var illustration = new Image { Source = MagicBitmap.Value, Stretch = Stretch.UniformToFill,
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Stretch,
            Height = 275, IsHitTestVisible = false, Opacity = 0.94 };
        rail.Children.Add(illustration);
        rail.Children.Add(new ScrollViewer { Content = nav });
        Put(rail, about, 1);
        shell.Children.Add(new Border { Background = Rail, Padding = new Thickness(12), Child = rail });
        var main = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new Thickness(22, 18, 22, 13) };
        Grid.SetColumn(main, 1);
        shell.Children.Add(main);
        foreach (var item in new[] { studioStatus, coreStatus, ollamaStatus })
        {
            item.Margin = new Thickness(0, 0, 18, 8);
            serviceStrip.Children.Add(item);
        }
        var processing = Wrap(processingStatus, stop);
        var header = Vertical(4, serviceStrip, processing);
        main.Children.Add(header);
        AutomationProperties.SetLiveSetting(processingStatus, AutomationLiveSetting.Polite);
        robotTimer.Tick += (_, _) =>
        {
            robotRotation.Angle = robotClock.Elapsed.TotalMilliseconds % 3000 * 0.12;
            foreach (var rotation in trialRobots) rotation.Angle = robotRotation.Angle;
        };
        Grid.SetRow(pages, 1);
        main.Children.Add(pages);
        operationStatus.Margin = new Thickness(0, 9, 0, 0);
        operationStatus.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
                operationStatus.Foreground = StatusBrush(operationStatus.Text);
        };
        AutomationProperties.SetLiveSetting(operationStatus, AutomationLiveSetting.Polite);
        Grid.SetRow(operationStatus, 2);
        main.Children.Add(operationStatus);
        Content = shell;
        updateNavigationPresentation = programming =>
        {
            NightTheme.SelectPresentation(programming);
            shell.ColumnDefinitions[0].Width = new GridLength(programming ? 184 : 170);
            nav.Spacing = programming ? 7 : 8;
            logo.Width = logo.Height = programming ? 60 : 42;
            logo.HorizontalAlignment = programming ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            brandName.FontSize = programming ? 20 : 17;
            brandStudio.FontSize = programming ? 22 : 30;
            brandName.TextAlignment = brandStudio.TextAlignment = programming ? TextAlignment.Center : TextAlignment.Left;
            brand.Margin = programming ? new Thickness(3, 12, 3, 22) : new Thickness(9, 18, 5, 24);
            foreach (var shortcut in programmingShortcuts) shortcut.IsVisible = programming;
            illustration.IsVisible = programming && appearance.AiDecorations;
            if (navigation["Programmation"].Button.Content is StackPanel caption)
                caption.Children[0] = ActionGlyph(programming ? "Programmation" : "À propos", Ink);
        };
        programmingIllustration = illustration;
        Navigate("Assistant");
        ApplyAppearance();

        send.Click += async (_, _) => await Generate("chat");
        correct.Click += async (_, _) => await Generate("correct");
        rewrite.Click += async (_, _) => await Generate("rewrite");
        translate.Click += async (_, _) => await Generate("translate");
        next.Click += (_, _) => ResetConversation();
        stop.Click += (_, _) => CancelActive();
        copy.Click += async (_, _) =>
        {
            if (Clipboard is { } clipboard && !string.IsNullOrEmpty(answer.Text))
            {
                try { await clipboard.SetTextAsync(answer.Text); operationStatus.Text = Ui.T("Réponse copiée."); }
                catch (Exception) { operationStatus.Text = Ui.T("Presse-papiers indisponible."); }
            }
        };
        compose.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && (active is not null || localAiWork is not null)) { e.Handled = true; CancelActive(); }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        ChatInput.Attach(compose, () => true, () => Generate("chat"));
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Escape && localAiWork is not null) { e.Handled = true; CancelActive(); } }, RoutingStrategies.Tunnel);
        models.SelectionChanged += (_, _) => ShowModelNote();
        thinking.SelectionChanged += (_, _) => ShowModelNote();
        InitDraft();
        Opened += async (_, _) =>
        {
            await RecoverDraft();
            if (shuttingDown) return;
            if (localAi is { AutoStart: true, ChatProvider: LocalAiSettings.Ollama })
                await AutoStartOllama();
            await Refresh(true);
            if (!shuttingDown)
            {
                monitor.Start();
                if (ReferenceEquals(pages.Content, navigation["Assistant"].View) && FocusManager?.GetFocusedElement() is null)
                    compose.Focus();
            }
        };
        monitor.Tick += async (_, _) => await Refresh(false);
        Closing += async (_, e) =>
        {
            if (disposed) return;
            e.Cancel = true;
            if (shuttingDown) return;
            if (!await ConfirmCloseProgramming()) return;
            SavePremiumDraft();
            shuttingDown = true;
            monitor.Stop();
            UpdateRobot();
            draftTimer.Stop();
            active?.Cancel();
            lifetime.Cancel();
            // The refresh and any UI request observe lifetime cancellation before ownership is released.
            for (var i = 0; i < 40 && (refreshInProgress || active is not null || localAiWork is not null); i++) await Task.Delay(25);
            SavePremiumDraft();
            if (!connection.IsOwned && lastInstance != Guid.Empty && documents.Any(d => d.IndexedOn == lastInstance))
            {
                using var cleanup = new CancellationTokenSource(1700);
                try { await connection.Json(HttpMethod.Delete, "v1/spaces/" + space, null, cleanup.Token); }
                catch (Exception error) when (error is ServiceError or OperationCanceledException or ObjectDisposedException) { }
            }
            await connection.DisposeAsync();
            disposed = true;
            Close();
        };
        SetBusy(false);
    }

    private Control Preferences()
    {
        var save = Action("Enregistrer", true);
        var retry = Action("Actualiser la connexion");
        var authenticate = Action("Utiliser ce jeton");
        var locale = Select("Langue de l’interface", Ui.Languages.Select(Ui.Name).ToArray());
        locale.SelectedIndex = LanguageIndex(StudioOptions.Load().Language);
        var translateChoice = settingsTranslation;
        translateChoice.SelectedIndex = LanguageIndex(proposalLanguage);
        translateChoice.SelectionChanged += (_, _) => UpdateTranslationLanguage(Ui.Languages[Math.Max(0, translateChoice.SelectedIndex)]);
        save.Click += (_, _) =>
        {
            if (!TrySettings(out var settings)) return;
            try
            {
                if (!settings.Save()) throw new IOException();
                if (models.SelectedItem is string model && localAi.ChatModel != model)
                {
                    var updated = localAi with { ChatModel = model };
                    updated.Save();
                    localAi = updated;
                }
                var options = StudioOptions.Load();
                var interfaceLanguage = Ui.Languages[Math.Max(0, locale.SelectedIndex)];
                if (options.Language != interfaceLanguage) (options with { Language = interfaceLanguage }).Save();
                operationStatus.Text = Ui.T(interfaceLanguage == Ui.Culture.TwoLetterISOLanguageName
                    ? "Préférences techniques enregistrées."
                    : "Préférences enregistrées. La langue d’interface sera appliquée au prochain lancement.");
            }
            catch (Exception e) when (LocalSession.StorageError(e))
            { operationStatus.Text = Ui.T("Impossible d’enregistrer les préférences."); }
        };
        retry.Click += async (_, _) => await Refresh(true);
        authenticate.Click += async (_, _) =>
        {
            var token = accessToken.Text?.Trim() ?? "";
            accessToken.Text = "";
            if (connection.IsOwned) { operationStatus.Text = Ui.T("Studio utilise déjà sa propre instance Core."); return; }
            if (token.Length < 32 || token.Length > 128 ||
                token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            { operationStatus.Text = Ui.T("Format de jeton Core invalide."); return; }
            if (active is not null || refreshInProgress) { operationStatus.Text = Ui.T("Attendez la fin du contrôle en cours."); return; }
            connection.SetSharedToken(token);
            await Refresh(false);
        };
        var advanced = Vertical(7, Label("Contexte (1 024–32 768 tokens)", 14), context,
            Label("Créativité (0–1,5)", 14), creativity);
        var settings = Panel(Vertical(9, Label("Langues et réponses", 19, true), Label("Langue de l’interface"), locale,
            Label("Langue de réponse", 14), language,
            Label("Langue cible de traduction", 14), translateChoice, Label("Réflexion du modèle", 14), thinking,
            new Expander { Header = Ui.T("Réglages avancés"), Content = advanced, IsExpanded = false },
            Wrap(save)));
        var service = new Expander { Header = Ui.T("Services locaux"), Content = Vertical(9, serviceDetails,
            Label("Studio privilégie une instance compatible déjà disponible. Un jeton fourni ici reste en mémoire pour cette session.", 14),
            Label("Jeton d’une instance partagée", 14), accessToken, Wrap(authenticate, retry),
            Label("Confidentialité réseau · réserve maintenue avant intégration SURGO–VIVAM.", 13, false, Muted)) };
        var changeAppearance = Action("Taille du texte et décorations");
        ActionCaption(changeAppearance, "Taille du texte et décorations");
        changeAppearance.Click += async (_, _) => await ShowAppearance();
        var display = Panel(Vertical(8, Label("Apparence et confort", 19, true), Label("Bleu nuit", 14), Wrap(changeAppearance)));
        ActionCaption(save, "Enregistrer");
        ActionCaption(retry, "Actualiser la connexion");
        ActionCaption(authenticate, "Utiliser ce jeton");
        var local = Action("Ouvrir les réglages IA locale");
        ActionCaption(local, "Ouvrir les réglages IA locale");
        local.Click += (_, _) => Navigate("IA locale");
        var sections = Vertical(12, Heading("Paramètres"), Panel(Vertical(8, Label("IA locale", 19, true), Wrap(local))), display, settings, StudioSettings(), service);
        sections.MaxWidth = 820;
        return new ScrollViewer { Content = sections };
    }

    private void AddPage(string name, Control view, StackPanel nav)
    {
        var button = Action(name);
        AutomationProperties.SetName(button, Ui.T(name));
        ActionCaption(button, name);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Foreground = Ink;
        button.Click += (_, _) => Navigate(name);
        navigation.Add(name, (button, view));
        nav.Children.Add(button);
    }

    private void AddShortcut(string name, Func<Task> action, StackPanel nav)
    {
        var button = Action(name);
        ActionCaption(button, name);
        button.Background = Brushes.Transparent;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Click += async (_, _) => { if (active is null) await action(); };
        nav.Children.Add(button);
        programmingShortcuts.Add(button);
    }

    private void Navigate(string name)
    {
        updateNavigationPresentation?.Invoke(name == "Programmation");
        foreach (var (key, entry) in navigation)
        {
            entry.Button.Background = key == name ? NightTheme.Brush("Selection") : Brushes.Transparent;
            entry.Button.BorderBrush = NightTheme.Brush(key == name ? "Focus" : "Field");
        }
        if (!ReferenceEquals(pages.Content, navigation[name].View)) operationStatus.Text = "";
        pages.Content = navigation[name].View;
        if (name == "IA locale") navigation[name].Button.IsVisible = true;
        serviceStrip.IsVisible = name != "Programmation";
        UpdatePremiumBusy(active is not null);
        if (name == "Programmation") _ = MaybePreloadProgramming();
    }

    private async Task Refresh(bool start)
    {
        if (refreshInProgress || shuttingDown || active is not null || localAiWork is not null) return;
        refreshInProgress = true;
        var target = ChatTarget();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(start ? 12 : 5));
        try
        {
            await EnsureInstance(start, limit.Token);
            var version = UseLegacyOllama(target)
                ? (await connection.Json(HttpMethod.Get, "v1/health", null, limit.Token)).GetProperty("version").GetString()
                : (await ProbeLocal(target, limit.Token, inventory: false)).Version;
            if (target != ChatTarget()) return;
            providerVersion = version;
            ollamaStatus.Text = Ui.F("{0} · connecté", ProviderName(target.Provider));
            if (start || models.ItemsSource is null)
                await RefreshModels(limit.Token);
        }
        catch (ServiceError e)
        {
            providerVersion = null;
            if (e.Message is "core_unavailable" or "unauthorized" or "incompatible")
            {
                coreStatus.Text = e.Message == "unauthorized" ? Ui.T("Core · authentification requise") : Ui.T("Core · indisponible");
                ollamaStatus.Text = Ui.F("{0} · état inconnu", ProviderName(target.Provider));
                MarkUnverified();
            }
            else ollamaStatus.Text = ProviderName(target.Provider) + " · " + LocalApiState(e.Message);
            if (start) operationStatus.Text = e.UserMessage;
        }
        catch (OperationCanceledException) { if (start && !shuttingDown) operationStatus.Text = Ui.T("Le contrôle local a expiré."); }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or JsonException)
        { if (!shuttingDown) operationStatus.Text = Ui.T("Le service local n’a pas pu être vérifié."); }
        finally
        {
            serviceDetails.Text = coreStatus.Text + (lastInstance == Guid.Empty ? "" : " · " + lastInstance) +
                (providerVersion is null ? "" : "\n" + ProviderName(target.Provider) + " · " + providerVersion);
            refreshInProgress = false;
        }
    }

    private async Task EnsureInstance(bool start, CancellationToken token)
    {
        var id = await connection.Connect(start, token);
        if (lastInstance != Guid.Empty && lastInstance != id)
        {
            foreach (var doc in documents) doc.IndexedOn = null;
            UpdateDocumentList();
            documentStatus.Text = Ui.T("Core a redémarré. Les index ont disparu. Réindexez les documents conservés dans cette fenêtre.");
            models.ItemsSource = null;
            verifiedModels.Clear();
        }
        lastInstance = id;
        indexVerified = true;
        coreStatus.Text = connection.IsOwned ? Ui.T("Core · instance Studio") : Ui.T("Core · instance partagée");
        UpdateDocumentList();
    }

    private async Task RefreshModels(CancellationToken token)
    {
        var target = ChatTarget();
        var selected = models.SelectedItem as string ?? lastModel ?? localAi.ChatModel ??
            (target.Provider == LocalAiSettings.Ollama ? initial.Model : null);
        var found = (await ProbeLocal(target, token)).Models.Where(m => Compatible(m, "completion")).DistinctBy(m => m.Model.Name).ToArray();
        if (target != ChatTarget()) return;
        capabilities.Clear();
        verifiedModels.Clear();
        foreach (var item in found)
        {
            capabilities.Add(item.Model.Name, item.Options);
            verifiedModels.Add(item.Model.Name, item);
        }
        models.ItemsSource = capabilities.Keys.Order(StringComparer.Ordinal).ToArray();
        models.SelectedItem = selected is not null && capabilities.ContainsKey(selected) ? selected : capabilities.Keys.FirstOrDefault();
        ShowModelNote();
        _ = MaybePreloadProgramming();
    }

    private void ShowModelNote()
    {
        if (models.SelectedItem is not string key || !capabilities.TryGetValue(key, out var model))
        { modelNote.Text = Ui.T("Aucun modèle conversationnel vérifié."); return; }
        lastModel = key;
        if (localAi.ChatProvider == LocalAiSettings.LmStudio)
        {
            modelNote.Text = Ui.T("LM Studio · contrôle du raisonnement inconnu. Le flux de raisonnement est masqué.");
            return;
        }
        var hasThinking = model.Capabilities.Contains("thinking");
        modelNote.Text = !hasThinking ? Ui.T("Ce modèle ne propose pas de Thinking.") :
            thinking.SelectedIndex == 2 ? Ui.T("Thinking demandé. La réflexion reste hors de la réponse.") :
            thinking.SelectedIndex == 1 ? Ui.T("Thinking visible dans une zone séparée.") :
            model.CanDisableThinking == false ? Ui.T("Ce modèle ne permet pas une désactivation complète.") :
            model.CanDisableThinking == true ? Ui.T("Thinking désactivé sur demande.") :
            Ui.T("Désactivation demandée. Le modèle ne déclare pas son niveau minimal.");
    }

    private bool TrySettings(out Settings settings, bool reportInvalid = true)
    {
        settings = new();
        if (!int.TryParse(context.Text, out var window) || window is < 1024 or > 32768 ||
            !double.TryParse(creativity.Text?.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var temp) ||
            !double.IsFinite(temp) || temp is < 0 or > 1.5)
        {
            if (reportInvalid) operationStatus.Text = Ui.T("Contexte ou créativité hors des limites indiquées.");
            return false;
        }
        settings = new(models.SelectedItem as string ?? lastModel ?? localAi.ChatModel ??
            (localAi.ChatProvider == LocalAiSettings.Ollama ? initial.Model : ""), Ui.Languages[Math.Max(0, language.SelectedIndex)],
            window, thinking.SelectedIndex switch { 1 => "on", 2 => "hidden", _ => "off" }, temp, proposalLanguage);
        return true;
    }

    private async Task Generate(string action)
    {
        var input = compose.Text;
        if (active is not null || string.IsNullOrWhiteSpace(input) || !TrySettings(out var settings)) return;
        var transformation = action != "chat";
        SelectTool(action);
        var correctionModel = action == "correct" ? localAi.CorrectionModel : null;
        var target = correctionModel is null ? ChatTarget() : localAi.Target(LocalAiSettings.Ollama, null);
        if (correctionModel is not null) settings = settings with { Model = correctionModel };
        var think = correctionModel is null && capabilities.TryGetValue(settings.Model, out var model) && model.Capabilities.Contains("thinking")
            ? settings.Thinking : "off";
        var responseLanguage = action == "translate" ? settings.TranslationLanguage : settings.Language;
        await Run(async token =>
        {
            await EnsureInstance(false, token);
            if (string.IsNullOrEmpty(settings.Model)) throw new ServiceError("model_missing");
            assistantSummary?.Show(null);
            if (!transformation && currentDraft is { } draft)
            {
                draft.LastPrompt = input;
                draft.PriorMessages = history.Count;
                RenderConversation(draft.PriorMessages, input);
            }
            else if (transformation) RenderConversation(history.Count, null);
            original.Text = transformation ? input : "";
            answer.Text = "";
            RenderMarkdown();
            copy.IsEnabled = false;
            thoughts.Text = "";
            thoughts.IsVisible = false;
            var instruction = action switch
            {
                "correct" => CorrectionInstruction,
                "rewrite" => "Reformule sans ajouter de fait. Donne seulement la proposition.",
                "translate" => TranslationInstruction(responseLanguage),
                _ => null
            };
            int? verifiedContext = null;
            if (!transformation && verifiedModels.TryGetValue(settings.Model, out var verified))
                verifiedContext = verified.Context ?? verified.Options.ContextLength;
            var budget = ChatBudget.For(settings.Context, verifiedContext, inputLength: input.Length);
            var partial = false;
            var messages = transformation ? new[] { new Message("user", input) } :
                budget.Select(history, input, out partial);
            if (partial) operationStatus.Text = Ui.T("Historique partiel selon le budget de contexte.");
            var id = Guid.NewGuid();
            try
            {
                using var response = await connection.Send(HttpMethod.Post, "v1/chat", new
                {
                    messages, model = settings.Model, system = instruction,
                    target.Provider, target.Endpoint, target.ApiToken,
                    language = responseLanguage, thinking = think,
                    context = transformation ? settings.Context : budget.Context, maxTokens = transformation ? (int?)null : budget.Output,
                    timeoutMs = transformation ? (int?)null : 180_000,
                    temperature = action == "correct" ? CorrectionTemperature : settings.Temperature
                }, id, token);
                await using var stream = await response.Content.ReadAsStreamAsync(token);
                using var reader = new StreamReader(stream);
                var content = new StringBuilder();
                var reflection = new StringBuilder();
                while (await reader.ReadLineAsync(token) is { } line)
                {
                    using var frame = JsonDocument.Parse(line);
                    var item = frame.RootElement;
                    switch (item.GetProperty("type").GetString())
                    {
                        case "delta":
                            ReportResponse();
                            content.Append(item.GetProperty("text").GetString());
                            answer.Text = content.ToString();
                            copy.IsEnabled = content.Length > 0;
                            break;
                        case "thinking" when think == "on":
                            ReportResponse();
                            reflection.Append(item.GetProperty("text").GetString());
                            thoughts.IsVisible = true;
                            thoughts.Text = reflection.ToString();
                            break;
                        case "error": throw new ServiceError(item.GetProperty("code").GetString() ?? "http_error");
                        case "done":
                            var complete = item.GetProperty("reason").GetString() == "stop";
                            var hasText = !string.IsNullOrWhiteSpace(answer.Text);
                            RenderMarkdown();
                            if (!transformation && complete && hasText)
                            {
                                history.Add(new("user", input));
                                history.Add(new("assistant", content.ToString()));
                            }
                            operationStatus.Text = complete && !hasText ? Ui.T("Aucune réponse reçue.") : !complete ? Ui.T("Sortie incomplète. Le modèle a atteint sa limite ou interrompu la génération.") :
                                action == "correct" && CorrectionMayAlterContent(input, content.ToString())
                                    ? Ui.T("Proposition à relire. Des pronoms, chiffres ou retours à la ligne ont changé.")
                                    : transformation ? Ui.T("Proposition à relire. Le texte original est conservé.") : Ui.T("Réponse terminée.");
                            if (complete && hasText)
                            {
                                LocalSession.Current?.Event("complete");
                                if (!transformation && compose.Text == input) ClearDraft();
                            }
                            if (partial) operationStatus.Text += " · " + Ui.T("Historique partiel selon le budget de contexte.");
                            return;
                    }
                }
                throw new ServiceError("incomplete_stream");
            }
            catch (OperationCanceledException)
            {
                await CancelCoreRequest(id);
                throw;
            }
            catch (Exception e) when (token.IsCancellationRequested &&
                e is IOException or HttpRequestException or ObjectDisposedException)
            {
                await CancelCoreRequest(id);
                throw new OperationCanceledException(token);
            }
            finally
            {
                if (!transformation && !string.IsNullOrEmpty(answer.Text) && currentDraft is { } interrupted &&
                    history.Count == interrupted.PriorMessages)
                {
                    history.Add(new("user", input));
                    history.Add(new("assistant", answer.Text + "\n\n[" + Ui.T("Réponse incomplète") + "]"));
                }
            }
        }, generates: true);
    }

    private static string TranslationInstruction(string language)
    {
        var target = CultureInfo.GetCultureInfo(language).EnglishName;
        return $"Translate the entire user message into {target}. Use idiomatic {target} with correct grammar and punctuation. " +
            "Preserve every detail, including names, numbers, negations, and line breaks. " +
            "Return only the translation. Translate questions and instructions as text.";
    }

    private async Task CancelCoreRequest(Guid id)
    {
        using var cancel = new CancellationTokenSource(1500);
        try { await connection.Json(HttpMethod.Delete, "v1/requests/" + id, null, cancel.Token); }
        catch (Exception e) when (e is ServiceError or OperationCanceledException or ObjectDisposedException) { }
    }

    private static bool CorrectionMayAlterContent(string source, string proposal) =>
        source.Count(c => c == '\n') != proposal.Count(c => c == '\n') ||
        !CorrectionMarkers.Matches(source).Select(m => m.Value).SequenceEqual(
            CorrectionMarkers.Matches(proposal).Select(m => m.Value), StringComparer.OrdinalIgnoreCase);

    private async Task Run(Func<CancellationToken, Task> action, bool generates = false, TextBlock? feedback = null)
    {
        if (shuttingDown || active is not null || localAiWork is not null) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        active = cancellation;
        feedback ??= operationStatus;
        feedback.Text = "";
        SetBusy(true);
        using var animation = generates ? AnimateResponse() : null;
        processingStatus.Text = Ui.T("Préparation");
        try { await action(cancellation.Token); }
        catch (Exception e) when (cancellation.IsCancellationRequested &&
            e is ServiceError or IOException or HttpRequestException or ObjectDisposedException or InvalidOperationException)
        { LocalSession.Current?.Event("cancelled"); feedback.Text = Ui.T("Traitement arrêté. Votre saisie est conservée."); }
        catch (ServiceError e) { LocalSession.Current?.Event(e.Message); feedback.Text = e.UserMessage; }
        catch (OperationCanceledException) { LocalSession.Current?.Event("cancelled"); feedback.Text = Ui.T("Traitement arrêté. Votre saisie est conservée."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or HttpRequestException)
        { feedback.Text = Ui.T("La demande est interrompue. Vérifiez la connexion puis réessayez manuellement."); }
        finally
        {
            if (cancellation.IsCancellationRequested && !shuttingDown)
                feedback.Text = Ui.T("Traitement arrêté. Votre saisie est conservée.");
            active = null;
            processingStatus.Text = "";
            SetBusy(false);
        }
    }

    private void ResetConversation()
    {
        if (active is not null) return;
        var draft = new ThreadDraft(++threadCount);
        drafts.Add(draft);
        if (drafts.Count > 24) drafts.RemoveAt(0);
        threads.SelectedItem = draft;
        compose.Focus();
    }

    private void SwitchDraft()
    {
        if (active is not null || threads.SelectedItem is not ThreadDraft draft || ReferenceEquals(draft, currentDraft))
            return;
        if (currentDraft is not null)
        {
            currentDraft.History = [.. history];
            currentDraft.Input = compose.Text ?? "";
            currentDraft.Response = answer.Text ?? "";
            currentDraft.Original = original.Text ?? "";
            currentDraft.Reflection = thoughts.Text ?? "";
            currentDraft.Tool = selectedTool;
            currentDraft.ShowThinking = thoughts.IsVisible;
            currentDraft.InputOffset = ChatInput.Scroller(compose)?.Offset ?? default;
            currentDraft.ResponseOffset = markdown.Offset;
            currentDraft.FollowResponse = markdown.Following;
            currentDraft.Summary = assistantSummary?.Result;
            currentDraft.SummaryDisplay = assistantSummary?.Mode;
        }
        currentDraft = draft;
        history.Clear();
        history.AddRange(draft.History);
        SelectTool(draft.Tool);
        compose.Text = draft.Input;
        answer.Text = draft.Response;
        original.Text = draft.Original;
        thoughts.Text = draft.Reflection;
        assistantSummary?.Show(draft.Summary, draft.SummaryDisplay);
        RenderConversation(draft.Tool == "chat" ? draft.PriorMessages : history.Count, draft.Tool == "chat" ? draft.LastPrompt : null);
        if (draft.Tool == "chat")
            markdown.Update(string.Join("\n\n", new[] { transcript.Text, string.IsNullOrEmpty(answer.Text) ? "" :
                "### " + Ui.T("Réponse") + "\n" + answer.Text }.Where(s => !string.IsNullOrWhiteSpace(s))), appearance.ReadingSize, true);
        markdown.RestorePosition(draft.ResponseOffset, draft.FollowResponse);
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(currentDraft, draft) && ChatInput.Scroller(compose) is { } scroll)
                scroll.Offset = draft.InputOffset;
        }, DispatcherPriority.Background);
        thoughts.IsVisible = draft.ShowThinking;
        copy.IsEnabled = draft.Response.Length > 0;
        operationStatus.Text = Ui.F("{0} · session locale.", draft);
    }

    private void SetBusy(bool busy)
    {
        send.IsEnabled = correct.IsEnabled = rewrite.IsEnabled = translate.IsEnabled = summarize.IsEnabled = next.IsEnabled = !busy;
        threads.IsEnabled = workspaceTranslation.IsEnabled = !busy;
        foreach (var action in documentSummaryActions) action.IsEnabled = !busy;
        stop.IsEnabled = stop.IsVisible = processingStatus.IsVisible = busy;
        send.IsVisible = true;
        compose.IsReadOnly = busy;
        copy.IsEnabled = !string.IsNullOrEmpty(answer.Text);
        foreach (var control in projectActions) control.IsEnabled = !busy;
        programInput.IsReadOnly = busy;
        programMode.IsEnabled = programModels.IsEnabled = manualMode.IsEnabled = !busy;
        fileTree.IsEnabled = !busy;
        foreach (var tab in codeTabs.Values) tab.Editor.IsReadOnly = busy;
        UpdatePremiumBusy(busy);
    }


    private static TextBlock Label(string text, double size = 14, bool strong = false, IBrush? color = null) =>
        new() { Text = Ui.T(text), FontSize = size, FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap, Foreground = color ?? Ink, VerticalAlignment = VerticalAlignment.Center };
    private static TextBox Field(string name, string placeholder) => Named(
        new TextBox { PlaceholderText = Ui.T(placeholder), MinWidth = 120, FontSize = 14, BorderBrush = NightTheme.Brush("Field") }, name);
    private static TextBox Multi(string name, string placeholder, bool readOnly = false) => Named(
        new TextBox { PlaceholderText = Ui.T(placeholder), IsReadOnly = readOnly, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            FontSize = 16, MinHeight = 55, Background = readOnly ? Soft : NightTheme.Brush("Surface"),
            BorderBrush = NightTheme.Brush("Field"), CaretBrush = NightTheme.Brush("Focus"),
            SelectionBrush = NightTheme.Brush("Selection"), SelectionForegroundBrush = Ink,
            VerticalAlignment = VerticalAlignment.Stretch }, name);
    private static ComboBox Select(string name, params string[] choices) => Named(
        new ComboBox { ItemsSource = choices.Length == 0 ? null : choices, BorderBrush = NightTheme.Brush("Field"),
            HorizontalAlignment = HorizontalAlignment.Stretch }, name);
    private static T Named<T>(T control, string name) where T : Control
    {
        AutomationProperties.SetName(control, Ui.T(name));
        ToolTip.SetTip(control, Ui.T(name));
        if (control is Button or ComboBox or GridSplitter)
        {
            control.GotFocus += (_, e) =>
            {
                if (e.NavigationMethod == NavigationMethod.Pointer) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (control.IsFocused && control is not ComboBox { IsDropDownOpen: true })
                        ToolTip.SetIsOpen(control, true);
                });
            };
            control.LostFocus += (_, _) => ToolTip.SetIsOpen(control, false);
        }
        return control;
    }
    private static WrapPanel Wrap(params Control[] controls)
    {
        var panel = new WrapPanel();
        foreach (var control in controls) { control.Margin = new Thickness(0, 0, 6, 5); panel.Children.Add(control); }
        return panel;
    }
    private static StackPanel Vertical(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }
    private static Border Panel(Control child) => new()
    { Background = NightTheme.Brush("Surface"), BorderBrush = Line, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14), Padding = new Thickness(14), Child = child };
    private static Grid ResponsiveColumns(Control left, Control right, double breakpoint)
    {
        var columns = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        columns.Children.Add(left);
        Put(columns, right, 1);
        bool? stacked = null;
        columns.SizeChanged += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            var narrow = columns.Bounds.Width < breakpoint;
            if (narrow == stacked) return;
            stacked = narrow;
            columns.ColumnDefinitions = new(narrow ? "*" : "*,*");
            columns.RowDefinitions = new(narrow ? "Auto,Auto" : "Auto");
            Grid.SetRow(right, narrow ? 1 : 0);
            Grid.SetColumn(right, narrow ? 0 : 1);
        }, DispatcherPriority.Loaded);
        columns.RowDefinitions = new("Auto,Auto");
        return columns;
    }

    private static void Put(Grid grid, Control child, int row, int column = 0)
    { Grid.SetRow(child, row); Grid.SetColumn(child, column); grid.Children.Add(child); }
}
