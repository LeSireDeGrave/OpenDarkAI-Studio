using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Studio;

internal sealed partial class StudioWindow
{
    private sealed record WorkBuffer(string Input = "", string Output = "", string Original = "",
        string Reflection = "", bool ShowReflection = false);

    private readonly RotateTransform robotRotation = new();
    private readonly Stopwatch robotClock = new();
    private readonly DispatcherTimer robotTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly TextBlock processingStatus = Label("", 14, true);
    private int animatedRequests;

    private readonly Button conversationMode = Action("Conversation"), textModeButton = Action("Travail sur un texte");
    private readonly TextBlock workspaceTitle = Label("Conversation", 19, true);
    private readonly ComboBox workspaceTranslation = LanguageSelect("Langue cible de traduction");
    private readonly ComboBox settingsTranslation = LanguageSelect("Langue cible de traduction");
    private readonly StackPanel translationTarget = Vertical(3, Label("Langue cible de traduction", 14));
    private readonly TextBox transcript = Multi("Fil de conversation", "", true);
    private readonly Grid workspace = new();
    private readonly Grid editor = new() { RowDefinitions = new("Auto,*,Auto,Auto") };
    private readonly Grid result = new() { RowDefinitions = new("Auto,*,Auto") };
    private readonly Grid responseContent = new() { RowDefinitions = new("Auto,*") };
    private readonly ContentControl snapshot = new();
    private readonly ContentControl previous = new();
    private readonly List<TextBlock> toolCaptions = [];
    private readonly WrapPanel tools = new();
    private WorkBuffer conversationWork = new(), textWork = new();
    private bool textMode, positionedForText = true, positionedSideBySide;
    private string selectedTool = "correct";

    private Control Assistant()
    {
        ActionCaption(conversationMode, "Conversation");
        ActionCaption(textModeButton, "Travail sur un texte");
        conversationMode.Click += (_, _) => SetTextMode(false);
        textModeButton.Click += (_, _) => SetTextMode(true);

        var summarize = Action("Synthèse");
        summarize.Click += async (_, _) => await ShowSummary(Ui.T("Texte saisi"), compose.Text ?? "");
        foreach (var (button, caption) in new[] { (correct, "Corriger"), (rewrite, "Reformuler"),
                     (translate, "Traduire"), (summarize, "Synthèse") })
            toolCaptions.Add(ActionCaption(button, caption));
        tools.Children.Add(Wrap(correct, rewrite, translate, summarize));
        workspaceTranslation.SelectedIndex = LanguageIndex(proposalLanguage);
        workspaceTranslation.SelectionChanged += (_, _) =>
            UpdateTranslationLanguage(Ui.Languages[Math.Max(0, workspaceTranslation.SelectedIndex)]);
        workspaceTranslation.MaxWidth = 250;
        workspaceTranslation.HorizontalAlignment = HorizontalAlignment.Left;
        translationTarget.Children.Add(workspaceTranslation);

        var inputTitle = Label("Votre demande", 16, true);
        inputTitle.MinHeight = 44;
        editor.Children.Add(inputTitle);
        Put(editor, compose, 1);
        Put(editor, Wrap(send), 2);

        var responseTitle = Label("Réponse", 16, true);
        result.Children.Add(Wrap(responseTitle, copy));
        responseContent.Children.Add(previous);
        Put(responseContent, answer, 1);
        Put(result, responseContent, 1);
        snapshot.Content = Vertical(4, Label("Texte original", 14, true), original);
        Put(editor, snapshot, 3);
        Put(result, thoughts, 2);

        original.TextChanged += (_, _) => UpdateSnapshot();
        var pcAdvice = PcAdviceButton(this, () => PcSettings(ChatTarget(), models.SelectedItem as string, false), models, followAppearance: true);
        var setup = Vertical(7, Heading("Assistant"),
            Wrap(conversationMode, textModeButton, threads, next),
            Wrap(Vertical(3, Label("Modèle conversationnel", 14), Wrap(models, pcAdvice)), modelNote),
            workspaceTitle, Wrap(tools, translationTarget));
        models.MaxWidth = 460;
        models.HorizontalAlignment = HorizontalAlignment.Left;
        var grid = new Grid { RowDefinitions = new("Auto,*"), MaxWidth = 1050 };
        grid.Children.Add(setup);
        Put(grid, workspace, 1);
        workspace.Children.Add(editor);
        workspace.Children.Add(result);
        workspace.SizeChanged += (_, _) => PositionWorkspace();
        workspaceTitle.PropertyChanged += (_, _) =>
        {
            inputTitle.Text = Ui.T(textMode ? "Votre texte" : "Votre demande");
            responseTitle.Text = Ui.T(textMode ? "Proposition" : "Réponse");
        };
        UpdateWorkspace();
        return new ScrollViewer { Content = grid };
    }

