using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Studio;

internal sealed partial class StudioWindow
{
    private readonly DispatcherTimer draftTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    private Control StudioSettings()
    {
        var clear = Action("Effacer le brouillon");
        var diagnostic = Action("Diagnostic");
        diagnostic.Click += async (_, _) => await ShowDiagnostic(this);
        clear.Click += (_, _) => compose.Text = "";
        var options = StudioOptions.Load();
        var locale = Select("Langue de l’interface", Ui.Languages.Select(Ui.Name).ToArray());
        locale.SelectedIndex = Math.Max(0, Array.IndexOf(Ui.Languages, options.Language));
        var draft = new CheckBox { Content = Ui.T("Conserver un brouillon local pour récupération"), IsChecked = options.Draft };
        var save = Action("Appliquer");
        save.Click += (_, _) =>
        {
            try
            {
                options = new StudioOptions(Ui.Languages[Math.Max(0, locale.SelectedIndex)], draft.IsChecked == true);
                options.Save();
                if (options.Draft) SaveDraft();
                else { draftTimer.Stop(); LocalSession.Current?.DisableDrafts(); }
                operationStatus.Text = Ui.T("Préférences enregistrées. La langue d’interface sera appliquée au prochain lancement.");
            }
            catch (Exception e) when (LocalSession.StorageError(e)) { operationStatus.Text = Ui.T("Impossible d’enregistrer les préférences."); }
        };
        return Panel(Vertical(8, Label("Récupération et diagnostics", 19, true), Label("Langue de l’interface"), locale, draft,
            Label("Cette option conserve la saisie en clair sur cet ordinateur, séparément des diagnostics.", 13),
            Wrap(save, clear, diagnostic)));
    }

