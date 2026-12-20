using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Studio;

internal sealed partial class StudioWindow
{
    private Image? programmingIllustration;
    private static readonly Lazy<WindowIcon> BrandIcon = new(() =>
    {
        using var asset = AssetLoader.Open(new Uri("avares://OpenDarkAI.Studio/Assets/opendarkai-studio.ico"));
        return new WindowIcon(asset);
    });

    internal static readonly Lazy<Bitmap> BrandBitmap = new(() =>
    {
        using var asset = AssetLoader.Open(new Uri("avares://OpenDarkAI.Studio/Assets/opendarkai-studio-logo.png"));
        return new Bitmap(asset);
    });

    private static readonly Lazy<Bitmap> MagicBitmap = new(() =>
    {
        using var asset = AssetLoader.Open(new Uri("avares://OpenDarkAI.Studio/Assets/premium-magic.png"));
        return new Bitmap(asset);
    });

    private static StackPanel Horizontal(params Control[] items)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var item in items) panel.Children.Add(item);
        return panel;
    }

    private static PathIcon Glyph(string path, double size = 17) => new()
    {
        Data = Geometry.Parse("F0 " + path), Width = size, Height = size,
        Foreground = NightTheme.Brush("Muted"), VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false, Focusable = false
    };

    private Control AiRobot(double size)
    {
        var icon = Glyph("M10,1 H14 V4 H13 V7 H20 V10 H22 V17 H20 V21 H4 V17 H2 V10 H4 V7 H11 V4 H10 Z " +
            "M6,9 V19 H18 V9 Z M8,11 H10 V13 H8 Z M14,11 H16 V13 H14 Z M9,16 H15 V17 H9 Z", size);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        aiDecorations.Add(icon);
        return icon;
    }

    private void ApplyAppearance()
    {
        foreach (var item in aiDecorations) item.IsVisible = appearance.AiDecorations;
        if (programmingIllustration is not null)
            programmingIllustration.IsVisible = appearance.AiDecorations && ReferenceEquals(pages.Content, navigation["Programmation"].View);
        foreach (var label in toolCaptions) label.IsVisible = appearance.ActionLabels;
        UpdateRobot();
        foreach (var box in new[] { transcript, compose, answer, original, thoughts, documentInput, sourceText, query })
            box.FontSize = appearance.ReadingSize;
        docItems.FontSize = citationList.FontSize = appearance.ReadingSize;
        RenderMarkdown();
        UpdateProgrammingAppearance();
        // Keep comparison and reflection panes readable without changing Windows scaling.
        original.Height = thoughts.Height = Math.Max(88, appearance.ReadingSize * 5.2);
    }

    private async Task ShowAppearance()
    {
        var size = new NumericUpDown
        {
            Minimum = 16, Maximum = 22, Increment = 2,
            Value = appearance.ReadingSize, FormatString = "0", Width = 150,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(size, Ui.T("Taille de lecture en DIP"));
        var decorations = new CheckBox { Content = Ui.T("Afficher les décorations IA"), IsChecked = appearance.AiDecorations };
        var labels = Select("Présentation des outils de texte", Ui.T("Icônes et intitulés"), Ui.T("Icônes seules"));
        labels.SelectedIndex = appearance.ActionLabels ? 0 : 1;
        var animation = new CheckBox { Content = Ui.T("Animer le robot pendant les réponses"), IsChecked = appearance.AnimateRobot };
        var apply = Action("Appliquer", true);
        var cancel = Action("Fermer");
        var dialog = new Window
        {
            Title = Ui.T("Apparence de Studio"), Icon = BrandIcon.Value, Width = 520, Height = 420, CanResize = false,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            RequestedThemeVariant = ThemeVariant.Dark, Background = Canvas, Foreground = Ink,
            FontFamily = FontFamily
        };
        var body = Vertical(10, Label("Bleu nuit", 24, true), Label("Taille de lecture et de saisie (16 à 22 DIP)"),
            size, decorations, Label("Présentation des outils de texte"), labels, animation, Wrap(apply, cancel));
        dialog.Content = new Border { Padding = new Thickness(22), Child = new ScrollViewer { Content = body } };
        apply.Click += (_, _) =>
        {
            appearance = new Appearance(ReadingSize: (int)(size.Value ?? 16),
                AiDecorations: decorations.IsChecked == true, ActionLabels: labels.SelectedIndex == 0,
                AnimateRobot: animation.IsChecked == true);
            ApplyAppearance();
            operationStatus.Text = appearance.Save() ? Ui.T("Préférences d’apparence enregistrées.") :
                Ui.T("Impossible d’enregistrer les préférences d’apparence.");
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => size.Focus();
        await dialog.ShowDialog(this);
    }

    private static IBrush StatusBrush(string? text)
    {
        if (text is null) return Ink;
        if (text.Contains("indisponible", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("impossible", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("échoué", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("invalide", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("hors des limites", StringComparison.OrdinalIgnoreCase))
            return NightTheme.Brush("Error");
        if (text.Contains("à relire", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("contradictoires", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("expiré", StringComparison.OrdinalIgnoreCase))
            return NightTheme.Brush("Warning");
        if (text.Contains("enregistrées", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("copiée", StringComparison.OrdinalIgnoreCase) ||
            text == Ui.T("Réponse terminée."))
            return NightTheme.Brush("Success");
        return Ink;
    }
}
