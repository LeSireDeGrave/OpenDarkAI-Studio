using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Odai;

namespace Studio;

internal sealed partial class StudioWindow
{
    private ProjectWorkspace? project;
    private readonly Dictionary<string, CodeTab> codeTabs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> selectedContext = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SourceFile> agentReads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> agentPassages = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Message> programmingHistory = [];
    private readonly List<SourceChange> changes = [];
    private readonly TabControl codeEditor = new();
    private readonly TreeView fileTree = new();
    private readonly ListBox searchResults = new();
    private readonly ListBox proposedChanges = new();
    private readonly TextBox programInput = Multi("Demande de programmation", "");
    private readonly TextBox programLog = Multi("Résultats et contexte transmis", "", true);
    private readonly TextBox searchProject = Field("Rechercher dans le projet", "Texte ou symbole");
    private readonly MarkdownView programResponse = new();
    private readonly TextBlock projectTitle = Label("Aucun projet ouvert", 14, true);
    private readonly TextBlock contextTitle = Label("", 13, false, Muted);
    private readonly TextBlock programStatus = Label("Prêt", 13);
    private readonly TextBlock checkStatus = Label("", 13, true);
    private readonly TextBlock contextCount = Label("Contexte sélectionné", 13);
    private readonly ComboBox programMode = Select("Mode de programmation", Ui.T("Proposer"), Ui.T("Agir dans ce projet"));
    private readonly ComboBox programModels = Select("Modèle de programmation");
    private readonly CheckBox manualMode = new() { Content = Ui.T("Mode manuel") };
    private readonly List<Control> projectActions = [];
    private string programTranscript = "";
    private bool programModelSync;

    private sealed class CodeTab(SourceFile source, TextBox editor, TabItem tab, TextBlock encoding)
    {
        internal SourceFile Source = source;
        internal TextBox Editor = editor;
        internal TabItem Tab = tab;
        internal TextBlock Encoding = encoding;
        internal bool Dirty => Editor.Text != Source.Text;
    }

    private CodeTab? CurrentCode => codeTabs.Values.FirstOrDefault(t => ReferenceEquals(t.Tab, codeEditor.SelectedItem));

    private Button ProgramButton(string name, Action action, bool primary = false)
    {
        var button = new Button { Content = Ui.T(name), MinHeight = 34, Padding = new Thickness(9, 5),
            Background = primary ? Accent : Soft };
        ToolTip.SetTip(button, Ui.T(name));
        button.Click += (_, _) => action();
        projectActions.Add(button);
        return button;
    }