    private void PositionWorkspace()
    {
        var compare = textMode && workspace.Bounds.Width >= 670;
        var columns = compare ? "*,*" : "*";
        var rows = compare ? "*" : textMode ? "Auto,*" : "*,Auto";
        if (positionedForText != textMode || positionedSideBySide != compare)
        {
            workspace.ColumnDefinitions = new ColumnDefinitions(columns);
            workspace.RowDefinitions = new RowDefinitions(rows);
            positionedForText = textMode;
            positionedSideBySide = compare;
        }
        Grid.SetRow(editor, textMode ? 0 : 1);
        Grid.SetRow(result, textMode && !compare ? 1 : 0);
        Grid.SetColumn(result, compare ? 1 : 0);
        editor.Margin = compare ? new Thickness(0, 0, 10, 0) : new Thickness(0, 6, 0, 0);
        compose.MaxHeight = textMode ? 230 : 132;
        compose.MinHeight = textMode ? 136 : 60;
    }

    private void SetTextMode(bool value)
    {
        if (textMode == value) return;
        var current = new WorkBuffer(compose.Text ?? "", answer.Text ?? "", original.Text ?? "",
            thoughts.Text ?? "", thoughts.IsVisible);
        if (textMode) textWork = current; else conversationWork = current;
        textMode = value;
        var saved = textMode ? textWork : conversationWork;
        compose.Text = saved.Input;
        answer.Text = saved.Output;
        original.Text = saved.Original;
        thoughts.Text = saved.Reflection;
        thoughts.IsVisible = saved.ShowReflection;
        copy.IsEnabled = saved.Output.Length > 0;
        UpdateWorkspace();
    }

    private void UpdateWorkspace()
    {
        tools.IsVisible = textMode;
        ToolTip.SetTip(copy, Ui.T(textMode ? "Copier la proposition" : "Copier la réponse"));
        send.IsVisible = !textMode && active is null;
        threads.IsVisible = next.IsVisible = !textMode;
        conversationMode.Background = textMode ? Soft : NightTheme.Brush("Selection");
        textModeButton.Background = textMode ? NightTheme.Brush("Selection") : Soft;
        previous.IsVisible = !textMode;
        answer.MinHeight = textMode ? 160 : 90;
        answer.MaxHeight = textMode ? 380 : 230;
        SelectTool(selectedTool);
        UpdateSnapshot();
        PositionWorkspace();
    }

    private void UpdateSnapshot() =>
        snapshot.IsVisible = textMode && !string.IsNullOrEmpty(original.Text);

    private void SelectTool(string action)
    {
        selectedTool = action;
        workspaceTitle.Text = Ui.T(!textMode ? "Conversation" : action switch
        { "rewrite" => "Reformuler", "translate" => "Traduire", _ => "Corriger" });
        correct.Background = textMode && action == "correct" ? NightTheme.Brush("Selection") : Soft;
        rewrite.Background = textMode && action == "rewrite" ? NightTheme.Brush("Selection") : Soft;
        translate.Background = textMode && action == "translate" ? NightTheme.Brush("Selection") : Soft;
        UpdateTranslationLanguage(proposalLanguage);
    }

    private void UpdateTranslationLanguage(string languageId)
    {
        proposalLanguage = languageId;
        workspaceTranslation.SelectedIndex = settingsTranslation.SelectedIndex = LanguageIndex(languageId);
        translationTarget.IsVisible = textMode;
    }

    private void RenderConversation(int count, string? pending)
    {
        var messages = history.Take(count);
        if (pending is not null) messages = messages.Append(new Odai.Message("user", pending));
        transcript.Text = string.Join("\n\n", messages.Select(message =>
            Ui.T(message.Role == "user" ? "Votre demande" : "Réponse") + "\n" + message.Content));
        transcript.MaxHeight = 210;
        previous.Content = count == 0 && pending is null ? null : transcript;
        transcript.CaretIndex = transcript.Text.Length;
    }

    private static ComboBox LanguageSelect(string name) =>
        Select(name, new[] { "Français", "Anglais", "Allemand", "Espagnol", "Italien" }.Select(Ui.T).ToArray());
    private static int LanguageIndex(string id) => Math.Max(0, Array.IndexOf(Ui.Languages, id));

    private void CancelActive()
    {
        if (active is not { IsCancellationRequested: false } request) return;
        processingStatus.Text = Ui.T("Annulation en cours");
        stop.IsEnabled = false;
        request.Cancel();
    }

    private void ReportResponse()
    {
        if (active is { IsCancellationRequested: false })
            processingStatus.Text = Ui.T("Réponse en cours");
    }

    private IDisposable AnimateResponse()
    {
        animatedRequests++;
        UpdateRobot();
        return new AnimationLease(this);
    }

    private sealed class AnimationLease(StudioWindow owner) : IDisposable
    {
        public void Dispose()
        {
            owner.animatedRequests--;
            owner.UpdateRobot();
        }
    }

    private void UpdateRobot()
    {
        if (!shuttingDown && animatedRequests > 0 && appearance.AnimateRobot && SystemAnimationsEnabled())
        {
            if (!robotClock.IsRunning)
            {
                robotClock.Restart();
                robotTimer.Start();
            }
            return;
        }
        robotTimer.Stop();
        robotClock.Reset();
        robotRotation.Angle = 0;
    }

    private static bool SystemAnimationsEnabled() =>
        !OperatingSystem.IsWindows() || !SystemParametersInfo(0x1042, 0, out var enabled, 0) || enabled;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter,
        [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);
}