    private Window Dialog(string name, Control content, double width = 560, double height = 590, bool scroll = true)
    {
        var padded = new Border { Padding = new Thickness(22), Child = content };
        var dialog = new Window
        {
            Title = Ui.T(name), Icon = BrandIcon.Value, Width = width, Height = height, MinHeight = 340,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Canvas, Foreground = Ink, FontFamily = FontFamily,
            Content = scroll ? new ScrollViewer { Content = padded } : padded
        };
        dialog.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            dialog.Close();
        }, RoutingStrategies.Tunnel);
        return dialog;
    }

    private async Task ShowAbout()
    {
        var logo = new Image { Source = BrandBitmap.Value, Width = 96, Height = 96, Stretch = Stretch.Uniform };
        var credits = Ui.F("Offert par {0}", "Le Sire De Grave") + "\n" + Ui.T("Créé avec l’aide de l’IA · ChatGPT");
        var product = ProductBuild.Current;
        var unknown = Ui.T("Non disponible");
        var version = Ui.F("Version du produit : {0}", product.Version ?? unknown) + "\n" +
            Ui.F("Commit : {0}", product.Commit ?? unknown) + "\n" +
            Ui.F("Compilation (UTC) : {0}", product.BuiltAtUtc?.ToString("g", Ui.Culture) ?? unknown) + "\n" +
            Ui.F("Runtime : {0}", RuntimeInformation.FrameworkDescription);
        var buttons = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("Auto,Auto") };
        var locale = Select("Langue de l’interface", Ui.Languages.Select(Ui.Name).ToArray());
        locale.SelectedIndex = Math.Max(0, Array.IndexOf(Ui.Languages, StudioOptions.Load().Language));
        var languageStatus = Label("");
        locale.SelectionChanged += (_, _) =>
        {
            if (locale.SelectedIndex < 0) return;
            try
            {
                var options = StudioOptions.Load() with { Language = Ui.Languages[locale.SelectedIndex] };
                options.Save();
                languageStatus.Text = Ui.T("Préférences enregistrées. La langue d’interface sera appliquée au prochain lancement.");
            }
            catch (Exception e) when (LocalSession.StorageError(e))
            { languageStatus.Text = Ui.T("Impossible d’enregistrer les préférences."); }
        };
        var footer = new Grid { ColumnDefinitions = new("*,Auto") };
        footer.Children.Add(Label("Bleu nuit", 14, false, Muted));
        Put(footer, locale, 0, 1);
        var body = Vertical(14, Label("À propos", 25, true),
            Horizontal(logo, Vertical(3, Label("OpenDarkAI Studio", 24, true), Label("Votre assistant local"))),
            Label(credits, appearance.ReadingSize), buttons,
            new Border { Height = 1, Background = Line }, footer, languageStatus);
        var dialog = Dialog("À propos", body);
        Add("Version", 0, 0,
            () => ShowDetail(dialog, "Version", version, "Copier les informations de version"));
        Add("Crédits", 0, 1,
            () => ShowDetail(dialog, "Crédits", credits + "\n" + Ui.T("Conçu et développé avec l’aide de l’intelligence artificielle — ChatGPT")));
        Add("Licences", 1, 0,
            () => ShowDetail(dialog, "Licences", Ui.T("Licence du projet Studio : non déclarée.") + "\nAvalonia 12.1.1 · MIT"));
        Add("Diagnostic", 1, 1,
            () => ShowDiagnostic(dialog));
        await dialog.ShowDialog(this);

        void Add(string caption, int row, int column, Func<Task> click)
        {
            var button = Action(caption);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Margin = new Thickness(4);
            button.MinHeight = 64;
            button.Click += async (_, _) => await click();
            Put(buttons, button, row, column);
        }
    }

    private async Task ShowDetail(Window owner, string title, string content, string? copyLabel = null, bool export = false)
    {
        var preview = Multi(title, "", true);
        preview.Text = content;
        preview.FontSize = appearance.ReadingSize;
        preview.Height = 270;
        var close = Action("Fermer");
        var copy = Action(copyLabel ?? "Copier", true);
        var save = Action("Enregistrer");
        var state = Label("");
        var dialog = Dialog(title, Vertical(10, Label(title, 23, true), preview, Wrap(copy, save, close), state), 650, 540);
        copy.IsVisible = copyLabel is not null || export;
        save.IsVisible = export;
        close.Click += (_, _) => dialog.Close();
        copy.Click += async (_, _) =>
        {
            try
            {
                if (dialog.Clipboard is { } clipboard)
                {
                    await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, content);
                    state.Text = Ui.T("Copié dans le presse-papiers.");
                }
            }
            catch (Exception) { state.Text = Ui.T("Presse-papiers indisponible."); }
        };
        save.Click += async (_, _) =>
        {
            try
            {
                var file = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                { Title = Ui.T("Enregistrer le diagnostic"), SuggestedFileName = "studio-diagnostic.json", DefaultExtension = "json" });
                if (file is null) return;
                await using var target = await file.OpenWriteAsync();
                target.SetLength(0);
                await target.WriteAsync(System.Text.Encoding.UTF8.GetBytes(content));
                state.Text = Ui.T("Diagnostic enregistré.");
            }
            catch (Exception e) when (LocalSession.StorageError(e) || e is NotSupportedException)
            { state.Text = Ui.T("Impossible d’enregistrer le diagnostic."); }
        };
        await dialog.ShowDialog(owner);
    }

    private Task ShowDiagnostic(Window owner)
    {
        var report = LocalSession.LatestReport();
        return ShowDetail(owner, "Diagnostic", report ?? Ui.T("Aucun rapport de plantage disponible."), export: report is not null);
    }

    private void InitDraft()
    {
        draftTimer.Tick += (_, _) => { draftTimer.Stop(); SaveDraft(); };
        compose.TextChanged += (_, _) =>
        {
            draftTimer.Stop();
            if (compose.Text is not { Length: > 0 }) ClearDraft();
            else draftTimer.Start();
        };
    }

    private void ClearDraft()
    {
        draftTimer.Stop();
        try { LocalSession.Current?.ClearDraft(); }
        catch (Exception e) when (LocalSession.StorageError(e)) { operationStatus.Text = Ui.T("Brouillon local inaccessible."); }
    }

    private void SaveDraft()
    {
        if (!StudioOptions.Load().Draft) return;
        try
        {
            if (LocalSession.Current?.Draft(compose.Text ?? "") != true)
                operationStatus.Text = Ui.T("Brouillon non enregistré : stockage indisponible ou limite de 128 Kio dépassée.");
        }
        catch (Exception e) when (LocalSession.StorageError(e)) { operationStatus.Text = Ui.T("Brouillon local inaccessible."); }
    }

    private async Task RecoverDraft()
    {
        var session = LocalSession.Current;
        if (session is null || (!session.Interrupted && session.PendingDrafts.Count == 0)) return;
        var path = session.PendingDrafts.FirstOrDefault();
        var text = path is null ? null : session.ReadDraft(path);
        var restore = Action("Restaurer", true);
        var discard = Action("Supprimer");
        var close = Action("Fermer");
        var diagnostic = Action("Diagnostic");
        var dialog = Dialog("Session interrompue", Vertical(10,
            Label("Session interrompue", 23, true),
            Label(session.InterruptionReason == "fatal" ? "Exception fatale" : "Cause inconnue"),
            Label("Une requête interrompue a pu être exécutée. Aucun envoi automatique."),
            Wrap(restore, discard, diagnostic, close)), 560, 370);
        restore.IsVisible = discard.IsVisible = text is not null;
        restore.Click += (_, _) =>
        {
            try
            {
                if (!StudioOptions.Load().Draft || !session.Draft(text!)) return;
                compose.Text = text;
                session.RemoveDraft(path!);
                dialog.Close();
            }
            catch (Exception e) when (LocalSession.StorageError(e)) { operationStatus.Text = Ui.T("Brouillon local inaccessible."); }
        };
        discard.Click += (_, _) =>
        {
            try { session.RemoveDraft(path!); dialog.Close(); }
            catch (Exception e) when (LocalSession.StorageError(e)) { operationStatus.Text = Ui.T("Brouillon local inaccessible."); }
        };
        diagnostic.Click += async (_, _) => await ShowDiagnostic(dialog);
        close.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(this);
    }
}
