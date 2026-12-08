using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Studio;

internal sealed partial class StudioWindow
{
    private sealed record WorkBuffer(string Output = "", string Original = "",
        string Reflection = "", bool ShowReflection = false, SummaryResult? Summary = null, SummaryMode? SummaryDisplay = null);

    private readonly RotateTransform robotRotation = new();
    private readonly Stopwatch robotClock = new();
    private readonly DispatcherTimer robotTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly TextBlock processingStatus = Label("", 14, true);
    private int animatedRequests;

    private readonly ComboBox workspaceTranslation = LanguageSelect("Langue cible de traduction");
    private readonly ComboBox settingsTranslation = LanguageSelect("Langue cible de traduction");
    private readonly TextBox transcript = Multi("Fil de conversation", "", true);
    private readonly Expander snapshot = HistoryPanel("Texte original");
    private readonly Button previous = Action("Fil de conversation");
    private readonly TextBlock responseTitle = Label("Réponse", 18, true);
    private readonly ScrollViewer formattedAnswer = new() { IsVisible = false };
    private readonly Button summarize = Action("Synthèse");
    private readonly Button pageStop = Action("Arrêter");
    private readonly List<TextBlock> toolCaptions = [];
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
        summarize.Click += async (_, _) => await Summarize(Ui.T("Texte saisi"), compose.Text ?? "", result =>
        {
            SetOriginal(result.Source);
            thoughts.Text = "";
            thoughts.IsVisible = false;
            summary.Show(result);
            RenderAnswer();
        });
        foreach (var (button, caption) in new[] { (send, "Envoyer"), (correct, "Corriger"), (rewrite, "Reformuler"),
                     (translate, "Traduire"), (summarize, "Synthèse") })
            toolCaptions.Add(ActionCaption(button, caption));
        workspaceTranslation.SelectedIndex = LanguageIndex(proposalLanguage);
        workspaceTranslation.SelectionChanged += (_, _) =>
            UpdateTranslationLanguage(Ui.Languages[Math.Max(0, workspaceTranslation.SelectedIndex)]);
        workspaceTranslation.MinWidth = 100;
        workspaceTranslation.MaxWidth = 160;
        workspaceTranslation.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(workspaceTranslation, Ui.T("Langue cible de traduction"));
        var tools = Wrap(send, correct, rewrite, Horizontal(translate, workspaceTranslation), summarize);

        var pcAdvice = PcAdviceButton(this, () => PcSettings(ChatTarget(), models.SelectedItem as string, false), models);
        models.MinWidth = 150;
        models.MaxWidth = 290;
        models.PlaceholderText = Ui.T("Modèle conversationnel");
        models.VerticalAlignment = pcAdvice.VerticalAlignment = VerticalAlignment.Center;
        var editor = new Grid { RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 9 };
        editor.Children.Add(Horizontal(ActionGlyph("Reformuler", Muted, 17), Label("Votre demande", 18, true)));
        var input = new Border { Background = Canvas, CornerRadius = new CornerRadius(8), Child = compose };
        Put(editor, input, 1);
        snapshot.Content = original;
        snapshot.IsVisible = false;
        Put(editor, snapshot, 2);
        Put(editor, tools, 3);

