using Avalonia.Automation;
using Avalonia.Controls;
using Odai;

namespace Studio;

internal sealed partial class StudioWindow
{
    private const string PcAdviceTitle = "Ce modèle sur mon PC";
    private sealed record PcSelection(LocalTarget Target, string? Model, bool Embedding, int? Context,
        string Thinking, string Language, double? Temperature);
    private sealed record PcTrial(PcSelection Selection, PcPower Power, DateTimeOffset At, LocalReply? Reply,
        string State, string? Error);
    private PcTrial? lastPcTrial;
    private readonly List<Avalonia.Media.RotateTransform> trialRobots = [];

    private Button PcAdviceButton(Window owner, Func<PcSelection> selection, Control selector, bool followAppearance = false)
    {
        var button = Action(PcAdviceTitle);
        var caption = ActionCaption(button, PcAdviceTitle);
        if (followAppearance) toolCaptions.Add(caption);
        else caption.IsVisible = appearance.ActionLabels;
        button.Click += async (_, _) => await ShowPcAdvice(owner, selection(), selector);
        return button;
    }

    private PcSelection PcSettings(LocalTarget target, string? model, bool embedding)
    {
        var valid = int.TryParse(context.Text, out var window) && window is >= 1024 and <= 32768;
        var validTemperature = double.TryParse(creativity.Text?.Replace(',', '.'),
            System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var temperature)
            && double.IsFinite(temperature) && temperature is >= 0 and <= 1.5;
        return new(target, model, embedding, valid && !embedding ? window : null,
            thinking.SelectedIndex switch { 1 => "on", 2 => "hidden", _ => "off" },
            Ui.Languages[Math.Max(0, language.SelectedIndex)], validTemperature ? temperature : null);
    }

