using System.Runtime.InteropServices;
using System.Diagnostics;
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
    private Window? aboutWindow;

    private Control StudioSettings()
    {
        var clear = Action("Effacer le brouillon");
        var diagnostic = Action("Diagnostic");
        diagnostic.Click += async (_, _) => await ShowDiagnostic(this);
        clear.Click += (_, _) => compose.Text = "";
        var options = StudioOptions.Load();
        var draft = new CheckBox { Content = Ui.T("Conserver un brouillon local pour récupération"), IsChecked = options.Draft };
        var save = Action("Appliquer");
        ActionCaption(save, "Appliquer");
        ActionCaption(clear, "Effacer le brouillon");
        ActionCaption(diagnostic, "Diagnostic");
        save.Click += (_, _) =>
        {
            try
            {
                options = StudioOptions.Load() with { Draft = draft.IsChecked == true };
                options.Save();
                if (options.Draft) SaveDraft();
                else { draftTimer.Stop(); LocalSession.Current?.DisableDrafts(); }
                operationStatus.Text = Ui.T("Préférences techniques enregistrées.");
            }
            catch (Exception e) when (LocalSession.StorageError(e)) { operationStatus.Text = Ui.T("Impossible d’enregistrer les préférences."); }
        };
        return Panel(Vertical(8, Label("Récupération et diagnostics", 19, true), draft,
            Label("Cette option conserve la saisie en clair sur cet ordinateur, séparément des diagnostics.", 13),
            Wrap(save, clear, diagnostic)));
    }

    private Window Dialog(string name, Control content, double width = 560, double height = 590, bool scroll = true)
    {
        var padded = new Border { Padding = new Thickness(20), Child = content };
        var screen = Screens.ScreenFromWindow(this);
        var dialog = new Window
        {
            Title = Ui.T(name), Icon = BrandIcon.Value,
            Width = screen is null ? width : Math.Min(width, screen.WorkingArea.Width / screen.Scaling - 24),
            Height = screen is null ? height : Math.Min(height, screen.WorkingArea.Height / screen.Scaling - 32),
            MinWidth = 320, MinHeight = 260,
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

    private async Task ShowAbout(Control trigger)
    {
        if (aboutWindow is { } current)
        {
            current.Activate();
            return;
        }
        var logo = new Image { Source = BrandBitmap.Value, Width = 128, Height = 128,
            Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
        var product = ProductBuild.Current;
        var unknown = Ui.T("Non disponible");
        var version = Ui.F("Version du produit : {0}", product.Version ?? unknown) + "\n" +
            Ui.F("Commit : {0}", product.Commit ?? unknown) + "\n" +
            Ui.F("Compilation (UTC) : {0}", product.BuiltAtUtc?.ToString("g", Ui.Culture) ?? unknown) + "\n" +
            Ui.F("Runtime : {0}", RuntimeInformation.FrameworkDescription);
        var showVersion = Action("Version");
        var licenses = Action("Licences");
        var diagnostics = Action("Diagnostic");
        var repository = Action("Dépôt officiel");
        var close = Action("Fermer");
        var links = Wrap(showVersion, licenses, diagnostics, repository);
        links.HorizontalAlignment = HorizontalAlignment.Center;
        var status = Centered("", 14, color: Muted);
        var body = Vertical(14, logo,
            Vertical(3, Centered("OpenDarkAI Studio", 28, true),
                Centered(Ui.F("Version {0}", product.Version ?? unknown), 14, color: Muted)),
            Centered("Votre atelier d’IA locale", appearance.ReadingSize),
            Vertical(4, Centered(Ui.F("Offert par {0}", "Le Sire De Grave"), appearance.ReadingSize, true),
                Centered("Avec l’aide de l’IA · ChatGPT", appearance.ReadingSize, color: Muted)),
            new Border { Height = 1, Background = Line, Margin = new Thickness(0, 2) }, links, status);
        var layout = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        layout.Children.Add(new ScrollViewer { Content = body });
        Put(layout, close, 1);
        close.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var (button, caption) in new[] { (showVersion, "Version"), (licenses, "Licences"),
                     (diagnostics, "Diagnostic"), (repository, "Dépôt officiel"), (close, "Fermer") })
        {
            ActionCaption(button, caption);
            if (button != close) button.Classes.Add("navigation");
        }
        var dialog = Dialog("À propos", layout, 510, 515, scroll: false);
        aboutWindow = dialog;
        dialog.Opened += (_, _) => close.Focus();
        showVersion.Click += async (_, _) => await ShowDetail(dialog, "Version", version, "Copier les informations de version");
        licenses.Click += async (_, _) => await ShowDetail(dialog, "Licences",
            Ui.T("Licence du projet Studio : non déclarée.") + "\nAvalonia 12.1.1 · MIT");
        diagnostics.Click += async (_, _) => await ShowDiagnostic(dialog);
        repository.Click += (_, _) =>
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo("https://github.com/LeSireDeGrave/OpenDarkAI-Studio")
                    { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception) { status.Text = Ui.T("Impossible d’ouvrir le site officiel."); }
        };
        close.Click += (_, _) => dialog.Close();
        try { await dialog.ShowDialog(this); }
        finally
        {
            aboutWindow = null;
            if (!shuttingDown) trigger.Focus();
        }

        static TextBlock Centered(string text, double size, bool strong = false, IBrush? color = null)
        {
            var label = Label(text, size, strong, color);
            label.TextAlignment = TextAlignment.Center;
            return label;
        }
    }

    private async Task ShowDetail(Window owner, string title, string content, string? copyLabel = null, bool export = false)
    {
        var preview = Multi(title, "", true);
        preview.Text = content;
        preview.FontSize = appearance.ReadingSize;
        var close = Action("Fermer");
        var copy = Action(copyLabel ?? "Copier", true);
        var save = Action("Enregistrer");
        var state = Label("");
        ActionCaption(close, "Fermer");
        ActionCaption(copy, copyLabel ?? "Copier");
        ActionCaption(save, "Enregistrer");
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10 };
        layout.Children.Add(Label(title, 23, true));
        Put(layout, preview, 1);
        Put(layout, Vertical(4, Wrap(copy, save, close), state), 2);
        var dialog = Dialog(title, layout, 650, 540, scroll: false);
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