        var responseHeader = new Grid { ColumnDefinitions = new("*,Auto") };
        responseHeader.Children.Add(Horizontal(AiRobot(20), responseTitle));
        Put(responseHeader, copy, 0, 1);
        ActionCaption(copy, "Copier");
        var result = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8 };
        result.Children.Add(Vertical(6, responseHeader, summary.Header));
        Put(result, new Grid { Children = { answer, formattedAnswer } }, 1);
        var reflection = HistoryPanel("Réflexion du modèle");
        reflection.Content = thoughts;
        reflection.Bind(IsVisibleProperty, thoughts.GetObservable(IsVisibleProperty));
        Put(result, Vertical(6, reflection, summary.Sources), 2);

        var inputPanel = Panel(editor);
        var responsePanel = Panel(result);
        var grip = Named(new GridSplitter
        {
            Width = 12, Focusable = true, ResizeDirection = GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch
        }, "Ajuster la largeur des panneaux");
        grip.Classes.Add("workspace-splitter");
        var workspace = new Grid { ColumnDefinitions = new("*,12,*"), RowDefinitions = new("*,0") };
        var divider = new Border { Width = 2, Height = 30, Background = Line, CornerRadius = new CornerRadius(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        workspace.Children.Add(inputPanel);
        Put(workspace, grip, 0, 1);
        Put(workspace, divider, 0, 1);
        Put(workspace, responsePanel, 0, 2);
        ToolTip.SetTip(copy, Ui.T("Copier la réponse"));

        ActionCaption(next, "Nouvelle conversation");
        var conversations = Wrap(threads, next);
        conversations.HorizontalAlignment = HorizontalAlignment.Right;
        threads.VerticalAlignment = VerticalAlignment.Center;
        var header = new Grid { ColumnSpacing = 8, RowSpacing = 3 };
        header.Children.Add(Heading("Assistant"));
        header.Children.Add(conversations);
        var modelBar = Vertical(2, Wrap(models, pcAdvice), modelNote);
        ActionCaption(previous, "Fil de conversation");
        previous.IsVisible = false;
        previous.HorizontalAlignment = HorizontalAlignment.Left;
        previous.Click += async (_, _) => await ShowDetail(this, "Fil de conversation", transcript.Text ?? "");
        var layout = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 8 };
        layout.Children.Add(header);
        Put(layout, modelBar, 1);
        Put(layout, workspace, 2);
        Put(layout, previous, 3);
        var scroll = new ScrollViewer { Content = layout, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        bool? wasStacked = null;
        bool? wasCompact = null;
        var leftWidth = new GridLength(1, GridUnitType.Star);
        var rightWidth = leftWidth;
        scroll.SizeChanged += (_, _) => Dispatcher.UIThread.Post(ArrangeAssistant, DispatcherPriority.Loaded);
        return scroll;

        void ArrangeAssistant()
        {
            var width = scroll.Bounds.Width;
            var stacked = width < 690;
            var compact = width < 560;
            if (wasCompact != compact)
            {
                wasCompact = compact;
                header.ColumnDefinitions = new(compact ? "*" : "*,Auto");
                header.RowDefinitions = new(compact ? "Auto,Auto" : "Auto");
                Grid.SetRow(conversations, compact ? 1 : 0);
                Grid.SetColumn(conversations, compact ? 0 : 1);
                conversations.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            }
            if (wasStacked != stacked)
            {
                if (stacked && wasStacked.HasValue)
                {
                    leftWidth = workspace.ColumnDefinitions[0].Width;
                    rightWidth = workspace.ColumnDefinitions[2].Width;
                }
                wasStacked = stacked;
                workspace.RowSpacing = stacked ? 10 : 0;
                workspace.RowDefinitions[0].Height = new GridLength(stacked ? 1.2 : 1, GridUnitType.Star);
                workspace.RowDefinitions[1].Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                workspace.ColumnDefinitions[0].MinWidth = workspace.ColumnDefinitions[2].MinWidth = stacked ? 0 : 275;
                workspace.ColumnDefinitions[0].Width = stacked ? new GridLength(1, GridUnitType.Star) : leftWidth;
                workspace.ColumnDefinitions[1].Width = new GridLength(stacked ? 0 : 12);
                workspace.ColumnDefinitions[2].Width = stacked ? new GridLength(0) : rightWidth;
                grip.IsVisible = divider.IsVisible = !stacked;
                Grid.SetColumnSpan(inputPanel, stacked ? 3 : 1);
                Grid.SetRow(responsePanel, stacked ? 1 : 0);
                Grid.SetColumn(responsePanel, stacked ? 0 : 2);
                Grid.SetColumnSpan(responsePanel, stacked ? 3 : 1);
                workspace.InvalidateMeasure();
            }
            // Bound star rows even when the page itself needs to scroll.
            var minimum = stacked ? (compact ? 850 : 710) : 480;
            layout.Height = Math.Max(scroll.Bounds.Height, minimum);
        }
    }

    private static Expander HistoryPanel(string title) => Named(new Expander
    {
        Header = Label(title), HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Soft
    }, title);

    private void SetOriginal(string text)
    {
        original.Text = text;
        responseTitle.Text = Ui.T(text.Length > 0 ? "Proposition" : "Réponse");
        snapshot.IsExpanded = false;
        snapshot.IsVisible = text.Length > 0;
        ToolTip.SetTip(copy, Ui.T(snapshot.IsVisible ? "Copier la proposition" : "Copier la réponse"));
    }

    private void UpdateStopButtons()
    {
        var request = active ?? localAiWork;
        pageStop.IsEnabled = request is { IsCancellationRequested: false };
        pageStop.IsVisible = request is not null;
    }

    private void UpdateTranslationLanguage(string languageId)
    {
        proposalLanguage = languageId;
        workspaceTranslation.SelectedIndex = settingsTranslation.SelectedIndex = LanguageIndex(languageId);
    }

    private void RenderConversation()
    {
        transcript.Text = string.Join("\n\n", history.Select(message =>
            Ui.T(message.Role == "user" ? "Votre demande" : "Réponse") + "\n" + message.Content));
        previous.IsVisible = history.Count > 0;
    }

    private static ComboBox LanguageSelect(string name) =>
        Select(name, new[] { "Français", "Anglais", "Allemand", "Espagnol", "Italien" }.Select(Ui.T).ToArray());
    private static int LanguageIndex(string id) => Math.Max(0, Array.IndexOf(Ui.Languages, id));

    private void CancelActive()
    {
        if ((active ?? localAiWork) is not { IsCancellationRequested: false } request) return;
        processingStatus.Text = Ui.T("Annulation en cours");
        request.Cancel();
        UpdateStopButtons();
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
        foreach (var rotation in trialRobots) rotation.Angle = 0;
    }

    private static bool SystemAnimationsEnabled() =>
        !OperatingSystem.IsWindows() || !SystemParametersInfo(0x1042, 0, out var enabled, 0) || enabled;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter,
        [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);
}
