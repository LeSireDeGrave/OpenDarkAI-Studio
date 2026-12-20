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
    private readonly RotateTransform robotRotation = new();
    private readonly Stopwatch robotClock = new();
    private readonly DispatcherTimer robotTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly TextBlock processingStatus = Label("", 14, true);
    private int animatedRequests;

    private readonly Button summarize = Action("Synthèse");
    private readonly TextBlock responseTitle = Label("Réponse", 16, true);
    private readonly ComboBox workspaceTranslation = LanguageSelect("Langue cible de traduction");
    private readonly ComboBox settingsTranslation = LanguageSelect("Langue cible de traduction");
    private readonly StackPanel translationTarget = Vertical(3, Label("Langue cible de traduction", 14));
    private readonly TextBox transcript = Multi("Fil de conversation", "", true);
    private readonly MarkdownView markdown = new() { PremiumPresentation = false };
    private readonly GridSplitter assistantSplitter = new() { Height = 7, ResizeDirection = GridResizeDirection.Rows,
        ResizeBehavior = GridResizeBehavior.PreviousAndNext, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock chatHint = Label(ChatInput.Hint, 13, false, Muted);
    private readonly Grid workspace = new()
    {
        RowDefinitions = new("3*,7,1.35*")
        {
            [2] = new RowDefinition(new GridLength(1.35, GridUnitType.Star)) { MinHeight = 210 }
        }
    };
    private readonly Grid editor = new() { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8 };
    private readonly Grid result = new() { RowDefinitions = new("Auto,*,Auto") };
    private readonly Grid responseContent = new() { RowDefinitions = new("Auto,*") };
    private readonly ContentControl snapshot = new();
    private readonly Expander previous = new() { Header = Ui.T("Fil de conversation"), IsVisible = false, IsExpanded = true };
    private readonly List<TextBlock> toolCaptions = [];
    private string selectedTool = "chat";
    private SummaryPresentation? assistantSummary;

    private Control Assistant()
    {
        var summary = new SummaryPresentation(this, (text, title) =>
        {
            answer.Text = text;
            responseTitle.Text = title;
            copy.IsEnabled = text.Length > 0;
        });
        assistantSummary = summary;
        summarize.Click += async (_, _) => await SummarizeAssistant();
        foreach (var (button, caption) in new[] { (send, "Envoyer"), (correct, "Corriger"), (rewrite, "Reformuler"),
                     (translate, "Traduire"), (summarize, "Synthèse") })
            toolCaptions.Add(ActionCaption(button, caption));
        workspaceTranslation.SelectedIndex = LanguageIndex(proposalLanguage);
        workspaceTranslation.SelectionChanged += (_, _) =>
            UpdateTranslationLanguage(Ui.Languages[Math.Max(0, workspaceTranslation.SelectedIndex)]);
        workspaceTranslation.MaxWidth = 250;
        workspaceTranslation.HorizontalAlignment = HorizontalAlignment.Left;
        translationTarget.Children.Add(workspaceTranslation);

        var inputTitle = Label("Votre demande", 16, true);
        inputTitle.MinHeight = 44;
        editor.Children.Add(Wrap(inputTitle, ChatInput.Edges(() => ChatInput.Scroller(compose))));
        Put(editor, compose, 1);
        Put(editor, Vertical(5, Wrap(send, correct, rewrite, translate, summarize, translationTarget), chatHint), 2);

        ActionCaption(copy, "Copier");
        result.Children.Add(Vertical(4, Wrap(responseTitle, copy, ChatInput.Edges(() =>
            selectedTool != "chat" ? ChatInput.Scroller(answer) : markdown)), summary.Header));
        responseContent.Children.Add(previous);
        Put(responseContent, answer, 1);
        Put(responseContent, markdown, 1);
        answer.TextChanged += (_, _) => RenderMarkdown();
        Put(result, responseContent, 1);
        snapshot.Content = Vertical(4, Label("Texte original", 14, true), original);
        Put(result, Vertical(5, snapshot, thoughts, summary.Sources), 2);

        original.TextChanged += (_, _) => UpdateSnapshot();
        var pcAdvice = PcAdviceButton(this, () => PcSettings(ChatTarget(), models.SelectedItem as string, false), models, followAppearance: true);
        var setup = Vertical(7, Heading("Assistant"),
            Wrap(threads, next),
            Wrap(Vertical(3, Label("Modèle conversationnel", 14), Wrap(models, pcAdvice)), modelNote));
        models.MaxWidth = 460;
        models.HorizontalAlignment = HorizontalAlignment.Left;
        var grid = new Grid { RowDefinitions = new("Auto,*"), MaxWidth = 1050 };
        grid.Children.Add(setup);
        Put(grid, workspace, 1);
        workspace.Children.Add(result);
        Put(workspace, assistantSplitter, 1);
        Put(workspace, editor, 2);
        editor.Margin = new Thickness(0, 4, 0, 0);
        compose.MinHeight = 55;
        compose.MaxHeight = double.PositiveInfinity;
        UpdateWorkspace();
        return grid;
    }

    private Task SummarizeAssistant() => Summarize(Ui.T("Texte saisi"), compose.Text ?? "", summary =>
    {
        SelectTool("summary");
        RenderConversation(history.Count, null);
        original.Text = summary.Source;
        thoughts.Text = "";
        thoughts.IsVisible = false;
        assistantSummary!.Show(summary);
    });

    private static Expander HistoryPanel(string title) => Named(new Expander
    {
        Header = Label(title), HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Soft
    }, title);

    private void UpdateWorkspace()
    {
        var proposal = selectedTool != "chat";
        responseTitle.Text = Ui.T(proposal ? "Proposition" : "Réponse");
        ToolTip.SetTip(copy, Ui.T(proposal ? "Copier la proposition" : "Copier la réponse"));
        answer.IsVisible = proposal;
        markdown.IsVisible = !proposal;
        previous.IsVisible = proposal && !string.IsNullOrEmpty(transcript.Text);
        answer.MinHeight = 55;
        answer.MaxHeight = double.PositiveInfinity;
        RenderMarkdown();
        UpdateSnapshot();
    }

    private void UpdateSnapshot() =>
        snapshot.IsVisible = selectedTool != "chat" && !string.IsNullOrEmpty(original.Text);

    private void SelectTool(string action)
    {
        selectedTool = action;
        correct.Background = action == "correct" ? NightTheme.Brush("Selection") : Soft;
        rewrite.Background = action == "rewrite" ? NightTheme.Brush("Selection") : Soft;
        translate.Background = action == "translate" ? NightTheme.Brush("Selection") : Soft;
        UpdateWorkspace();
    }

    private void UpdateTranslationLanguage(string languageId)
    {
        proposalLanguage = languageId;
        workspaceTranslation.SelectedIndex = settingsTranslation.SelectedIndex = LanguageIndex(languageId);
    }

    private void RenderConversation(int count, string? pending)
    {
        var messages = history.Take(count);
        if (pending is not null) messages = messages.Append(new Odai.Message("user", pending));
        transcript.Text = string.Join("\n\n", messages.Select(message =>
            Ui.T(message.Role == "user" ? "Votre demande" : "Réponse") + "\n" + message.Content));
        transcript.MaxHeight = 210;
        previous.Content = count == 0 && pending is null ? null : transcript;
        previous.IsVisible = selectedTool != "chat" && previous.Content is not null;
        transcript.CaretIndex = transcript.Text.Length;
        RenderMarkdown();
    }


    private static ComboBox LanguageSelect(string name) =>
        Select(name, new[] { "Français", "Anglais", "Allemand", "Espagnol", "Italien" }.Select(Ui.T).ToArray());
    private static int LanguageIndex(string id) => Math.Max(0, Array.IndexOf(Ui.Languages, id));

    private void CancelActive()
    {
        if ((active ?? localAiWork) is not { IsCancellationRequested: false } request) return;
        processingStatus.Text = Ui.T("Annulation en cours");
        stop.IsEnabled = false;
        premiumStop.IsEnabled = false;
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
