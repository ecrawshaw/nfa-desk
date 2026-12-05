using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Views;

public sealed class RunModeView : UserControl
{
    private readonly ActiveRun run;
    private readonly IReadOnlyList<InventoryItem> items;
    private readonly Action<string> openPath;
    private readonly Action<string> revealPath;
    private readonly bool preview;
    private readonly Button stop;
    private readonly Button force;
    private readonly Button done;
    private readonly Button footerDone;
    private readonly TextBlock progressText = RunParts.Text(null, 11, quiet: true);
    private readonly ProgressBar progress = new() { Maximum = 1 };
    private readonly StackPanel sessionRows = RunParts.Stack(5);
    private readonly ContentControl outcomeHeading = StretchHost();
    private readonly ContentControl liveHeading = StretchHost();
    private readonly ContentControl liveStatus = StretchHost();
    private readonly TextBlock spinnerText = RunParts.Text(null, 13, quiet: true);
    private readonly Control liveSpinner;
    private readonly StackPanel liveNotes = RunParts.Stack(10);
    private readonly StackPanel live;
    private readonly ContentControl outcome = StretchHost();
    private readonly StackPanel activityRows = RunParts.Stack(13);
    private readonly ScrollViewer activityScroll;
    private readonly ContentControl readBack = StretchHost();
    private bool renderPending;
    private int displayedActivity;
    private FilingState.Group? displayedReadBack;
    private int displayedReadCount;

    private FilingJob Job => run.Job;

    public RunModeView(ActiveRun run, IReadOnlyList<InventoryItem> items, Action done, Action<string> openPath,
        Action<string> revealPath, Action? stop = null, Action<int, string>? answer = null, bool preview = false)
    {
        this.run = run;
        this.items = items;
        this.openPath = openPath;
        this.revealPath = revealPath;
        this.preview = preview;

        this.stop = RunParts.Button("Stop run", async () => await RunStopActions.StopAsync(this, stop ?? Job.Interrupt));
        force = RunParts.Button("Force quit…", async () => await RunStopActions.ForceQuitAsync(this, Job));
        this.done = RunParts.Button("Done", done, accent: true);
        this.done.IsDefault = true;
        footerDone = RunParts.Button("Done", done);
        footerDone.IsCancel = true;
        liveSpinner = ViewParts.Row(RunParts.Spinner(), spinnerText);
        live = RunParts.Stack(24, liveHeading, liveStatus, new JobQuestionView(Job, answer), liveSpinner, liveNotes);
        activityScroll = RunParts.Scroll(activityRows);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("218,1,*,1,270") };
        AddColumn(body, 0, SessionColumn());
        AddColumn(body, 1, new Border { Classes = { "rule" } });
        AddColumn(body, 2, CenterColumn());
        AddColumn(body, 3, new Border { Classes = { "rule" } });
        AddColumn(body, 4, ActivityColumn());

        var header = TopBar();
        var footer = Footer();
        var topRule = RunParts.Rule();
        var bottomRule = RunParts.Rule();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(topRule, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(bottomRule, Dock.Bottom);
        Content = new DockPanel { Children = { header, topRule, footer, bottomRule, body } };
        Render();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Job.PropertyChanged += JobChanged;
        Job.AttentionRequested += RequestAttention;
        Render();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Job.PropertyChanged -= JobChanged;
        Job.AttentionRequested -= RequestAttention;
        base.OnDetachedFromVisualTree(e);
    }

    private void RequestAttention()
    {
        if (TopLevel.GetTopLevel(this)?.TryGetPlatformHandle() is { Handle: var handle })
            Platform.RequestRunAttention(handle);
    }

