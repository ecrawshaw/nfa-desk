using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NFADesk.Core;

namespace NFADesk.Views;

public sealed class JobRunView : UserControl
{
    private readonly FilingJob job;
    private readonly FilingPanel filing;
    private readonly TextBlock phase = RunParts.Text(null, 16, true);
    private readonly ProgressBar spinner = RunParts.Spinner();
    private readonly SelectableTextBlock error = RunParts.Selectable(null, color: RunParts.Red);
    private readonly SelectableTextBlock details = RunParts.Selectable(null, 12, mono: true);
    private readonly Button stop;
    private readonly Button force;

    public JobRunView(FilingJob job)
    {
        this.job = job;
        filing = new FilingPanel(job.Progress);
        stop = RunParts.Button("Stop…", async () => await RunStopActions.StopAsync(this, job.Interrupt));
        force = RunParts.Button("Force quit…", async () => await RunStopActions.ForceQuitAsync(this, job));
        var header = RunParts.Right(ViewParts.Row(spinner, phase), ViewParts.Row(stop, force));
        var detailsScroll = RunParts.Scroll(details);
        detailsScroll.Height = 90;
        var footer = RunParts.Stack(10, new JobQuestionView(job), error,
            new Expander { Header = "Details", Content = detailsScroll });
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Children = { header, footer, filing } };
        Update();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        job.PropertyChanged += JobChanged;
        filing.Update(job.Progress);
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        job.PropertyChanged -= JobChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void JobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FilingJob.Progress)) filing.Update(job.Progress);
        Update();
    }

    private void Update()
    {
        phase.Text = job.Running ? job.Phase switch
        {
            "check" => "Checking",
            "stamp" => "Making the 5320.23s",
            "browser" => "In the browser",
            "result" => "Saving the results",
            "" => "Starting",
            _ => job.Phase
        } : "Finished";
        spinner.IsVisible = stop.IsVisible = job.Running;
        stop.IsEnabled = !job.StopRequested;
        stop.Content = job.CanForceQuit ? "Still stopping…" : job.StopRequested ? "Stopping…" : "Stop…";
        force.IsVisible = job.CanForceQuit;
        error.Text = job.Error ?? job.ProcessError;
        error.IsVisible = error.Text is not null;
        details.Text = string.Join("\n", job.Details);
    }
}

internal static class RunStopActions
{
    public static async Task StopAsync(Control control, Action stop)
    {
        if (TopLevel.GetTopLevel(control) is Window owner &&
            await ViewParts.ConfirmAsync(owner, "Stop run?",
                "We'll log out and close the browser. Completed applications and your progress are kept. Wait for the run to finish before closing this window.",
                "Keep going", "Stop run"))
            stop();
    }

    public static async Task ForceQuitAsync(Control control, FilingJob job)
    {
        if (job.CanForceQuit && TopLevel.GetTopLevel(control) is Window owner &&
            await ViewParts.ConfirmAsync(owner, "Still stopping…", "If you force quit, eForms may still be logged in.",
                "Keep waiting", "Force quit"))
            job.ForceQuit();
    }
}
