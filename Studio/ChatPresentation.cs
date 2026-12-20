using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Odai;

namespace Studio;

internal static class ChatInput
{
    internal const string Hint = "Entrée pour envoyer · Maj + Entrée pour une nouvelle ligne";

    internal static void Attach(TextBox box, Func<bool> enabled, Func<Task> send)
    {
        var held = false;
        box.AddHandler(InputElement.KeyUpEvent, (_, e) =>
        {
            if (e.Key == Key.Enter) held = false;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        box.LostFocus += (_, _) => held = false;
        box.AddHandler(InputElement.KeyDownEvent, async (_, e) =>
        {
            if (e.Key != Key.Enter || !enabled() ||
                (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta)) != 0)
                return;
            if (box.GetVisualDescendants().OfType<TextPresenter>().Any(p => !string.IsNullOrEmpty(p.PreeditText)))
                return;
            e.Handled = true;
            if (held || box.IsReadOnly) return;
            held = true;
            await send();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
    }

    internal static Control Edges(Func<ScrollViewer?> viewer)
    {
        var top = new Button { Content = Ui.T("↑ Début"), MinHeight = 32 };
        var bottom = new Button { Content = Ui.T("↓ Fin"), MinHeight = 32 };
        ToolTip.SetTip(top, Ui.T("↑ Début"));
        ToolTip.SetTip(bottom, Ui.T("↓ Fin"));
        top.Click += (_, _) =>
        {
            if (viewer() is MarkdownView markdown) markdown.GoToStart();
            else viewer()?.ScrollToHome();
        };
        bottom.Click += (_, _) =>
        {
            if (viewer() is MarkdownView markdown) markdown.GoToEnd();
            else viewer()?.ScrollToEnd();
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { top, bottom } };
        panel.LayoutUpdated += (_, _) =>
        {
            var scroll = viewer();
            top.IsEnabled = scroll is not null && scroll.Offset.Y > 1;
            bottom.IsEnabled = scroll is not null && scroll.Offset.Y < scroll.Extent.Height - scroll.Viewport.Height - 1;
        };
        return panel;
    }

    internal static ScrollViewer? Scroller(TextBox box) =>
        box.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();

    internal static Control VerticalEdges(MarkdownView viewer)
    {
        var top = new Button { Content = "↑", Width = 36, Height = 38, FontSize = 21, HorizontalAlignment = HorizontalAlignment.Center };
        var bottom = new Button { Content = "↓", Width = 36, Height = 38, FontSize = 21, HorizontalAlignment = HorizontalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(top, Ui.T("↑ Début"));
        Avalonia.Automation.AutomationProperties.SetName(bottom, Ui.T("↓ Fin"));
        ToolTip.SetTip(top, Ui.T("↑ Début"));
        ToolTip.SetTip(bottom, Ui.T("↓ Fin"));
        top.Click += (_, _) => viewer.GoToStart();
        bottom.Click += (_, _) => viewer.GoToEnd();
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new Thickness(4, 12, 0, 12) };
        grid.Children.Add(top);
        Grid.SetRow(bottom, 2);
        grid.Children.Add(bottom);
        grid.LayoutUpdated += (_, _) =>
        {
            top.IsEnabled = viewer.Offset.Y > 1;
            bottom.IsEnabled = viewer.Offset.Y < viewer.Extent.Height - viewer.Viewport.Height - 1;
        };
        return grid;
    }
}

internal sealed record ChatBudget(int Context, int Output)
{
    // Conservative character budget, including room for framing and instructions.
    internal int InputCharacters => Math.Max(0, (Context - Output - 400) * 2);
    internal static ChatBudget For(int context, int? verifiedContext = null, bool tools = false, int inputLength = 0)
    {
        if (verifiedContext is > 0) context = Math.Min(context, verifiedContext.Value);
        var maximum = Math.Min(4096, tools ? context / 3 : context / 2);
        var available = Math.Max(1, context - 400 - (inputLength + 1) / 2);
        return new(context, Math.Min(maximum, available));
    }

    internal Message[] Select(IEnumerable<Message> history, string input, out bool partial)
    {
        var remaining = InputCharacters - input.Length;
        if (remaining < 0) throw new ServiceError("invalid_chat");
        var selected = new List<Message>();
        var all = history.ToArray();
        for (var i = all.Length - 1; i >= 1 && selected.Count < 30; i -= 2)
        {
            var size = all[i].Content.Length + all[i - 1].Content.Length + 48;
            if (size > remaining) break;
            selected.InsertRange(0, [all[i - 1], all[i]]);
            remaining -= size;
        }
        partial = selected.Count != all.Length;
        if (partial && remaining > 240)
        {
            var excerpts = all.Take(all.Length - selected.Count)
                .SelectMany(m => m.Content.Split('\n'))
                .Where(line => Regex.IsMatch(line, @"\b(décision|decision|choix|chosen|requirement|entscheidung|decisión|decisione)\b", RegexOptions.IgnoreCase))
                .TakeLast(6);
            var summary = string.Join("\n", excerpts);
            if (summary.Length > 0)
            {
                var heading = Ui.T("Extraits des décisions précédentes (historique partiel)") + "\n";
                var length = Math.Min(summary.Length, remaining - heading.Length - 20);
                if (length > 0) input = heading + summary[..length] + "\n\n" + input;
            }
        }
        selected.Add(new("user", input));
        return [.. selected];
    }
}

internal sealed class MarkdownView : ScrollViewer
{
    internal bool PremiumPresentation { get; init; } = true;
    protected override Type StyleKeyOverride => typeof(ScrollViewer);
    private readonly StackPanel blocks = new() { Spacing = 9, Margin = new Thickness(10) };
    private readonly List<Part> rendered = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private string pending = "";
    private double textSize = 16;
    private List<Part>? conversationPrefix;
    private bool updating;
    private bool following = true;
    private long scrollIntent;
    private sealed record Part(string Kind, string Text, string Language = "", string? FileName = null, bool Complete = true,
        string? Time = null);
    private sealed class AssistantCard(StackPanel body, TextBlock timestamp)
    {
        internal StackPanel Body = body;
        internal TextBlock Timestamp = timestamp;
        internal List<Part> Parts = [];
    }
    internal sealed record CodeSnippet(string Text, string Language, string FileName, bool Complete);
    internal event Action<double>? Rendered;
    internal event Action<string>? ActionStatus;

    internal MarkdownView()
    {
        Content = blocks;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        ClipToBounds = true;
        Background = NightTheme.Brush("Raised");
        timer.Tick += (_, _) => { timer.Stop(); Render(); };
        ScrollChanged += (_, e) =>
        {
            if (Math.Abs(e.ExtentDelta.Y) > 0.1 || Math.Abs(e.ViewportDelta.Y) > 0.1)
            {
                if (following) Dispatcher.UIThread.Post(() => { if (following) ScrollToEnd(); }, DispatcherPriority.Background);
            }
            else if (!updating && Math.Abs(e.OffsetDelta.Y) > 0.1)
            {
                following = Offset.Y >= Extent.Height - Viewport.Height - 12;
                scrollIntent++;
            }
        };
        AddHandler(InputElement.PointerWheelChangedEvent, (_, e) =>
        {
            if (e.Delta.Y > 0)
            {
                following = false;
                scrollIntent++;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (e.Source is Visual visual &&
                (visual is ScrollBar { Orientation: Orientation.Vertical } ||
                 visual.GetVisualAncestors().OfType<ScrollBar>().Any(s => s.Orientation == Orientation.Vertical)))
            {
                following = false;
                scrollIntent++;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        DetachedFromVisualTree += (_, _) => { timer.Stop(); Render(); };
    }

    internal void GoToStart() { scrollIntent++; following = false; ScrollToHome(); }
    internal void GoToEnd() { scrollIntent++; following = true; ScrollToEnd(); }
    internal void RestorePosition(Vector offset, bool follow)
    {
        following = follow;
        var intent = ++scrollIntent;
        Dispatcher.UIThread.Post(() =>
        {
            if (intent != scrollIntent) return;
            if (follow) ScrollToEnd();
            else Offset = offset;
        }, DispatcherPriority.Background);
    }
    internal bool Following => following;

    internal void Update(string text, double size, bool immediate = false)
    {
        conversationPrefix = null;
        UpdateCore(text, size, immediate);
    }

    internal void SetConversation(IEnumerable<ProgrammingExchange> exchanges, string? pendingPrompt, double size)
    {
        conversationPrefix = [];
        foreach (var exchange in exchanges)
        {
            var time = exchange.At.ToLocalTime().ToString("t", Ui.Culture);
            conversationPrefix.Add(new("user", exchange.Prompt + (exchange.Attachments.Length == 0 ? "" :
                "\n\n" + Ui.T("Pièces jointes") + " · " + string.Join(" · ", exchange.Attachments)), Time: time));
            conversationPrefix.Add(new("assistant", exchange.Response, Complete: exchange.State == "stop", Time: time));
        }
        if (pendingPrompt is not null) conversationPrefix.Add(new("user", pendingPrompt, Time: DateTimeOffset.Now.ToString("t", Ui.Culture)));
        UpdateCore("", size, true);
    }

    internal void UpdateConversationResponse(string text, double size, bool immediate = false) => UpdateCore(text, size, immediate);

    private void UpdateCore(string text, double size, bool immediate)
    {
        if (textSize != size)
        {
            textSize = size;
            rendered.Clear();
            blocks.Children.Clear();
        }
        pending = text;
        if (immediate) { timer.Stop(); Render(); }
        else if (!timer.IsEnabled) timer.Start();
    }

    private void Render()
    {
        var clock = Stopwatch.StartNew();
        var parts = conversationPrefix is null ? Parse(pending) : string.IsNullOrEmpty(pending) ? [.. conversationPrefix] :
            conversationPrefix.Concat([new Part("assistant", pending, Time: conversationPrefix.LastOrDefault()?.Time)]).ToList();
        var common = 0;
        while (common < rendered.Count && common < parts.Count && rendered[common] == parts[common]) common++;
        if (common == rendered.Count && common == parts.Count) return;
        var position = Offset;
        var intent = scrollIntent;
        updating = true;
        if (common < rendered.Count && common < parts.Count && rendered[common].Kind == "assistant" &&
            parts[common].Kind == "assistant" && blocks.Children[common].Tag is AssistantCard card)
        {
            UpdateAssistantCard(card, parts[common]);
            rendered[common] = parts[common];
            common++;
        }
        while (rendered.Count > common)
        {
            rendered.RemoveAt(rendered.Count - 1);
            blocks.Children.RemoveAt(blocks.Children.Count - 1);
        }
        foreach (var part in parts.Skip(common))
        {
            rendered.Add(part);
            blocks.Children.Add(Build(part));
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (intent == scrollIntent)
            {
                if (following) ScrollToEnd();
                else Offset = position;
            }
            updating = false;
        }, DispatcherPriority.Background);
        Rendered?.Invoke(clock.Elapsed.TotalMilliseconds);
    }

    private static List<Part> Parse(string source)
    {
        var result = new List<Part>();
        var text = new StringBuilder();
        var code = new StringBuilder();
        string? fence = null;
        var language = "";
        string? filename = null;
        void Flush()
        {
            if (text.Length == 0) return;
            result.Add(new("text", text.ToString().TrimEnd('\r', '\n')));
            text.Clear();
        }
        foreach (Match line in Regex.Matches(source, @"[^\n]*\n|[^\n]+$"))
        {
            var raw = line.Value;
            var value = raw.TrimEnd('\r', '\n');
            var marker = Regex.Match(value, @"^\s{0,3}(`{3,}|~{3,})(.*)$");
            if (fence is not null)
            {
                if (marker.Success && marker.Groups[1].Value[0] == fence[0] &&
                    marker.Groups[1].Length >= fence.Length && string.IsNullOrWhiteSpace(marker.Groups[2].Value))
                {
                    var bodyText = code.ToString();
                    result.Add(new("code", bodyText, language, filename ?? FindFileName(bodyText.Split('\n').FirstOrDefault() ?? "", language)));
                    code.Clear();
                    fence = null;
                }
                else code.Append(raw);
            }
            else if (marker.Success)
            {
                Flush();
                fence = marker.Groups[1].Value;
                (language, filename) = FenceInfo(marker.Groups[2].Value.Trim());
                if (filename is null)
                    filename = result.TakeLast(3).Reverse().Where(p => p.Kind is "text" or "heading")
                        .Select(p => FindFileName(p.Text, language)).FirstOrDefault(name => name is not null);
            }
            else if (Regex.IsMatch(value, @"^#{1,6}\s"))
            {
                Flush();
                result.Add(new("heading", value.TrimStart('#', ' ')));
            }
            else if (string.IsNullOrWhiteSpace(value)) Flush();
            else text.Append(raw);
        }
        Flush();
        if (fence is not null)
        {
            var bodyText = code.ToString();
            result.Add(new("code", bodyText, language, filename ?? FindFileName(bodyText.Split('\n').FirstOrDefault() ?? "", language), false));
        }
        return result;
    }

    private static string? FindFileName(string preceding, string language)
    {
        var extension = Extension(language);
        if (extension is "" or ".txt") return null;
        var line = preceding.Split('\n').LastOrDefault()?.Trim() ?? "";
        var candidates = Regex.Matches(line, @"[\p{L}\p{N}_-][\p{L}\p{N}_.-]{0,100}\.[\p{L}\p{N}]{1,10}");
        return candidates.Select(m => m.Value).LastOrDefault(name => Path.GetExtension(name).Equals(extension, StringComparison.OrdinalIgnoreCase));
    }

    private static (string Language, string? FileName) FenceInfo(string info)
    {
        if (string.IsNullOrWhiteSpace(info)) return ("", null);
        var match = Regex.Match(info, @"^([^\s:]+)(?:[:\s]+\{?(?:(?:file(?:name)?|title)=)?(.+))?$", RegexOptions.IgnoreCase);
        var language = match.Success ? match.Groups[1].Value : info;
        var name = match.Success && match.Groups[2].Success ? match.Groups[2].Value.Trim(' ', '"', '\'', '{', '}') : null;
        if (name is null && language.Contains('.') && language.Length < 100)
        {
            name = language;
            language = Path.GetExtension(language).TrimStart('.');
        }
        return (language, name);
    }

    internal static string Extension(string language) => language.ToLowerInvariant() switch
    {
        "c++" or "cpp" or "cxx" or "cc" => ".cpp",
        "c" => ".c", "c#" or "csharp" or "cs" => ".cs",
        "python" or "py" => ".py", "rust" or "rs" => ".rs", "javascript" or "js" => ".js",
        "typescript" or "ts" => ".ts", "json" => ".json", "html" => ".html", "css" => ".css",
        "xml" => ".xml", "yaml" or "yml" => ".yaml", "bash" or "sh" or "shell" => ".sh",
        "powershell" or "ps1" => ".ps1", "java" => ".java", "go" => ".go", "sql" => ".sql",
        "makefile" => "", "toml" => ".toml", "markdown" or "md" => ".md", "cmake" => ".cmake", _ => ".txt"
    };

    private static string SuggestedName(Part part)
    {
        var name = part.FileName?.Replace('\\', '/').Split('/').LastOrDefault();
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name is "." or ".." || name.Length > 120 ||
            Regex.IsMatch(Path.GetFileNameWithoutExtension(name), @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase))
            name = part.Language.Equals("makefile", StringComparison.OrdinalIgnoreCase) ? "Makefile" : "code";
        var extension = Extension(part.Language);
        if (extension.Length == 0) return name;
        if (extension == ".txt" && Path.HasExtension(name) && !string.IsNullOrWhiteSpace(part.FileName)) return name;
        return Path.ChangeExtension(name, extension);
    }

    internal static CodeSnippet[] CodeBlocks(string markdown) => Parse(markdown).Where(p => p.Kind == "code")
        .Select(p => new CodeSnippet(p.Text, p.Language, SuggestedName(p), p.Complete)).ToArray();

    internal static async Task<bool> SaveCode(TopLevel owner, CodeSnippet snippet)
    {
        var extension = Path.GetExtension(snippet.FileName);
        var choices = extension.Length > 0
            ? new[] { new FilePickerFileType(snippet.Language.Length > 0 ? snippet.Language : Ui.T("Code")) { Patterns = ["*" + extension] }, FilePickerFileTypes.All }
            : new[] { FilePickerFileTypes.All };
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Ui.T("Enregistrer le code"), SuggestedFileName = snippet.FileName,
            DefaultExtension = extension.TrimStart('.'), FileTypeChoices = choices
        });
        if (file is null) return false;
        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(new UTF8Encoding(false, true).GetBytes(snippet.Text));
        await stream.FlushAsync();
        return true;
    }

    private static Button CodeAction(string caption, string geometry)
    {
        var icon = new PathIcon { Data = Geometry.Parse(geometry), Width = 15, Height = 15 };
        var button = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5,
            Children = { icon, new TextBlock { Text = Ui.T(caption == "Copier le code" ? "Copier" : "Enregistrer"), FontSize = 13 } } },
            Padding = new Thickness(9, 5), Background = NightTheme.Brush("Raised"), BorderBrush = NightTheme.Brush("Line"),
            BorderThickness = new Thickness(1) };
        Avalonia.Automation.AutomationProperties.SetName(button, Ui.T(caption));
        ToolTip.SetTip(button, Ui.T(caption));
        return button;
    }

    private Control Build(Part part)
    {
        if (part.Kind == "assistant") return BuildAssistantCard(part);
        if (part.Kind == "code")
        {
            var copy = PremiumPresentation
                ? CodeAction("Copier le code", "M4,2 H13 V5 H4 V15 H1 V2 Z M6,6 H18 V20 H6 Z")
                : new Button { Content = Ui.T("Copier le code") };
            copy.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                    try { await clipboard.SetTextAsync(part.Text); ActionStatus?.Invoke(Ui.T("Code copié.")); }
                    catch (Exception) { ToolTip.SetTip(copy, Ui.T("Presse-papiers indisponible.")); }
            };
            if (!PremiumPresentation)
            {
                var header = new DockPanel { LastChildFill = true };
                DockPanel.SetDock(copy, Dock.Right);
                header.Children.Add(copy);
                header.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(part.Language) ? Ui.T("Code") : part.Language,
                    Foreground = NightTheme.Brush("Muted"), VerticalAlignment = VerticalAlignment.Center });
                return new Border { Background = NightTheme.Brush("Canvas"), CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(9), Child = new StackPanel { Spacing = 6, Children = { header,
                        new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = Highlight(part.Text, textSize, part.Language) } } } };
            }
            var save = CodeAction("Enregistrer le code", "M2,2 H15 L19,6 V19 H2 Z M6,3 H13 V8 H6 Z M6,11 H15 V17 H6 Z");
            save.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(this) is { } owner)
                    try
                    {
                        if (await SaveCode(owner, new(part.Text, part.Language, SuggestedName(part), part.Complete)))
                            ActionStatus?.Invoke(Ui.T("Code enregistré."));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
                    { ActionStatus?.Invoke(Ui.T("Impossible d’enregistrer le code.")); }
            };
            var language = string.IsNullOrWhiteSpace(part.Language) ? Ui.T("Code") :
                part.Language.ToLowerInvariant() is "cpp" or "c++" ? "C++" : part.Language;
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(new Border { Background = new SolidColorBrush(Color.Parse("#5942A6")), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 3), Child = new TextBlock { Text = language, FontSize = 12, FontWeight = FontWeight.SemiBold } });
            title.Children.Add(new TextBlock { Text = SuggestedName(part), FontSize = 13,
                Foreground = NightTheme.Brush("Ink"), VerticalAlignment = VerticalAlignment.Center });
            if (!part.Complete) title.Children.Add(new TextBlock { Text = Ui.T("Réponse incomplète"), FontSize = 12, Foreground = NightTheme.Brush("Warning") });
            var bar = new DockPanel { LastChildFill = true };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { copy, save } };
            DockPanel.SetDock(actions, Dock.Right);
            bar.Children.Add(actions);
            bar.Children.Add(title);
            var numbers = new TextBlock { Text = string.Join("\n", Enumerable.Range(1, Math.Max(1, part.Text.TrimEnd('\n').Count(c => c == '\n') + 1))),
                FontFamily = new FontFamily("Consolas"), FontSize = textSize, Foreground = NightTheme.Brush("Muted"),
                TextAlignment = TextAlignment.Right, Margin = new Thickness(8, 0, 12, 0) };
            var codeLayout = new Grid { ColumnDefinitions = new("Auto,*") };
            codeLayout.Children.Add(numbers);
            var highlighted = Highlight(part.Text, textSize, part.Language.ToLowerInvariant());
            Grid.SetColumn(highlighted, 1); codeLayout.Children.Add(highlighted);
            return new Border { Background = NightTheme.Brush("Rail"), BorderBrush = NightTheme.Brush("Line"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(11), Child = new StackPanel { Spacing = 8, Children =
                { bar, new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = codeLayout } } } };
        }
        if (part.Kind == "user")
        {
            var timestamp = new TextBlock { Text = part.Time ?? "", FontSize = 12, Foreground = NightTheme.Brush("Muted") };
            var header = TurnHeader(Ui.T("Vous"), timestamp);
            var text = new SelectableTextBlock { Text = part.Text, FontSize = textSize, TextWrapping = TextWrapping.Wrap, Foreground = NightTheme.Brush("Ink") };
            return MessageCard(false, new StackPanel { Spacing = 6, Children = { header, text } });
        }
        if (part.Kind == "notice")
            return new TextBlock { Text = part.Text, FontSize = 13, Foreground = NightTheme.Brush("Warning") };
        var rows = part.Text.Split('\n').Select(l => l.Trim().Trim('|').Split('|')).ToArray();
        if (rows.Length >= 2 && rows[0].Length > 1 && rows[1].All(cell =>
            Regex.IsMatch(cell.Trim(), @"^:?-{2,}:?$")))
        {
            var table = new Grid();
            for (var c = 0; c < rows[0].Length; c++) table.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            for (var r = 0; r < rows.Length; r++)
            {
                if (r == 1) continue;
                var row = table.RowDefinitions.Count;
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                for (var c = 0; c < Math.Min(rows[0].Length, rows[r].Length); c++)
                {
                    var cell = new SelectableTextBlock { FontSize = textSize, FontWeight = r == 0 ? FontWeight.Bold : FontWeight.Normal };
                    Inline(cell, rows[r][c].Trim());
                    var border = new Border { Child = cell, BorderBrush = NightTheme.Brush("Line"), BorderThickness = new Thickness(0, 0, 1, 1),
                        Padding = new Thickness(8), Background = NightTheme.Brush(r == 0 ? "Surface" : "Raised") };
                    Grid.SetRow(border, row); Grid.SetColumn(border, c); table.Children.Add(border);
                }
            }
            return new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = table };
        }
        var block = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontSize = textSize,
            Foreground = NightTheme.Brush("Ink") };
        if (part.Kind == "heading")
        {
            block.FontSize += 3;
            block.FontWeight = FontWeight.SemiBold;
        }
        var prose = Regex.Replace(part.Text, @"(?m)^\s*[-*+]\s+", "• ");
        foreach (var line in prose.Split('\n'))
        {
            if (Regex.IsMatch(line, @"^\s*\|?[\s:|-]+\|[\s:|-]+$")) continue;
            if (block.Inlines!.Count > 0) block.Inlines.Add(new LineBreak());
            Inline(block, line.TrimEnd('\r'));
        }
        return block;
    }

    private static StackPanel TurnHeader(string title, TextBlock timestamp) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 9,
        Children = { new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold,
            Foreground = NightTheme.Brush("Ink") }, timestamp }
    };

    private Control MessageCard(bool assistant, Control content)
    {
        var grid = new Grid { ColumnDefinitions = new("40,*"), ColumnSpacing = 9, Margin = new Thickness(0, 3, 0, 7) };
        var avatar = new Border { Width = 35, Height = 35, CornerRadius = new CornerRadius(18), VerticalAlignment = VerticalAlignment.Top,
            Background = NightTheme.Brush("Selection"), BorderBrush = NightTheme.Brush("Line"), BorderThickness = new Thickness(1),
            Child = assistant ? new Image { Source = StudioWindow.BrandBitmap.Value, Stretch = Stretch.Uniform, Margin = new Thickness(4) } :
                new PathIcon { Data = Geometry.Parse("M12,2 A4,4 0 1 1 11.99,2.0 M3,21 V18 Q3,10 12,10 Q21,10 21,18 V21 Z"),
                    Width = 22, Height = 22, Foreground = NightTheme.Brush("Focus") } };
        grid.Children.Add(avatar);
        var card = new Border { Background = NightTheme.Brush(assistant ? "Surface" : "Selection"), BorderBrush = NightTheme.Brush("Line"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), Padding = new Thickness(13, 10), Child = content };
        Grid.SetColumn(card, 1); grid.Children.Add(card);
        return grid;
    }

    private Control BuildAssistantCard(Part part)
    {
        var timestamp = new TextBlock { Text = part.Time ?? "", FontSize = 12, Foreground = NightTheme.Brush("Muted") };
        var body = new StackPanel { Spacing = 9 };
        var state = new AssistantCard(body, timestamp);
        var control = MessageCard(true, new StackPanel { Spacing = 8, Children = { TurnHeader("OpenDarkAI Studio", timestamp), body } });
        control.Tag = state;
        UpdateAssistantCard(state, part);
        return control;
    }

    private void UpdateAssistantCard(AssistantCard card, Part part)
    {
        card.Timestamp.Text = part.Time ?? "";
        var elements = Parse(part.Text);
        if (!part.Complete) elements.Add(new("notice", Ui.T("Réponse incomplète")));
        var common = 0;
        while (common < card.Parts.Count && common < elements.Count && card.Parts[common] == elements[common]) common++;
        while (card.Parts.Count > common)
        {
            card.Parts.RemoveAt(card.Parts.Count - 1);
            card.Body.Children.RemoveAt(card.Body.Children.Count - 1);
        }
        foreach (var element in elements.Skip(common))
        {
            card.Parts.Add(element);
            card.Body.Children.Add(Build(element));
        }
    }

    private static void Inline(TextBlock block, string line)
    {
        var offset = 0;
        foreach (Match match in Regex.Matches(line, @"\*\*([^*]+)\*\*|__([^_]+)__|\*([^*]+)\*|`([^`]+)`|\[([^\]]+)\]\((https?://[^\s)]+)\)"))
        {
            block.Inlines!.Add(new Run(line[offset..match.Index]));
            var group = Enumerable.Range(1, 5).First(i => match.Groups[i].Success);
            var run = new Run(match.Groups[group].Value);
            if (group <= 2) run.FontWeight = FontWeight.Bold;
            else if (group == 3) run.FontStyle = FontStyle.Italic;
            else if (group == 4) { run.FontFamily = new FontFamily("Consolas"); run.Foreground = Brushes.LightSkyBlue; }
            else
            {
                if (Uri.TryCreate(match.Groups[6].Value, UriKind.Absolute, out var uri))
                {
                    var link = new HyperlinkButton { Content = run.Text, NavigateUri = uri,
                        Padding = new Thickness(0), Foreground = Brushes.LightSkyBlue };
                    ToolTip.SetTip(link, match.Groups[6].Value);
                    block.Inlines.Add(new InlineUIContainer { Child = link });
                }
                else block.Inlines.Add(run);
            }
            if (group != 5) block.Inlines.Add(run);
            offset = match.Index + match.Length;
        }
        block.Inlines!.Add(new Run(line[offset..]));
    }

    internal static SelectableTextBlock Highlight(string code, double size, string language = "")
    {
        var block = new SelectableTextBlock { FontSize = size, FontFamily = new FontFamily("Consolas"),
            TextWrapping = TextWrapping.NoWrap, Foreground = NightTheme.Brush("Ink") };
        var offset = 0;
        var hashComment = language is "python" or "py" or "bash" or "shell" or "sh" or "yaml" or "yml" or "ps1" or "powershell" or "toml";
        foreach (Match token in Regex.Matches(code, hashComment ? @"#[^\r\n]*|" + SyntaxTokens : SyntaxTokens))
        {
            block.Inlines!.Add(new Run(code[offset..token.Index]));
            var value = token.Value;
            var color = value.StartsWith("//") || value.StartsWith("/*") || hashComment && value.StartsWith('#') ? "#9CBD9A" :
                value[0] is '"' or '\'' ? "#F3C995" : char.IsDigit(value[0]) ? "#B7DDA0" :
                value.StartsWith('#') ? "#80BFFF" : "#BDB3FF";
            block.Inlines.Add(new Run(value) { Foreground = new SolidColorBrush(Color.Parse(color)) });
            offset = token.Index + token.Length;
        }
        block.Inlines!.Add(new Run(code[offset..]));
        return block;
    }

    private const string SyntaxTokens = """(?m)//[^\r\n]*|/\*[\s\S]*?\*/|#\s*(?:include|define|pragma|if|endif)\b|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|\b(?:class|struct|record|namespace|using|public|private|internal|static|async|await|return|if|else|for|while|def|import|from|fn|let|mut|impl|pub|match|true|false|null|None|True|False|new|var|int|string|void|bool|float|double|char|const|auto|function|try|catch|throw|std|include|template|typename|switch|case|break|continue|enum|interface|extends|implements|package|final|print)\b|\b\d+(?:\.\d+)?\b""";
}