    private async Task ShowPcAdvice(Window owner, PcSelection selection, Control selector)
    {
        using var closed = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = closed.Token;
        CancellationTokenSource? attempt = null;
        var unavailable = Ui.T("Non disponible");
        var power = PcHardware.Power();
        PcHardware? hardware = null;
        LocalModel? model = null;
        ResidentModel? resident = null;
        string? probeError = null;
        var probing = true;
        var computer = Label("", appearance.ReadingSize);
        var modelInfo = Label("", appearance.ReadingSize);
        var advice = Label("", appearance.ReadingSize);
        var status = Label("", appearance.ReadingSize, true);
        var timing = Label("", appearance.ReadingSize);
        var details = Label("", appearance.ReadingSize);
        var output = Label("", appearance.ReadingSize);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(timing, AutomationLiveSetting.Polite);
        var run = Action("Tester sur ce PC", true);
        var cancel = Action("Arrêter");
        var close = Action("Fermer");
        var choose = Action("Choisir un modèle");
        foreach (var (button, name) in new[] { (run, "Tester sur ce PC"), (cancel, "Arrêter"), (choose, "Choisir un modèle"), (close, "Fermer") })
            ActionCaption(button, name).FontSize = appearance.ReadingSize;
        var rotation = new Avalonia.Media.RotateTransform();
        var robot = new Image { Source = BrandBitmap.Value, Width = 28, Height = 28, RenderTransform = rotation };
        var body = Vertical(9);
        var layout = new Grid { RowDefinitions = new("*,Auto") };
        var dialog = Dialog(PcAdviceTitle, layout, 710, 690, scroll: false);
        body.Children.Add(Heading(PcAdviceTitle, 24, dialog));
        body.Children.Add(Panel(Vertical(4, Label("Votre ordinateur", appearance.ReadingSize, true), computer)));
        body.Children.Add(Panel(Vertical(4, Label("Modèle et usages", appearance.ReadingSize, true), modelInfo)));
        body.Children.Add(Panel(Vertical(5, Label("Conseils et essai", appearance.ReadingSize, true), advice,
            Wrap(robot, status), timing, output, new Expander
            { Header = Ui.T("Détails techniques"), FontSize = appearance.ReadingSize, Content = details })));
        Put(layout, new ScrollViewer { Content = body }, 0);
        Put(layout, Wrap(run, cancel, choose, close), 1);

        string Value(string? value) => string.IsNullOrWhiteSpace(value) ? unavailable : value;
        string Number(double? value) => value?.ToString("N1", Ui.Culture) ?? unavailable;
        string Ram(ulong? bytes) => bytes is ulong size ? Ui.F("{0:N1} Gio", size / 1073741824d) : unavailable;
        string PowerText(PcPower state) => Ui.F("Alimentation · {0} · Économiseur · {1}", Ui.T(state.Source),
            state.Saver is bool saver ? Ui.T(saver ? "Activé" : "Désactivé") : unavailable);
        string Reflection(PcSelection settings) => settings.Embedding ? unavailable :
            Ui.T(settings.Thinking switch { "on" => "Visible", "hidden" => "Masqué", _ => "Désactivé" });

        void Render()
        {
            var trial = lastPcTrial;
            var historical = trial is not null && (trial.Selection != selection || trial.Power != power);
            choose.IsEnabled = attempt is null;
            var usable = model is { LocalVerified: true } && model.Options.Capabilities.Contains("completion");
            computer.Text = Ui.F("{0} · {1}", Ui.T(hardware?.Chassis ?? "Indéterminé"), PowerText(power));
            var role = model?.Options.Capabilities.Contains(selection.Embedding ? "embedding" : "completion") == true
                ? selection.Embedding ? "Embeddings pour la recherche documentaire." : "Conversation et travail sur un texte."
                : "Capacité non confirmée.";
            modelInfo.Text = Ui.F("{0} · {1}", ProviderName(selection.Target.Provider), Value(selection.Model)) + "\n" +
                Ui.T(role) + "\n" + Ui.T("Lieu d’exécution non confirmé.");
            advice.Text = Ui.T("Vérifiez la correction, les calculs et les synthèses. La rapidité ne mesure pas la fiabilité.");
            if (hardware?.Chassis == "Portable" && power.Source == "Sur batterie")
                advice.Text += "\n" + Ui.T("Pour une longue séance, vous pouvez brancher le portable.");
            if (selection.Embedding)
                advice.Text += "\n" + Ui.T("Aucun essai adapté aux embeddings dans cette fiche.");
            status.Text = Ui.T(attempt is not null ? "Essai en cours" : trial?.State ?? "Aucun essai effectué");
            if (attempt is null && historical) status.Text += " · " + Ui.T("Résultat historique · conditions différentes");
            if (attempt is null && trial?.Error is { } error)
                status.Text += "\n" + (error switch
                {
                    "provider_memory" => Ui.T("Mémoire insuffisante signalée. Réduisez le contexte, fermez des applications ou essayez un modèle plus léger."),
                    "provider_error" => Ui.T("Le fournisseur a interrompu la génération."),
                    "provider_rejected" => Ui.T("Le fournisseur a refusé la demande."),
                    "incomplete_stream" => Ui.T("Le flux s’est terminé avant la confirmation du fournisseur."),
                    _ => LocalApiState(error)
                });
            if (probeError is not null) status.Text += "\n" + LocalApiState(probeError);
            var result = trial?.Reply;
            timing.Text = attempt is null && result is not null
                ? Ui.F("Premier texte · {0} ms · Durée totale · {1} ms", Number(result.FirstMs), Number(result.TotalMs)) + "\n" +
                    Ui.T("Le délai peut inclure l’attente, le chargement et le traitement de l’entrée. Cet essai porte sur un texte court.")
                : attempt is null && trial is null ? Ui.T("Le délai réel n’a pas encore été mesuré.") : "";
            timing.IsVisible = timing.Text.Length > 0;
            output.IsVisible = !string.IsNullOrWhiteSpace(output.Text);
            details.Text = string.Join("\n", Ui.F("Processeur · {0}", Value(hardware?.Cpu)),
                Ui.F("RAM physique · {0} · Disponible au relevé · {1}", Ram(hardware?.TotalRam), Ram(hardware?.FreeRam)),
                Ui.F("GPU · {0}", Value(hardware?.Gpu ?? (hardware?.Adapters.Length > 0
                    ? string.Join(", ", hardware.Adapters.Select(x => x.Name)) : null))),
                hardware?.Adapters is { Length: > 0 } adapters
                    ? string.Join("\n", adapters.Select(x => Ui.F("{0} · Dédiée {1} · Limite partagée {2}", x.Name, Ram(x.Dedicated), Ram(x.Shared))))
                    : Ui.F("Mémoire GPU dédiée, partagée ou unifiée · {0}", unavailable),
                Ui.F("Quantification · {0}", Value(model?.Options.Quantization)),
                Ui.F("Contexte demandé · {0} · Contexte chargé détecté · {1}", selection.Context?.ToString(Ui.Culture) ?? unavailable,
                    (resident?.Context > 0 ? resident.Context : model?.LoadedContext)?.ToString(Ui.Culture) ?? unavailable),
                Ui.F("Réflexion demandée · {0} · Application par le moteur · {1}", Reflection(selection), unavailable));
            if (!selection.Embedding)
                details.Text += "\n" + Ui.T("Un contexte plus grand demande davantage de mémoire. Adaptez-le à la longueur du texte.") +
                    "\n" + Ui.T("Si l’attente vous gêne, essayez un modèle conversationnel plus léger déjà installé.");
            if (attempt is null && trial is not null)
            {
                var tested = trial.Selection;
                details.Text += "\n" + Ui.F("Dernier essai · {0} · {1} · {2}", trial.At.ToLocalTime().ToString("g", Ui.Culture),
                    ProviderName(tested.Target.Provider), Value(tested.Model)) + "\n" + PowerText(trial.Power) +
                    "\n" + Ui.F("Réglages de l’essai · Contexte {0} · Réflexion {1} · Créativité {2} · Langue {3}",
                        tested.Context, Reflection(tested), Number(tested.Temperature), Ui.Name(tested.Language)) +
                    "\n" + Ui.F("Chargement · {0} ms · Génération · {1} tokens/s", Number(result?.Metrics?.LoadMs),
                        Number(result?.Metrics?.TokensPerSecond)) + "\n" +
                    Ui.T("Les compteurs du moteur peuvent inclure des tokens hors du texte affiché.");
            }
            run.IsEnabled = !probing && attempt is null && active is null && localAiWork is null && usable &&
                selection is { Model: not null, Embedding: false, Context: not null, Temperature: not null };
            cancel.IsVisible = robot.IsVisible = attempt is not null;
        }

        async Task Probe()
        {
            try
            {
                probeError = null;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(TimeSpan.FromSeconds(12));
                await EnsureInstance(false, limit.Token);
                var probe = await ProbeLocal(selection.Target with { IncludeResidents = true }, limit.Token);
                model = probe.Models.FirstOrDefault(x => x.Model.Name == selection.Model);
                resident = probe.Residents?.FirstOrDefault(x => x.Name == selection.Model);
            }
            catch (ServiceError e) { probeError = e.Message; }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { probeError = "timeout"; }
            catch (Exception e) when (e is IOException or HttpRequestException or System.Text.Json.JsonException)
            { probeError = "provider_unavailable"; }
        }

        dialog.Opened += async (_, _) =>
        {
            try
            {
                var probe = Probe();
                hardware = await Task.Run(() => PcHardware.Read(token), token);
                if (!token.IsCancellationRequested) Render();
                await probe;
                probing = false;
                if (!token.IsCancellationRequested) Render();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        };
        run.Click += async (_, _) =>
        {
            if (attempt is not null || active is not null || localAiWork is not null || selection.Model is not string name) return;
            using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(request.Token, deadline.Token);
            attempt = localAiWork = request;
            power = PcHardware.Power();
            var testedPower = power;
            var at = DateTimeOffset.Now;
            var state = "Essai terminé";
            string? error = null;
            LocalReply? result = null;
            double? first = null;
            output.Text = "";
            Render();
            trialRobots.Add(rotation);
            using var animation = AnimateResponse();
            try
            {
                result = await TestLocalReply(selection.Target, name, Ui.T("Réponds uniquement : test local réussi."),
                    bounded.Token, selection.Context, selection.Thinking, selection.Language, selection.Temperature, 128,
                    (text, ms) =>
                    {
                        first = ms;
                        if (token.IsCancellationRequested) return;
                        output.Text = text;
                        output.IsVisible = ms is not null;
                    });
                if (result.FirstMs is null || result.Metrics?.LoadMs is null || result.Metrics.TokensPerSecond is null)
                    state = "Mesures partielles";
            }
            catch (OperationCanceledException)
            {
                state = deadline.IsCancellationRequested ? "Essai échoué" : "Essai interrompu";
                error = deadline.IsCancellationRequested ? "trial_timeout" : null;
            }
            catch (ServiceError e)
            {
                state = e.Message == "cancelled" ? "Essai interrompu" : "Essai échoué";
                error = e.Message == "timeout" ? "trial_timeout" : e.Message;
            }
            catch (Exception e) when (e is IOException or HttpRequestException or System.Text.Json.JsonException)
            { state = "Essai échoué"; error = "provider_protocol"; }
            finally
            {
                trialRobots.Remove(rotation);
                lastPcTrial = new(selection, testedPower, at,
                    result ?? (first is not null ? new("", first, null, null) : null), state, error);
                attempt = localAiWork = null;
                if (!token.IsCancellationRequested)
                {
                    power = PcHardware.Power();
                    probing = true;
                    Render();
                    try { await Probe(); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                    probing = false;
                    if (!token.IsCancellationRequested) Render();
                }
            }
        };
        cancel.Click += (_, _) => attempt?.Cancel();
        close.Click += (_, _) => dialog.Close();
        choose.Click += (_, _) =>
        {
            dialog.Close();
            Avalonia.Threading.Dispatcher.UIThread.Post(() => selector.Focus());
        };
        dialog.Closed += (_, _) => closed.Cancel();
        Render();
        await dialog.ShowDialog(owner);
    }
}