    private Control ProgrammingProject()
    {
        programMode.SelectedIndex = 0;
        ToolTip.SetTip(programMode, Ui.T("Les vérifications exécutent le code du projet avec vos droits. Le dossier de travail ne constitue pas un bac à sable."));
        var open = ProgramButton("Ouvrir un projet", async () => await OpenProject(), true);
        var find = ProgramButton("Rechercher", async () => await SearchProject());
        var add = ProgramButton("Ajouter au contexte", () => AddContext(false));
        var passage = ProgramButton("Ajouter la sélection", () => AddContext(true));
        var clear = ProgramButton("Vider le contexte", () => { selectedContext.Clear(); UpdateContext(); });
        var save = ProgramButton("Enregistrer", SaveCode);
        var close = ProgramButton("Fermer l’onglet", CloseCode);
        var preview = ProgramButton("Aperçu coloré", async () => await PreviewCode());
        var reload = ProgramButton("Recharger", async () => await ReloadCurrentCode());
        var compare = ProgramButton("Comparer", async () => await CompareCode());
        var apply = ProgramButton("Appliquer", ApplyProposal, true);
        var undo = ProgramButton("Annuler la modification", UndoProposal);
        var run = ProgramButton("Vérifier", async () => await ManualCheck());
        var submit = ProgramButton("Envoyer", async () => await ProgramGenerate(), true);
        var explain = ProgramButton("Expliquer", async () => await ProgramGenerate("Expliquer le code sélectionné."));
        var fix = ProgramButton("Corriger", async () => await ProgramGenerate("Corriger le problème dans le code sélectionné."));
        var tests = ProgramButton("Proposer des tests", async () => await ProgramGenerate("Proposer des tests pour le code sélectionné."));
        var copyResponse = ProgramButton("Copier", async () =>
        {
            if (Clipboard is { } clipboard)
                try { await clipboard.SetTextAsync(programTranscript); }
                catch (Exception) { programStatus.Text = Ui.T("Presse-papiers indisponible."); }
        });
        ChatInput.Attach(programInput, () => true, () => ProgramGenerate());
        fileTree.SelectionChanged += (_, _) =>
        {
            if (fileTree.SelectedItem is TreeViewItem { Tag: string path }) OpenCode(path);
        };
        searchResults.SelectionChanged += (_, _) =>
        {
            if (searchResults.SelectedItem is string hit)
            {
                var separator = hit.IndexOf(':');
                if (separator > 0) OpenCode(hit[..separator]);
            }
        };
        codeEditor.SelectionChanged += (_, _) => UpdateContext();
        programMode.SelectionChanged += (_, _) =>
        {
            if (programMode.SelectedIndex == 1)
                programStatus.Text = Ui.T("Les vérifications exécutent le code du projet avec vos droits. Le dossier de travail ne constitue pas un bac à sable.");
        };
        void SyncModels()
        {
            if (programModelSync) return;
            programModelSync = true;
            programModels.ItemsSource = models.ItemsSource;
            programModels.SelectedItem = models.SelectedItem;
            programModelSync = false;
        }
        models.SelectionChanged += (_, _) => SyncModels();
        programModels.SelectionChanged += (_, _) =>
        {
            if (!programModelSync && programModels.SelectedItem is string model) models.SelectedItem = model;
        };
        SyncModels();
        var advice = Action(PcAdviceTitle);
        advice.Click += async (_, _) => await ShowPcAdvice(this,
            PcSettings(ChatTarget(), models.SelectedItem as string, false), programModels);
        var explorer = new Grid { RowDefinitions = new("Auto,*,Auto") };
        explorer.Children.Add(Vertical(4, Label("Explorateur", 17, true), Wrap(searchProject, find)));
        Put(explorer, fileTree, 1);
        Put(explorer, new Expander { Header = Ui.T("Résultats de recherche"), Content = searchResults, MaxHeight = 180 }, 2);
        var editorArea = new Grid { RowDefinitions = new("Auto,*,Auto") };
        editorArea.Children.Add(Wrap(save, preview, compare, add, passage, reload, close));
        Put(editorArea, codeEditor, 1);
        Put(editorArea, Wrap(run), 2);
        var chat = new Grid { RowDefinitions = new("Auto,*,Auto,Auto") };
        var contextOptions = new Expander { Header = contextCount, Content = Vertical(4, contextTitle, Wrap(clear, manualMode)),
            IsExpanded = false, HorizontalAlignment = HorizontalAlignment.Stretch };
        chat.Children.Add(Vertical(2, Wrap(Label("Chat de programmation", 16, true), copyResponse,
            ChatInput.Edges(() => programResponse)), Wrap(programModels, advice, programMode), contextOptions));
        Put(chat, programResponse, 1);
        programInput.Height = 72;
        Put(chat, programInput, 2);
        Put(chat, Vertical(3, Label(ChatInput.Hint, 12, false, Muted), Wrap(submit, explain, fix, tests)), 3);
        var upper = new Grid { ColumnDefinitions = new("190,6,*,6,*") };
        upper.Children.Add(explorer);
        var separator1 = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Width = 6 };
        var separator2 = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Width = 6 };
        Put(upper, separator1, 0, 1);
        Put(upper, editorArea, 0, 2);
        Put(upper, separator2, 0, 3);
        Put(upper, chat, 0, 4);
        var narrow = Select("Panneau", Ui.T("Explorateur"), Ui.T("Éditeur"), Ui.T("Chat de programmation"));
        narrow.SelectedIndex = 0;
        bool compact = false;
        void Arrange()
        {
            if (compact)
            {
                upper.ColumnDefinitions = new("*");
                foreach (var control in new Control[] { explorer, editorArea, chat }) Grid.SetColumn(control, 0);
                explorer.IsVisible = narrow.SelectedIndex == 0;
                editorArea.IsVisible = narrow.SelectedIndex == 1;
                chat.IsVisible = narrow.SelectedIndex == 2;
            }
            else
            {
                upper.ColumnDefinitions = new("190,6,*,6,*");
                Grid.SetColumn(explorer, 0); Grid.SetColumn(editorArea, 2); Grid.SetColumn(chat, 4);
                explorer.IsVisible = editorArea.IsVisible = chat.IsVisible = true;
            }
            separator1.IsVisible = separator2.IsVisible = !compact;
            narrow.IsVisible = compact;
        }
        narrow.SelectionChanged += (_, _) => { if (compact) Arrange(); };
        upper.SizeChanged += (_, _) =>
        {
            var nextCompact = upper.Bounds.Width < 850;
            if (compact == nextCompact) return;
            compact = nextCompact;
            Arrange();
        };
        Arrange();
        var output = new Grid { ColumnDefinitions = new("3*,2*"), ColumnSpacing = 8 };
        var logArea = new Grid { RowDefinitions = new("Auto,*") };
        logArea.Children.Add(Wrap(checkStatus, ChatInput.Edges(() => ChatInput.Scroller(programLog))));
        Put(logArea, programLog, 1);
        output.Children.Add(logArea);
        var changesArea = new Grid { RowDefinitions = new("Auto,*,Auto") };
        changesArea.Children.Add(Label("Modifications", 15, true));
        Put(changesArea, proposedChanges, 1);
        Put(changesArea, Wrap(apply, undo), 2);
        Put(output, changesArea, 0, 1);
        proposedChanges.DoubleTapped += async (_, _) => await CompareCode();
        var results = new Expander { Header = Ui.T("Résultats des compilations, tests et contexte"), Content = output,
            IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        var layout = new Grid { RowDefinitions = new("Auto,*,6,175,Auto") };
        layout.Children.Add(Vertical(3, Wrap(open), projectTitle, narrow));
        Put(layout, upper, 1);
        Put(layout, new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch }, 2);
        Put(layout, results, 3);
        Put(layout, programStatus, 4);
        results.PropertyChanged += (_, e) =>
        {
            if (e.Property == Expander.IsExpandedProperty)
                layout.RowDefinitions[3].Height = results.IsExpanded ? new GridLength(175) : GridLength.Auto;
        };
        UpdateContext();
        return layout;
    }

    private void UpdateProgrammingAppearance()
    {
        programInput.FontSize = programLog.FontSize = appearance.ReadingSize;
        foreach (var tab in codeTabs.Values) tab.Editor.FontSize = appearance.ReadingSize;
        programResponse.Update(programTranscript, appearance.ReadingSize, true);
        UpdatePremiumAppearance();
    }

    private async Task OpenProject()
    {
        if (active is not null) return;
        if (codeTabs.Values.Any(t => t.Dirty))
        { programStatus.Text = Ui.T("Enregistrez les onglets modifiés avant de changer de projet."); return; }
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Ui.T("Ouvrir un projet"), AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not string path) return;
        try
        {
            project = new ProjectWorkspace(path);
            codeEditor.Items.Clear(); codeTabs.Clear(); selectedContext.Clear();
            programmingHistory.Clear(); changes.Clear(); agentReads.Clear(); agentPassages.Clear();
            programTranscript = ""; programResponse.Update("", appearance.ReadingSize, true);
            programMode.SelectedIndex = 0;
            programLog.Text = "";
            checkStatus.Text = "";
            projectTitle.Text = project.Root;
            var excluded = new List<string>();
            var files = await Task.Run(() => project.Files(p => { if (excluded.Count < 20) excluded.Add(p); }).Take(4001).ToArray());
            var nodes = new Dictionary<string, TreeViewItem>(StringComparer.OrdinalIgnoreCase);
            fileTree.Items.Clear();
            foreach (var file in files.Take(4000))
            {
                var segments = file.Replace('\\', '/').Split('/');
                var parent = "";
                foreach (var segment in segments[..^1])
                {
                    var key = parent.Length == 0 ? segment : parent + "/" + segment;
                    if (!nodes.ContainsKey(key))
                    {
                        var node = new TreeViewItem { Header = segment };
                        if (parent.Length == 0) fileTree.Items.Add(node); else nodes[parent].Items.Add(node);
                        nodes[key] = node;
                    }
                    parent = key;
                }
                var leaf = new TreeViewItem { Header = segments[^1], Tag = file };
                if (parent.Length == 0) fileTree.Items.Add(leaf); else nodes[parent].Items.Add(leaf);
            }
            if (excluded.Count > 0) Log(Ui.T("Fichiers exclus (exemples)") + "\n" + string.Join('\n', excluded));
            if (files.Length > 4000) Log(Ui.T("Résultats partiels."));
            UpdateChanges(); UpdateContext();
            programStatus.Text = Ui.T("Projet ouvert.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { programStatus.Text = e.Message; }
    }

    private void OpenCode(string path)
    {
        if (project is null || active is not null) return;
        try
        {
            if (!codeTabs.TryGetValue(path, out var item))
            {
                var source = project.Read(path);
                var box = Multi(path, "");
                box.TextWrapping = TextWrapping.NoWrap;
                box.AcceptsTab = true;
                box.FontFamily = new FontFamily("Consolas");
                box.FontSize = appearance.ReadingSize;
                ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Auto);
                box.Text = source.Text;
                var diagnostic = Label(source.EncodingName, 13, false, Muted);
                var content = new Grid { RowDefinitions = new("*,Auto") };
                content.Children.Add(box); Put(content, diagnostic, 1);
                var tab = new TabItem { Header = Path.GetFileName(path), Content = content };
                ToolTip.SetTip(tab, path);
                item = new CodeTab(source, box, tab, diagnostic);
                var captured = item;
                box.TextChanged += (_, _) => captured.Tab.Header = Path.GetFileName(path) + (captured.Dirty ? " *" : "");
                box.AddHandler(KeyDownEvent, (_, e) =>
                {
                    if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || box.IsReadOnly ||
                        box.SelectionStart != box.SelectionEnd) return;
                    var value = box.Text ?? "";
                    var caret = box.CaretIndex;
                    var start = caret == 0 ? 0 : value.LastIndexOf('\n', caret - 1) + 1;
                    var indentation = new string(value[start..caret].TakeWhile(c => c is ' ' or '\t').ToArray());
                    if (indentation.Length == 0) return;
                    e.Handled = true;
                    var newline = source.Text.Contains("\r\n") ? "\r\n" : "\n";
                    box.SelectedText = newline + indentation;
                    box.CaretIndex = caret + newline.Length + indentation.Length;
                }, RoutingStrategies.Tunnel, true);
                codeTabs.Add(path, item);
                codeEditor.Items.Add(tab);
            }
            codeEditor.SelectedItem = item.Tab;
            UpdateContext();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { programStatus.Text = e.Message; }
    }

    private void CloseCode()
    {
        if (CurrentCode is not { } tab || active is not null) return;
        if (tab.Dirty) { programStatus.Text = Ui.T("Enregistrez les onglets modifiés avant de changer de projet."); return; }
        codeTabs.Remove(tab.Source.RelativePath);
        codeEditor.Items.Remove(tab.Tab);
    }

    private async Task<bool> ConfirmCloseProgramming()
    {
        if (!codeTabs.Values.Any(t => t.Dirty)) return true;
        var close = new Button { Content = Ui.T("Fermer sans enregistrer") };
        var cancel = new Button { Content = Ui.T("Revenir à l’éditeur") };
        var dialog = Dialog("Modifications", Vertical(8, Label("Des fichiers du projet contiennent des modifications non enregistrées."), Wrap(close, cancel)), 490, 220);
        var accepted = false;
        close.Click += (_, _) => { accepted = true; dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(this);
        return accepted;
    }

    private void AddContext(bool passage)
    {
        if (CurrentCode is not { } tab || active is not null) return;
        if (passage && string.IsNullOrEmpty(tab.Editor.SelectedText)) return;
        selectedContext[tab.Source.RelativePath] = passage ? tab.Editor.SelectedText : null;
        UpdateContext();
    }

    private void UpdateContext()
    {
        contextCount.Text = Ui.T("Contexte sélectionné") + " (" + selectedContext.Count + ")";
        contextTitle.Text = string.Join("\n", selectedContext.Select(pair =>
            pair.Key + (pair.Value is null ? "" : " [" + pair.Value.Length + "]")));
    }

    private async Task ReloadCurrentCode()
    {
        if (project is null || CurrentCode is not { } tab || active is not null) return;
        if (tab.Dirty)
        {
            var reload = new Button { Content = Ui.T("Recharger") };
            var cancel = new Button { Content = Ui.T("Fermer") };
            var warning = Dialog("Recharger", Vertical(8, Label("Le rechargement efface les modifications non enregistrées."), Wrap(reload, cancel)), 490, 220);
            var accepted = false;
            reload.Click += (_, _) => { accepted = true; warning.Close(); };
            cancel.Click += (_, _) => warning.Close();
            await warning.ShowDialog(this);
            if (!accepted) return;
        }
        try
        {
            tab.Source = project.Read(tab.Source.RelativePath);
            tab.Editor.Text = tab.Source.Text;
            tab.Encoding.Text = tab.Source.EncodingName;
            tab.Tab.Header = Path.GetFileName(tab.Source.RelativePath);
            checkStatus.Text = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { programStatus.Text = e.Message; }
    }

    private void SaveCode()
    {
        if (project is null || CurrentCode is not { Dirty: true } tab || active is not null) return;
        var change = new SourceChange(tab.Source, tab.Editor.Text ?? "");
        try { project.Apply(change); changes.Add(change); ReloadCode(change); UpdateChanges(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { programStatus.Text = e.Message; }
    }

    private void ReloadCode(SourceChange change)
    {
        if (project is null) return;
        Log(Ui.T(change.State) + " · " + change.Before.RelativePath);
        checkStatus.Text = "";
        programStatus.Text = Ui.T(change.State) + " · " + change.Before.RelativePath;
        if (!change.Before.Exists)
        {
            var path = change.Before.RelativePath;
            if (change.State == "Annulé")
            {
                var leaf = fileTree.Items.OfType<TreeViewItem>().FirstOrDefault(t => Equals(t.Tag, path));
                if (leaf is not null) fileTree.Items.Remove(leaf);
                if (codeTabs.Remove(path, out var removed)) codeEditor.Items.Remove(removed.Tab);
                selectedContext.Remove(path);
                UpdateContext();
                return;
            }
            fileTree.Items.Add(new TreeViewItem { Header = path, Tag = path });
        }
        if (codeTabs.TryGetValue(change.Before.RelativePath, out var tab))
        {
            tab.Source = project.Read(change.Before.RelativePath);
            tab.Editor.Text = tab.Source.Text;
            tab.Tab.Header = Path.GetFileName(tab.Source.RelativePath);
        }
    }

    private void UpdateChanges()
    {
        proposedChanges.ItemsSource = changes.Select(c => Ui.T(c.State) + " · " + c.Before.RelativePath).ToArray();
        if (changes.Count > 0) proposedChanges.SelectedIndex = changes.Count - 1;
    }

    private SourceChange? SelectedChange() => proposedChanges.SelectedIndex is var index && index >= 0 && index < changes.Count
        ? changes[index] : null;

    private async Task CompareCode()
    {
        var change = CurrentCode is { Dirty: true } dirty ? new SourceChange(dirty.Source, dirty.Editor.Text ?? "") : SelectedChange();
        if (change is null && CurrentCode is { } tab) change = new(tab.Source, tab.Editor.Text ?? "");
        if (change is null) return;
        await ShowCodeComparison(change);
    }

    private async Task ShowCodeComparison(SourceChange change)
    {
        var oldLines = change.Before.Text.Split('\n');
        var newLines = change.After.Split('\n');
        var first = 0;
        while (first < oldLines.Length && first < newLines.Length && oldLines[first] == newLines[first]) first++;
        var last = 0;
        while (last < oldLines.Length - first && last < newLines.Length - first &&
            oldLines[^(last + 1)] == newLines[^(last + 1)]) last++;
        Control Side(string[] lines, string title, string marker, IBrush color)
        {
            var text = new SelectableTextBlock { FontFamily = new FontFamily("Consolas"), FontSize = appearance.ReadingSize,
                TextWrapping = TextWrapping.NoWrap };
            for (var i = 0; i < lines.Length; i++)
            {
                var modified = i >= first && i < lines.Length - last;
                text.Inlines!.Add(new Avalonia.Controls.Documents.Run((modified ? marker : " ") + $"{i + 1,4}  " + lines[i].TrimEnd('\r') + "\n")
                { Foreground = modified ? color : Muted });
            }
            var side = new Grid { RowDefinitions = new("Auto,*") };
            side.Children.Add(Label(title, 16, true));
            Put(side, new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = text }, 1);
            return side;
        }
        var grid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 10 };
        grid.Children.Add(Side(oldLines, "Avant", "−", NightTheme.Brush("Error")));
        Put(grid, Side(newLines, "Après", "+", NightTheme.Brush("Success")), 0, 1);
        var dialog = Dialog(Ui.T(change.State) + " · " + change.Before.RelativePath, grid, 900, 550, scroll: false);
        await dialog.ShowDialog(this);
    }

    private async Task PreviewCode()
    {
        if (CurrentCode is not { } tab) return;
        var view = new ScrollViewer { Content = MarkdownView.Highlight(tab.Editor.Text ?? "", appearance.ReadingSize,
            Path.GetExtension(tab.Source.RelativePath).TrimStart('.')),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        await Dialog(tab.Source.RelativePath, view, 820, 560, scroll: false).ShowDialog(this);
    }

    private void ApplyProposal()
    {
        if (project is null || SelectedChange() is not { } change || active is not null) return;
        if (programMode.SelectedIndex != 1) { programStatus.Text = Ui.T("Action réservée au mode Agir dans ce projet."); return; }
        try { ApplyChange(change); UpdateChanges(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { programStatus.Text = e.Message; }
    }

    private void ApplyChange(SourceChange change)
    {
        if (project is null) return;
        if (codeTabs.TryGetValue(change.Before.RelativePath, out var tab) && tab.Dirty)
            throw new IOException(Ui.T("Enregistrez les onglets modifiés avant de changer de projet."));
        project.Apply(change);
        ReloadCode(change);
    }

    private void UndoProposal()
    {
        if (project is null || SelectedChange() is not { } change || active is not null) return;
        try
        {
            if (codeTabs.TryGetValue(change.Before.RelativePath, out var tab) && tab.Dirty)
                throw new IOException(Ui.T("Enregistrez les onglets modifiés avant de changer de projet."));
            project.Undo(change); ReloadCode(change); UpdateChanges();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { programStatus.Text = e.Message; }
    }

    private async Task SearchProject()
    {
        if (project is not { } workspace || string.IsNullOrWhiteSpace(searchProject.Text)) return;
        var query = searchProject.Text;
        await Run(async token => searchResults.ItemsSource = (await Task.Run(() => workspace.Search(query, 100, token), token)).Split('\n'),
            feedback: programStatus);
    }

    private async Task ManualCheck()
    {
        if (project is null || CurrentCode is not { } tab || active is not null) return;
        if (programMode.SelectedIndex != 1) { programStatus.Text = Ui.T("Action réservée au mode Agir dans ce projet."); return; }
        var path = tab.Source.RelativePath;
        var type = Path.GetExtension(path).ToLowerInvariant() switch
        { ".py" => "python-compile", ".csproj" or ".sln" or ".slnx" => "dotnet-build", ".toml" => "rust-check", ".json" => "json-check",
            ".cpp" or ".cxx" or ".cc" => "cpp-compile", ".c" => "c-compile", _ => "" };
        if (type.Length == 0) { programStatus.Text = Ui.T("Vérification indisponible pour ce fichier."); return; }
        await Run(async token => await ExecuteCheck(type, path, token), feedback: programStatus);
    }

    private async Task<string> ExecuteCheck(string kind, string path, CancellationToken token)
    {
        if (project is null) return "";
        var result = await project.Check(kind, path, token);
        var report = result.Command + "\n" + result.Output + "\n" + result.Error + "\n" +
            Ui.T("Code de retour") + " " + result.ExitCode + (result.Cancelled ? " · " + Ui.T("Traitement arrêté.") : "");
        checkStatus.Text = (result.ExitCode == 0 && !result.Cancelled && kind != "dotnet-test" ? Ui.T("Vérifié") : Ui.T("Code de retour")) + " · " +
            path + " · " + result.ExitCode;
        checkStatus.Foreground = NightTheme.Brush(result.ExitCode == 0 && !result.Cancelled ? "Success" : "Error");
        Log(report);
        return report;
    }

    private void Log(string value)
    {
        programLog.Text = (programLog.Text ?? "") + (string.IsNullOrEmpty(programLog.Text) ? "" : "\n\n") + value;
    }

    private async Task ProgramGenerate(string? shortcut = null)
    {
        if (active is not null) return;
        if (project is not { } workspace)
        {
            programStatus.Text = Ui.T("Aucun projet ouvert");
            return;
        }
        if (!TrySettings(out var settings)) return;
        var input = string.Join("\n", new[] { shortcut is null ? null : Ui.T(shortcut), programInput.Text }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (string.IsNullOrWhiteSpace(input)) return;
        if (shortcut is not null && CurrentCode is not null) AddContext(!string.IsNullOrEmpty(CurrentCode.Editor.SelectedText));
        var target = ChatTarget();
        var act = programMode.SelectedIndex == 1;
        var native = manualMode.IsChecked != true && target.Provider == LocalAiSettings.Ollama &&
            capabilities.TryGetValue(settings.Model, out var model) && model.Capabilities.Contains("tools");
        await Run(async token =>
        {
            if (string.IsNullOrWhiteSpace(settings.Model)) throw new ServiceError("model_missing");
            var changeCount = changes.Count;
            await EnsureInstance(false, token);
            var verified = verifiedModels.GetValueOrDefault(settings.Model);
            if (verified is null) throw new ServiceError("model_missing");
            var budget = ChatBudget.For(settings.Context, verified.Context, native, input.Length);
            var prompt = new StringBuilder(input);
            agentReads.Clear();
            agentPassages.Clear();
            var prefix = programTranscript + (programTranscript.Length > 0 ? "\n\n" : "") + "### " + Ui.T("Votre demande") + "\n" +
                input + "\n\n### " + Ui.T("Réponse") + "\n";
            Log(Ui.F("Contexte {0} tokens · sortie maximale {1} tokens · estimation de la taille des entrées", budget.Context, budget.Output));
            foreach (var pair in selectedContext)
            {
                var file = workspace.Read(pair.Key);
                var contents = pair.Value ?? (codeTabs.TryGetValue(pair.Key, out var tab) ? tab.Editor.Text ?? "" : file.Text);
                var room = budget.InputCharacters - prompt.Length - pair.Key.Length - 180;
                if (room <= 0) { Log(Ui.T("Résultats partiels.") + " · " + pair.Key); continue; }
                var sent = contents[..Math.Min(contents.Length, room)];
                prompt.Append("\n\n[File: ").Append(pair.Key).Append("]\n").Append(sent);
                Log(Ui.T("Contexte préparé") + " · " + pair.Key + "\n" + sent +
                    (sent.Length < contents.Length ? "\n" + Ui.T("Résultats partiels.") : ""));
                if (file.Text.Contains(sent, StringComparison.Ordinal))
                {
                    agentReads[pair.Key] = file;
                    agentPassages[pair.Key] = [sent];
                }
            }
            var messages = budget.Select(programmingHistory, prompt.ToString(), out var partial);
            if (partial) Log(Ui.T("Historique partiel selon le budget de contexte."));
            void Progress(string text)
            {
                ReportResponse();
                programTranscript = prefix + text;
                programResponse.Update(programTranscript, appearance.ReadingSize);
            }
            ProgrammingAgent.Reply reply;
            var actualChecks = 0;
            if (native)
            {
                try
                {
                    reply = await ProgrammingAgent.Chat(target, settings.Model, budget, settings.Language, messages,
                        act, settings.Temperature, async (name, args) =>
                        {
                            var result = await ToolOperation(workspace, name, args, act, budget, token);
                            if (name == "check") actualChecks++;
                            return result;
                        }, Progress,
                        (name, args, result) =>
                        {
                            Log(name + " " + args.ToString()[..Math.Min(args.ToString().Length, 2000)] + "\n" + result);
                            if (name == "read_file" && !result.StartsWith("Error:", StringComparison.Ordinal) &&
                                args.TryGetProperty("path", out var pathValue) && pathValue.GetString() is { } argumentPath &&
                                ProjectPath(workspace, argumentPath) is { } path && agentReads.ContainsKey(path) &&
                                result.IndexOf('\n') is var line && line >= 0)
                            {
                                if (!agentPassages.TryGetValue(path, out var passages))
                                    agentPassages[path] = passages = [];
                                passages.Add(result[(line + 1)..]);
                            }
                        }, token, programmingPreferences.KeepAliveSeconds,
                        requireCheck: act && System.Text.RegularExpressions.Regex.IsMatch(input,
                            @"\b(check|exécute|lance|compile|vérifie|run|build|verify|test|prüfe|ejecuta|esegui)\b",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                }
                catch (Exception e) when (e is HttpRequestException or IOException or JsonException)
                { Log(e.Message); programStatus.Text = e.Message; return; }
            }
            else
            {
                Log(Ui.T("Appels d’outils indisponibles. Utilisez le mode manuel."));
                reply = await ManualProgramming(target, settings, budget, messages, Progress, token);
            }
            Progress(reply.Text);
            Log(Ui.T("Contexte transmis") + " · " + string.Join(" · ", selectedContext.Keys));
            if (reply.Complete)
            {
                programmingHistory.Add(new("user", input)); programmingHistory.Add(new("assistant", reply.Text));
                programInput.Text = "";
            }
            programStatus.Text = Ui.T(reply.Complete ? "Réponse terminée." : "Sortie incomplète. Le modèle a atteint sa limite ou interrompu la génération.");
            if (native)
            {
                var proposed = changes.Skip(changeCount).Count(c => c.State == "Proposé");
                var applied = changes.Skip(changeCount).Count(c => c.State == "Appliqué");
                programStatus.Text += " · " + Ui.F("Propositions enregistrées {0} · modifications appliquées {1}", proposed, applied);
                programStatus.Text += " · " + Ui.F("Vérifications exécutées {0}", actualChecks);
            }
        }, generates: true, feedback: programStatus);
    }

    private static string ProjectPath(ProjectWorkspace workspace, string path)
    {
        if (path.StartsWith("./", StringComparison.Ordinal) || path.StartsWith(".\\", StringComparison.Ordinal))
            path = path[2..];
        return Path.GetRelativePath(workspace.Root, workspace.Resolve(path));
    }

    private async Task<ProgrammingAgent.Reply> ManualProgramming(LocalTarget target, Settings settings, ChatBudget budget,
        Message[] messages, Action<string> progress, CancellationToken token)
    {
        var id = Guid.NewGuid();
        try
        {
            using var response = await connection.Send(HttpMethod.Post, "v1/chat", new
            {
                messages, model = settings.Model, target.Provider, target.Endpoint, target.ApiToken,
                system = "You are a programming assistant. Explain and suggest changes. You have no execution tools.",
                language = settings.Language, context = budget.Context, maxTokens = budget.Output,
                timeoutMs = 180_000, thinking = "off", temperature = settings.Temperature,
                keepAliveSeconds = target.Provider == LocalAiSettings.Ollama ? programmingPreferences.KeepAliveSeconds : (int?)null
            }, id, token);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
            var content = new StringBuilder();
            while (await reader.ReadLineAsync(token) is { } line)
            {
                using var frame = JsonDocument.Parse(line);
                var item = frame.RootElement;
                switch (item.GetProperty("type").GetString())
                {
                    case "delta": content.Append(item.GetProperty("text").GetString()); progress(content.ToString()); break;
                    case "error": throw new ServiceError(item.GetProperty("code").GetString() ?? "http_error");
                    case "done": return new(content.ToString(), item.GetProperty("reason").GetString() == "stop");
                }
            }
            return new(content.ToString(), false);
        }
        catch (OperationCanceledException) { await CancelCoreRequest(id); throw; }
    }

    private async Task<string> ToolOperation(ProjectWorkspace workspace, string name, JsonElement args,
        bool act, ChatBudget budget, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string Arg(string key) => args.GetProperty(key).GetString() ?? "";
        var limit = Math.Max(240, budget.InputCharacters / 4);
        string result;
        switch (name)
        {
            case "list_files":
                var listed = workspace.Files().Take(151).ToArray();
                result = string.Join('\n', listed.Take(150)) + (listed.Length > 150 ? "\n" + Ui.T("Résultats partiels.") : "");
                break;
            case "search":
                result = await Task.Run(() => workspace.Search(Arg("query"), 30, token), token);
                break;
            case "read_file":
                var path = ProjectPath(workspace, Arg("path"));
                var file = workspace.Read(path);
                if (agentReads.TryGetValue(path, out var previousRead) && !file.Bytes.AsSpan().SequenceEqual(previousRead.Bytes))
                    agentPassages.Remove(path);
                agentReads[path] = file;
                var lines = file.Text.Split('\n');
                var start = Math.Clamp(args.GetProperty("start").GetInt32(), 1, lines.Length);
                var count = Math.Clamp(args.GetProperty("count").GetInt32(), 1, 150);
                result = path + " [" + start + "…" + Math.Min(lines.Length, start + count - 1) + "]\n" +
                    string.Join('\n', lines.Skip(start - 1).Take(count));
                break;
            case "replace":
                var relative = ProjectPath(workspace, Arg("path"));
                var before = Arg("before");
                if (!agentReads.TryGetValue(relative, out var source) ||
                    !agentPassages.TryGetValue(relative, out var passages) ||
                    !passages.Any(p => p.Replace("\r\n", "\n").Contains(before.Replace("\r\n", "\n"), StringComparison.Ordinal)))
                    throw new IOException(Ui.T("Lisez le fichier avant de proposer une modification."));
                var proposal = workspace.Propose(source, before, Arg("after"));
                changes.Add(proposal);
                UpdateChanges();
                if (act) { ApplyChange(proposal); agentReads.Remove(relative); agentPassages.Remove(relative); UpdateChanges(); }
                result = Ui.T(proposal.State) + " · " + relative;
                break;
            case "create_file":
                var creation = workspace.ProposeNew(Arg("path"), Arg("content"));
                changes.Add(creation);
                UpdateChanges();
                if (act) { ApplyChange(creation); UpdateChanges(); }
                result = Ui.T(creation.State) + " · " + creation.Before.RelativePath;
                break;
            case "check":
                if (!act) throw new IOException(Ui.T("Action réservée au mode Agir dans ce projet."));
                result = await ExecuteCheck(Arg("kind"), Arg("path"), token);
                break;
            default: throw new IOException(Ui.T("Commande indisponible."));
        }
        if (result.Length > limit) result = result[..limit] + "\n" + Ui.T("Résultats partiels.");
        return result;
    }
}