    private void JobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (renderPending) return;
        renderPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            renderPending = false;
            if (this.IsAttachedToVisualTree()) Render();
        });
    }

    private void Render()
    {
        var state = new RunPresentation(run);
        stop.IsVisible = Job.Running;
        stop.IsEnabled = !Job.StopRequested;
        stop.Content = Job.CanForceQuit ? "Still stopping…" : Job.StopRequested ? "Stopping…" : "Stop run";
        force.IsVisible = Job.Running && Job.CanForceQuit;
        done.IsVisible = footerDone.IsVisible = !Job.Running;
        progress.Value = state.Progress;
        progressText.Text = state.IsFiling ? $"{state.Completed.Count} of {run.Serials.Count} complete"
            : $"{state.CompleteSections} sections complete";

        RenderSession(state);
        RenderActivity(state);
        live.IsVisible = Job.Running;
        outcome.IsVisible = outcomeHeading.IsVisible = !Job.Running;
        if (Job.Running) RenderLive(state);
        else
        {
            outcomeHeading.Content = RunParts.Stack(11, Eyebrow("SESSION ENDED"),
                RunParts.Selectable($"{(state.NeedsAttention ? "⚠" : "✓")}  {state.OutcomeTitle}", 25, true));
            outcome.Content = Outcome(state);
        }
    }

    private Control TopBar()
    {
        var (badge, color, tint) = run.Kind switch
        {
            RunKind.File => ("Live filing", RunParts.Red, RunParts.RedTint),
            RunKind.Practice => ("Practice: nothing is submitted", RunParts.Green, RunParts.GreenTint),
            _ => ("Read-only", null, RunParts.Panel)
        };
        var badgeView = RunParts.Card(RunParts.Text(badge, 12, true, color), 6, tint);
        var actions = ViewParts.Row(badgeView, stop, force, done);
        actions.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Classes = { "surface" }, Padding = new Thickness(24, 12),
            Child = RunParts.Right(RunParts.Text($"▷  {run.Kind.Title()}", 16, true), actions)
        };
    }

    private Control SessionColumn()
    {
        var isFiling = run.Kind is RunKind.File or RunKind.Practice;
        var count = run.Serials.Count;
        var title = isFiling ? $"{count} Form 1 application{(count == 1 ? "" : "s")}"
            : run.Kind == RunKind.Approvals ? "Approval check" : "CLEO packet session";
        AutomationProperties.SetName(progress, "Overall progress");
        var summary = RunParts.Stack(8, Eyebrow(run.Kind == RunKind.Practice ? "PRACTICE SESSION" : "CURRENT SESSION"),
            RunParts.Text(title, 15, true), RunParts.Text($"Started {run.Started:MMM d, yyyy}, {run.Started:t}", 12, quiet: true),
            progress, progressText);
        summary.Margin = new Thickness(16, 22, 16, 13);
        DockPanel.SetDock(summary, Dock.Top);
        sessionRows.Margin = new Thickness(12, 0, 12, 12);
        return new Border
        {
            Classes = { "surface" },
            Child = new DockPanel { Children = { summary, RunParts.Scroll(sessionRows) } }
        };
    }

    private void RenderSession(RunPresentation state)
    {
        sessionRows.Children.Clear();
        if (state.IsFiling)
        {
            foreach (var serial in run.Serials)
            {
                var (text, tone) = state.SerialStatus(serial);
                var (icon, color) = tone switch
                {
                    RunPresentation.Tone.Success => ("✓", RunParts.Green),
                    RunPresentation.Tone.Failure => ("⚠", RunParts.Red),
                    RunPresentation.Tone.Active => ("◷", RunParts.Blue),
                    _ => ("○", null)
                };
                var row = StatusRow(icon, color, serial, text, mono: true);
                var active = serial == state.CurrentSerial && Job.Running;
                sessionRows.Children.Add(RunParts.Card(row, 10,
                    active ? RunParts.BlueTint : Brushes.Transparent, active ? ViewParts.ThemeBrush("CardStrokeColorDefaultBrush") : null));
            }
            return;
        }

        if (state.Pages.Count == 0)
            sessionRows.Children.Add(RunParts.Card(RunParts.Text(Job.Running ? "Preparing the session" : "Session ended", 13, quiet: true), 10));
        foreach (var page in state.Pages)
        {
            var waiting = page.State == FilingState.PageState.Running && (Job.Progress.YourTurn || Job.Question is not null);
            var (icon, color, text) = page.State switch
            {
                FilingState.PageState.Ok => ("✓", RunParts.Green, "Complete"),
                FilingState.PageState.Failed => ("×", RunParts.Red, "Failed"),
                FilingState.PageState.Stopped => ("−", null, "Stopped"),
                _ => ("◷", null, waiting ? "Waiting for you" : "In progress")
            };
            sessionRows.Children.Add(RunParts.Card(StatusRow(icon, color, page.Name, text), 10, Brushes.Transparent));
        }
    }

    private static Control StatusRow(string icon, IBrush? color, string title, string text, bool mono = false)
    {
        var marker = RunParts.Text(icon, 14, true, color, quiet: color is null);
        marker.Width = 23;
        DockPanel.SetDock(marker, Dock.Left);
        return new DockPanel
        {
            Children = { marker, RunParts.Stack(4, RunParts.Text(title, 13, true, mono: mono),
                RunParts.Text(text, 12, color: color, quiet: color is null)) }
        };
    }

    private Control CenterColumn()
    {
        outcomeHeading.Padding = new Thickness(30, 24, 30, 16);
        outcomeHeading.BorderThickness = new Thickness(0, 0, 0, 1);
        outcomeHeading.BorderBrush = RunParts.Line;
        DockPanel.SetDock(outcomeHeading, Dock.Top);
        var body = RunParts.Stack(0, live, outcome);
        body.Margin = new Thickness(30);
        return new DockPanel { Children = { outcomeHeading, RunParts.Scroll(body) } };
    }

    private void RenderLive(RunPresentation state)
    {
        liveHeading.Content = state.IsFiling && state.CurrentSerial is { } serial
            ? FilingHeading(state, serial)
            : RunParts.Stack(10, Eyebrow("READ-ONLY SESSION"), RunParts.Text(run.Kind.Title(), 31, true),
                RunParts.Text(state.Pages.LastOrDefault()?.Name ?? state.PhaseTitle, quiet: true));

        if (state.IsFiling && Job.Progress.CurrentGroupComplete)
            liveStatus.Content = RunParts.Card(RunParts.Stack(8,
                RunParts.Text(Job.Progress.Groups.LastOrDefault()?.Number is null ? "✓  Complete" : "✓  Submitted", 20, true, RunParts.Green),
                RunParts.Text(state.PhaseTitle, quiet: true)), 22, RunParts.GreenTint);
        else if (state.WaitingForBrowser)
            liveStatus.Content = YourTurn(state);
        else liveStatus.Content = null;
        liveStatus.IsVisible = liveStatus.Content is not null;
        liveSpinner.IsVisible = Job.StopRequested || (!Job.Progress.CurrentGroupComplete && !state.WaitingForBrowser && Job.Question is null);
        spinnerText.Text = Job.StopRequested ? "Logging out and saving progress…" : state.Pages.LastOrDefault()?.Name ?? state.PhaseTitle;

        liveNotes.Children.Clear();
        if ((Job.Error ?? Job.ProcessError) is { } error)
            liveNotes.Children.Add(FilingControls.ErrorNotice(error));
        if (Job.Progress.Groups.LastOrDefault() is { } group)
            foreach (var note in group.Notes) liveNotes.Children.Add(Note(note));
        liveNotes.IsVisible = liveNotes.Children.Count > 0;
    }

    private Control FilingHeading(RunPresentation state, string serial)
    {
        var eyebrow = Eyebrow($"ITEM {Array.IndexOf(run.Serials.ToArray(), serial) + 1} OF {run.Serials.Count}");
        Control label = eyebrow;
        if (items.FirstOrDefault(item => item.Serial == serial) is { } item)
        {
            var model = string.IsNullOrEmpty(item.Model) ? "Model not specified" : item.Model;
            var display = string.IsNullOrEmpty(item.Caliber) ? model : $"{model} · {item.Caliber}";
            label = RunParts.Right(eyebrow, RunParts.Card(RunParts.Text(display, 12, quiet: true), 5));
        }

        return RunParts.Stack(10, label, RunParts.Selectable(serial, 30, true, mono: true),
            RunParts.Text(state.PhaseTitle, quiet: true), Stepper(state));
    }

    private Control Stepper(RunPresentation state)
    {
        var steps = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*") };
        foreach (var step in Enum.GetValues<FilingState.RunStep>())
        {
            var complete = Job.Progress.StepComplete(step, Job.Phase);
            var active = step == state.Step && !complete;
            var markerText = RunParts.Text(complete ? "✓" : ((int)step + 1).ToString(), 12, true,
                color: active ? ViewParts.ThemeBrush("TextOnAccentFillColorPrimaryBrush") : complete ? RunParts.Green : null, quiet: !active && !complete);
            markerText.HorizontalAlignment = HorizontalAlignment.Center;
            markerText.VerticalAlignment = VerticalAlignment.Center;
            var marker = new Border
            {
                Width = 27, Height = 27, CornerRadius = new CornerRadius(14),
                HorizontalAlignment = HorizontalAlignment.Center, Background = active ? ViewParts.ThemeBrush("AccentFillColorDefaultBrush") : RunParts.Panel,
                Child = markerText
            };
            var title = RunParts.Text(step.Title(), 11, color: active ? RunParts.Blue : null, quiet: !active);
            title.TextAlignment = TextAlignment.Center;
            var cell = RunParts.Stack(6, marker, title);
            AutomationProperties.SetName(cell, $"{step.Title()}, {(complete ? "complete" : active ? "current step" : "up next")}");
            AddColumn(steps, (int)step, cell);
        }
        steps.Margin = new Thickness(0, 8);
        return steps;
    }

    private Control YourTurn(RunPresentation state)
    {
        var signing = state.Step == FilingState.RunStep.Sign;
        var description = signing
            ? "1. Enter the 6-digit code from your email and click Verify.\n2. Enter your eForms PIN and click Submit."
            : "Sign in to eForms and enter the emailed code there when asked. Your login stays in the browser.";
        var card = RunParts.Stack(14, RunParts.Text("●  YOUR TURN", 11, true, RunParts.Blue),
            RunParts.Text(state.BrowserHeading, 22, true), RunParts.Card(RunParts.Text(description, quiet: true)));
        if (signing)
            card.Children.Add(RunParts.Text(
                "We're waiting for eForms' confirmation (up to 15 minutes). If eForms says the PIN is wrong, just enter it again there.", 13, quiet: true));
        if (!preview && Platform.FindBrowserWindow() != IntPtr.Zero)
            card.Children.Add(RunParts.Button("Bring browser forward", Platform.BringBrowserForward, accent: true));

        card.Children.Add(RunParts.Text("Login, email codes, PIN and SSN stay in the browser.", 11, quiet: true));
        return RunParts.Card(card, 22, RunParts.BlueTint, ViewParts.ThemeBrush("CardStrokeColorDefaultBrush"));
    }

    private Control ActivityColumn()
    {
        var title = RunParts.Stack(5, RunParts.Text("Activity & checks", 16, true),
            RunParts.Text("Read back. Compare. Confirm.", 12, quiet: true));
        title.Margin = new Thickness(0, 0, 0, 9);
        activityRows.Margin = new Thickness(0, 8);
        readBack.Margin = new Thickness(0, 10, 0, 0);
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(readBack, Dock.Bottom);
        return new Border
        {
            Classes = { "surface" },
            Padding = new Thickness(18),
            Child = new DockPanel { Children = { title, readBack, activityScroll } }
        };
    }

    private void RenderActivity(RunPresentation state)
    {
        if (Job.Activity.Count == 0)
        {
            if (displayedActivity != 0 || activityRows.Children.Count == 0)
            {
                activityRows.Children.Clear();
                activityRows.Children.Add(RunParts.Text("Starting the helper…", 12, quiet: true));
                displayedActivity = 0;
            }
        }
        else
        {
            if (displayedActivity == 0 || displayedActivity > Job.Activity.Count)
            {
                activityRows.Children.Clear();
                displayedActivity = 0;
            }
            if (displayedActivity < Job.Activity.Count)
            {
                for (; displayedActivity < Job.Activity.Count; displayedActivity++)
                    activityRows.Children.Add(ActivityEntry(Job.Activity[displayedActivity]));
                Dispatcher.UIThread.Post(activityScroll.ScrollToEnd, DispatcherPriority.Loaded);
            }
        }
        var previous = state.PreviousReadBack;
        var count = previous?.Reads.Count ?? 0;
        if (previous != displayedReadBack || count != displayedReadCount)
        {
            displayedReadBack = previous;
            displayedReadCount = count;
            readBack.Content = previous is not null && count > 0 ? ReadBack(previous) : null;
            readBack.IsVisible = readBack.Content is not null;
        }
    }

    private static Control ActivityEntry(FilingJob.ActivityEntry entry)
    {
        var message = entry.Message;
        var color = message.Ok == false || message.Kind == "error" || message.T == "error" ? RunParts.Red
            : message.Kind == "warn" ? RunParts.Orange : ViewParts.ThemeBrush("SystemFillColorNeutralBrush");
        var marker = new Border
        {
            Background = color, Width = 5, Height = 5, CornerRadius = new CornerRadius(3),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 10, 0)
        };
        DockPanel.SetDock(marker, Dock.Left);
        var text = RunParts.Stack(3, RunParts.Text(entry.Date.ToLocalTime().ToString("T"), 10, quiet: true),
            RunParts.Selectable(RunPresentation.ActivityText(message), 12, quiet: true));
        return new DockPanel { Children = { marker, text } };
    }

    private static Control ReadBack(FilingState.Group group)
    {
        var matched = group.Reads.Count(read => read.Ok);
        var verified = matched == group.Reads.Count;
        var rows = RunParts.Stack(8);
        foreach (var read in group.Reads)
        {
            var markers = ViewParts.Row();
            if (read.Ok)
            {
                var value = RunParts.Text(read.Got, 12, mono: true);
                value.MaxWidth = 110;
                value.TextWrapping = TextWrapping.NoWrap;
                value.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(value, read.Got);
                markers.Children.Add(value);
            }
            markers.Children.Add(RunParts.Text(read.Ok ? "✓" : "×", 12, true, read.Ok ? RunParts.Green : RunParts.Red));
            var detail = RunParts.Stack(3, RunParts.Right(RunParts.Text(read.Label, 12, quiet: true), markers));
            if (!read.Ok)
            {
                detail.Children.Add(RunParts.Selectable($"Expected: {read.Want}", 12));
                detail.Children.Add(RunParts.Selectable($"Read back: {read.Got}", 12));
            }
            rows.Children.Add(detail);
        }
        var scroll = RunParts.Scroll(rows);
        scroll.MaxHeight = 220;
        return RunParts.Card(RunParts.Stack(9, RunParts.Text(
                verified ? "✓  Previous item · verified" : "⚠  Previous item · check mismatches", 12, true,
                verified ? RunParts.Green : RunParts.Orange),
            RunParts.Text(group.Serial, 12, quiet: true, mono: true), scroll, RunParts.Rule(),
            RunParts.Text($"{matched} / {group.Reads.Count} fields matched", 11, quiet: true)), 12, border: RunParts.Line);
    }

    private Control Outcome(RunPresentation state)
    {
        var content = RunParts.Stack(16);
        if (run.Kind == RunKind.Practice)
            content.Children.Add(RunParts.Text(
                "Nothing was submitted. Your item stays queued; any draft remains in your eForms dashboard.", quiet: true));
        if (Job.Error is { } error) content.Children.Add(FilingControls.ErrorNotice(error));
        if (Job.Result is { } result)
        {
            foreach (var item in result.Items) content.Children.Add(ResultItem(item));
            if (result.Packets.Length > 0) content.Children.Add(new PacketList(result.Packets, openPath));
            if (result.CleoLater > 0)
                content.Children.Add(ViewParts.Notice(FluentAvalonia.UI.Controls.InfoBarSeverity.Warning,
                    $"{result.CleoLater} CLEO copies still need packets. Make them from CLEO packets."));
            if (run.Kind == RunKind.CleoPackets && result.Packets.Length == 0)
                content.Children.Add(RunParts.Text("No CLEO packets were produced.", quiet: true));
        }
        if (Job.Approvals is { } report) content.Children.Add(new ApprovalsReportView(report));

        foreach (var group in Job.Progress.Groups)
        {
            foreach (var note in group.Notes) content.Children.Add(Note(note));
            foreach (var read in group.Reads.Where(read => !read.Ok))
                content.Children.Add(RunParts.Selectable($"{group.Serial} · {read.Label}: expected {read.Want}; read back {read.Got}",
                    13, color: RunParts.Red));
        }
        if (state.NeedsAttention) content.Children.Add(Diagnostics(state));
        return content;
    }

    private Control ResultItem(FilingResult.Item item)
    {
        var card = RunParts.Stack(6, RunParts.Selectable(item.Serial, 15, true, mono: true));
        if (Job.SubmittedNumber(item.Serial) is { } number)
            card.Children.Add(RunParts.Selectable($"✓  Submitted · {number}", color: RunParts.Green));
        else
        {
            if (Job.Progress.Groups.LastOrDefault(group => group.Serial == item.Serial)?.HasFailure == true)
                card.Children.Add(RunParts.Text("⚠  Failed · needs attention", color: RunParts.Red));
            card.Children.Add(RunParts.Selectable(RunPresentation.ResultStatus(item), quiet: true));
        }
        return RunParts.Card(card);
    }

    private Control Diagnostics(RunPresentation state)
    {
        var content = RunParts.Stack(12, RunParts.Text("⚠  What went wrong", 16, true));
        if (Job.Error is { } error) content.Children.Add(FilingControls.ErrorNotice(error));
        if (Job.LogError is { } logError) content.Children.Add(FilingControls.ErrorNotice(logError));
        if (Job.StopRequested) content.Children.Add(RunParts.Text("The run was stopped before it finished."));
        if (state.IsFiling && state.Completed.Count < run.Serials.Count)
            content.Children.Add(RunParts.Text(
                $"{run.Serials.Count - state.Completed.Count} item(s) did not complete. Check the eForms dashboard before trying again."));
        foreach (var entry in Job.Activity)
        {
            var message = entry.Message;
            if (message.T == "error" || message.Kind is "error" or "warn")
                content.Children.Add(RunParts.Selectable(RunPresentation.ActivityText(message),
                    color: message.Kind == "warn" ? RunParts.Orange : RunParts.Red));
        }
        if (Job.Details.Count > 0)
        {
            content.Children.Add(RunParts.Text("Last 20 stderr lines", 13, true));
            content.Children.Add(RunParts.Selectable(string.Join("\n", Job.Details.TakeLast(20)), 12, mono: true));
        }
        var reveal = RunParts.Button(OperatingSystem.IsWindows() ? "Show run log in File Explorer" : "Show run log in Finder", () =>
        {
            if (Job.LogPath is { } path) revealPath(path);
        });
        reveal.IsEnabled = Job.LogPath is not null;
        content.Children.Add(reveal);
        return RunParts.Card(content, 18, RunParts.OrangeTint, ViewParts.ThemeBrush("CardStrokeColorDefaultBrush"));
    }

    private Control Footer()
    {
        var hints = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 20 };
        AddColumn(hints, 0, RunParts.Text("✓  Safe to stop at any time. We'll log out and keep your progress.", 11, quiet: true));
        AddColumn(hints, 1, RunParts.Text("This log contains no passwords, email codes, SSNs or signing PINs.", 11, quiet: true));
        return new Border { Padding = new Thickness(20, 10), Child = RunParts.Right(hints, footerDone) };
    }

    private static Control Note(FilingState.Note note) => RunParts.Selectable(
        $"{(note.Warning ? "⚠" : "×")}  {note.Text}", 13, color: note.Warning ? RunParts.Orange : RunParts.Red);

    private static TextBlock Eyebrow(string text) => RunParts.Text(text, 10, true, quiet: true);

    private static ContentControl StretchHost() => new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };

    private static void AddColumn(Grid grid, int column, Control child)
    {
        Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }
}
