using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Studio;

internal sealed record Appearance(string Theme = "Bleu nuit", int ReadingSize = 16, bool AiDecorations = true,
    bool ActionLabels = true, bool AnimateRobot = true)
{
    private static string FilePath => Path.Combine(StudioOptions.Root, "appearance.json");

    public static Appearance Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Appearance>(File.ReadAllText(FilePath)) is { } saved)
                return saved with { Theme = "Bleu nuit", ReadingSize = Math.Clamp(saved.ReadingSize, 16, 22) };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

internal static class NightTheme
{
    internal static readonly Dictionary<string, string> Colors = new()
    {
        ["Canvas"] = "#0B1522", ["Rail"] = "#101D2D", ["Surface"] = "#132338",
        ["Raised"] = "#182C43", ["Line"] = "#2B435D", ["Field"] = "#526C88",
        ["Ink"] = "#ECF3FD", ["Muted"] = "#AAC0D7", ["Focus"] = "#9DD4FF",
        ["Primary"] = "#90C9F5", ["PrimaryText"] = "#102438", ["Hover"] = "#233E57",
        ["Pressed"] = "#2C4E6F", ["Selection"] = "#23445F", ["DisabledInk"] = "#8296B0",
        ["Error"] = "#FDA6AD", ["Warning"] = "#FFD275", ["Success"] = "#9CDFB7"
    };

    internal static IBrush Brush(string key) => (IBrush)Application.Current!.Resources["Studio." + key]!;
    private static Color Shade(string key) => Color.Parse(Colors[key]);

