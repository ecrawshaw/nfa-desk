using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NFADesk.Core;

namespace NFADesk.Views;

public sealed class GuiSessionView : UserControl
{
    private static readonly IBrush[] AnsiOnLight = Palette(
        ["#242424", "#A82020", "#20732C", "#8B5800", "#264EB0", "#8B3294", "#006F73", "#505050",
         "#737373", "#B62B2B", "#26762F", "#855900", "#345ABF", "#9C3397", "#00727C", "#101010"]);
    private static readonly IBrush[] AnsiOnDark = Palette(
        ["#999999", "#F57B7B", "#7ED686", "#E6BA62", "#89A9FF", "#E495DA", "#75CFD6", "#D0D0D0",
         "#ADADAD", "#FFA2A2", "#A5EAA5", "#F6D38B", "#ACC0FF", "#F3B3EF", "#9FE3EC", "#F8F8F8"]);

    private readonly GuiSession session;
    private readonly ScrollViewer promptHost = new()
    {
        IsVisible = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private readonly TextBlock status = LibraryParts.Secondary("");
    private readonly Border statusRow;
    private readonly SelectableTextBlock transcript = new()
    {
        FontFamily = FontFamily.Parse("Consolas, Menlo, monospace"),
        FontSize = 12, Padding = new Thickness(16), TextWrapping = TextWrapping.NoWrap
    };
    private readonly ScrollViewer log;
    private readonly Grid filingLayout = new() { RowDefinitions = new RowDefinitions("*,Auto,Auto") };
    private readonly ContentControl filingHost = new();
    private FilingPanel? filingPanel;
    private readonly Button toggle;
    private bool showTranscript;
    private BridgePrompt? displayedPrompt;
    private IReadOnlyList<LogLine> displayedLines = [];
    private bool scrollPending;

    public GuiSessionView(GuiSession session)
    {
        this.session = session;
        log = new ScrollViewer
        {
            Content = transcript, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        toggle = ViewParts.Button("Show transcript", () => { showTranscript = !showTranscript; UpdateFiling(); });
        toggle.Margin = new Thickness(16, 6);
        Grid.SetRow(toggle, 1);
        filingLayout.Children.AddRange([filingHost, toggle, log]);
        var spinner = new ProgressBar { Width = 48, IsIndeterminate = true, VerticalAlignment = VerticalAlignment.Center };
        var statusItems = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        Grid.SetColumn(status, 1);
        statusItems.Children.AddRange([spinner, status]);
        statusRow = new Border { Padding = new Thickness(16, 8), Child = statusItems };
        Grid.SetRow(statusRow, 1);
        Grid.SetRow(promptHost, 2);
        Content = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto"), Children = { filingLayout, statusRow, promptHost } };
        SizeChanged += (_, e) => ResizePrompt(e.NewSize.Height);
        ActualThemeVariantChanged += (_, _) =>
        {
            transcript.Inlines?.Clear();
            displayedLines = [];
            UpdateLog();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        session.PropertyChanged += SessionChanged;
        UpdateFiling();
        UpdateStatus();
        UpdatePrompt();
        UpdateLog();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        session.PropertyChanged -= SessionChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void SessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GuiSession.Filing): UpdateFiling(); break;
            case nameof(GuiSession.Status): UpdateStatus(); break;
            case nameof(GuiSession.Prompt): UpdatePrompt(); break;
            case nameof(GuiSession.Lines): UpdateLog(); break;
        }
    }

    private void UpdateFiling()
    {
        var filing = session.Filing;
        var hasFiling = filing is not null && (filing.Groups.Count > 0 || filing.YourTurn);
        if (hasFiling && filing is not null)
        {
            if (filingPanel is null) filingHost.Content = filingPanel = new FilingPanel(filing);
            else filingPanel.Update(filing);
        }
        filingHost.IsVisible = hasFiling;
        toggle.IsVisible = hasFiling;
        toggle.Content = showTranscript ? "Hide transcript" : "Show transcript";
        log.IsVisible = !hasFiling || showTranscript;
        log.Height = hasFiling ? 180 : double.NaN;
        Grid.SetRow(log, hasFiling ? 2 : 0);
        ScrollToLatest();
    }

    private void UpdateStatus()
    {
        status.Text = session.Status;
        statusRow.IsVisible = session.Status is not null;
        ResizePrompt(Bounds.Height);
    }

    private void UpdatePrompt()
    {
        var current = session.Prompt;
        if (ReferenceEquals(current, displayedPrompt)) return;
        displayedPrompt = current;
        promptHost.Content = current is { Secret: false } ? new PromptCard(current, session) : null;
        promptHost.IsVisible = promptHost.Content is not null;
        promptHost.Offset = default;
        ScrollToLatest();
    }

    private void ResizePrompt(double availableHeight) =>
        promptHost.MaxHeight = Math.Max(0, availableHeight - (statusRow.IsVisible ? Math.Max(32, statusRow.Bounds.Height) : 0));

    private void UpdateLog()
    {
        var lines = session.Lines;
        var inlines = transcript.Inlines!;
        var shared = 0;
        while (shared < displayedLines.Count && shared < lines.Count && ReferenceEquals(displayedLines[shared], lines[shared]))
            shared++;
        while (inlines.Count > shared) inlines.RemoveAt(inlines.Count - 1);
        var palette = ActualThemeVariant == ThemeVariant.Dark ? AnsiOnDark : AnsiOnLight;
        for (var i = shared; i < lines.Count; i++)
        {
            var line = new Span();
            if (i > 0) line.Inlines.Add(new LineBreak());
            if (lines[i].Runs.Count == 0) line.Inlines.Add(new Run(" "));
            foreach (var run in lines[i].Runs)
            {
                var style = run.Style;
                var text = new Run(run.Text)
                {
                    FontWeight = style.Bold ? FontWeight.Bold : FontWeight.Normal,
                    FontStyle = style.Italic ? FontStyle.Italic : FontStyle.Normal
                };
                if (style.Color is >= 0 and < 16) text.Foreground = palette[style.Color.Value];
                else if (style.Dim) text.Foreground = ViewParts.ThemeBrush("TextFillColorSecondaryBrush");
                if (style.Underline) text.TextDecorations = TextDecorations.Underline;
                line.Inlines.Add(text);
            }
            inlines.Add(line);
        }
        displayedLines = lines;
        ScrollToLatest();
    }

    private static IBrush[] Palette(string[] colors) =>
        colors.Select(color => new SolidColorBrush(Color.Parse(color))).ToArray();

    private void ScrollToLatest()
    {
        if (scrollPending || !log.IsAttachedToVisualTree()) return;
        scrollPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            scrollPending = false;
            var x = log.Offset.X;
            log.ScrollToEnd();
            log.Offset = new Vector(x, log.Offset.Y);
        }, DispatcherPriority.Loaded);
    }
}