    internal static void Install(Application app)
    {
        foreach (var (key, value) in Colors)
            app.Resources["Studio." + key] = new SolidColorBrush(Color.Parse(value));
        var theme = new FluentTheme();
        theme.Palettes[ThemeVariant.Dark] = new ColorPaletteResources
        {
            Accent = Shade("Pressed"), BaseHigh = Shade("Ink"), BaseMediumHigh = Shade("Muted"),
            BaseMedium = Shade("Muted"), BaseMediumLow = Shade("Field"), BaseLow = Shade("Line"),
            ChromeLow = Shade("Canvas"), ChromeMediumLow = Shade("Surface"), ChromeMedium = Shade("Raised"),
            ChromeHigh = Shade("Hover"), ChromeGray = Shade("Field"), ChromeAltLow = Shade("Canvas"),
            ListLow = Shade("Hover"), ListMedium = Shade("Selection"), ErrorText = Shade("Error")
        };
        app.Styles.Add(theme);

        // Brushes consumed by the Fluent templates, including popup and contextual surfaces.
        var resources = new Dictionary<string, string>
        {
            ["TextControlForeground"] = "Ink", ["TextControlForegroundPointerOver"] = "Ink",
            ["TextControlForegroundFocused"] = "Ink", ["TextControlForegroundDisabled"] = "DisabledInk",
            ["TextControlBackground"] = "Surface", ["TextControlBackgroundPointerOver"] = "Raised",
            ["TextControlBackgroundFocused"] = "Surface", ["TextControlBackgroundDisabled"] = "Canvas",
            ["TextControlBorderBrush"] = "Field", ["TextControlBorderBrushPointerOver"] = "Focus",
            ["TextControlBorderBrushFocused"] = "Focus", ["TextControlBorderBrushDisabled"] = "Line",
            ["TextControlPlaceholderForeground"] = "Muted", ["TextControlPlaceholderForegroundPointerOver"] = "Muted",
            ["TextControlPlaceholderForegroundFocused"] = "Muted", ["TextControlSelectionHighlightColor"] = "Selection",
            ["ControlFillColorDefaultBrush"] = "Raised", ["ControlFillColorSecondaryBrush"] = "Hover",
            ["ControlFillColorTertiaryBrush"] = "Pressed", ["ControlStrongStrokeColorDefaultBrush"] = "Field",
            ["LayerFillColorDefaultBrush"] = "Raised", ["SolidBackgroundFillColorBaseBrush"] = "Canvas",
            ["SolidBackgroundFillColorSecondaryBrush"] = "Raised", ["FlyoutPresenterBackground"] = "Raised",
            ["MenuFlyoutPresenterBackground"] = "Raised", ["ComboBoxDropDownBackground"] = "Raised",
            ["ToolTipBackground"] = "Raised", ["ToolTipForeground"] = "Ink",
            ["SystemControlFocusVisualPrimaryBrush"] = "Focus", ["SystemControlFocusVisualSecondaryBrush"] = "Canvas",
            ["ScrollBarThumbFill"] = "Field", ["ScrollBarThumbFillPointerOver"] = "Focus"
        };
        foreach (var (key, value) in resources)
            app.Resources[key] = Brush(value);

        ButtonState(app, "action", ":pointerover", "Hover", "Ink");
        ButtonState(app, "action", ":pressed", "Pressed", "Ink");
        ButtonState(app, "primary", ":pointerover", "Focus", "PrimaryText");
        ButtonState(app, "primary", ":pressed", "Muted", "PrimaryText");
        ButtonState(app, "action", ":disabled", "Canvas", "DisabledInk");
        var focus = new Style(s => s.OfType<Button>().Class("action").Class(":focus-visible").Template().OfType<ContentPresenter>());
        focus.Setters.Add(new Setter(ContentPresenter.BorderBrushProperty, Brush("Focus")));
        app.Styles.Add(focus);
        var navigation = new Style(s => s.OfType<Button>().Class("navigation").Template().OfType<ContentPresenter>());
        navigation.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent));
        navigation.Setters.Add(new Setter(ContentPresenter.BorderBrushProperty, Brushes.Transparent));
        app.Styles.Add(navigation);
        ButtonState(app, "navigation", ":pointerover", "Hover", "Ink");
        var current = new Style(s => s.OfType<Button>().Class("current").Template().OfType<ContentPresenter>());
        current.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, Brush("Selection")));
        current.Setters.Add(new Setter(ContentPresenter.BorderBrushProperty, Brush("Field")));
        app.Styles.Add(current);
        var navFocus = new Style(s => s.OfType<Button>().Class("navigation").Class(":focus-visible").Template().OfType<ContentPresenter>());
        navFocus.Setters.Add(new Setter(ContentPresenter.BorderBrushProperty, Brush("Focus")));
        app.Styles.Add(navFocus);
        var splitter = new Style(s => s.OfType<GridSplitter>().Class("workspace-splitter").Class(":pointerover"));
        splitter.Setters.Add(new Setter(GridSplitter.BackgroundProperty, Brush("Field")));
        app.Styles.Add(splitter);
        var splitterFocus = new Style(s => s.OfType<GridSplitter>().Class("workspace-splitter").Class(":focus-visible"));
        splitterFocus.Setters.Add(new Setter(GridSplitter.BackgroundProperty, Brush("Focus")));
        app.Styles.Add(splitterFocus);
        var selected = new Style(s => s.OfType<ListBoxItem>().Class(":selected"));
        selected.Setters.Add(new Setter(ListBoxItem.BorderBrushProperty, Brush("Focus")));
        selected.Setters.Add(new Setter(ListBoxItem.BorderThicknessProperty, new Thickness(1)));
        app.Styles.Add(selected);
        var selectedFill = new Style(s => s.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>());
        selectedFill.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, Brush("Selection")));
        selectedFill.Setters.Add(new Setter(ContentPresenter.ForegroundProperty, Brush("Ink")));
        app.Styles.Add(selectedFill);
    }

    private static void ButtonState(Application app, string @class, string state, string background, string foreground)
    {
        var style = new Style(s => s.OfType<Button>().Class(@class).Class(state).Template().OfType<ContentPresenter>());
        style.Setters.Add(new Setter(ContentPresenter.BackgroundProperty, Brush(background)));
        style.Setters.Add(new Setter(ContentPresenter.ForegroundProperty, Brush(foreground)));
        app.Styles.Add(style);
    }
}
