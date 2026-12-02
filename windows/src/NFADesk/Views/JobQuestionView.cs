using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NFADesk.Core;

namespace NFADesk.Views;

public sealed class JobQuestionView : UserControl
{
    private readonly FilingJob job;
    private readonly Action<int, string> answer;
    private FilingMessage? displayed;

    public JobQuestionView(FilingJob job, Action<int, string>? answer = null)
    {
        this.job = job;
        this.answer = answer ?? job.Answer;
        Update();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        job.PropertyChanged += JobChanged;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        job.PropertyChanged -= JobChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void JobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FilingJob.Question) or nameof(HelperSession.Running) or nameof(HelperSession.StopRequested))
            Update();
    }

    private void Update()
    {
        var question = job.Question;
        IsEnabled = job.Running && !job.StopRequested;
        IsVisible = question?.Id is not null;
        if (question == displayed) return;
        displayed = question;
        Content = question?.Id is int id ? BuildCard(question, id) : null;
    }

    private Border BuildCard(FilingMessage question, int id)
    {
        var buttons = question.Kind switch
        {
            "continue" => ViewParts.Row(RunParts.Button(
                question.IsBrowserFinish ? "Log out and close the browser" : "Continue", () => Submit(id, ""), true)),
            "yesno" => ViewParts.Row(RunParts.Button("Yes", () => Submit(id, "y")), RunParts.Button("No", () => Submit(id, "n"))),
            _ => TextAnswer(id)
        };
        return RunParts.Card(RunParts.Stack(12,
            RunParts.Text(question.IsBrowserFinish ? "All done in eForms" : "ONE DETAIL TO CONFIRM", 11, true, quiet: true),
            RunParts.Selectable(question.Text), buttons), 18, border: RunParts.Line);
    }

    private Control TextAnswer(int id)
    {
        var field = new TextBox { Watermark = "Answer" };
        Avalonia.Automation.AutomationProperties.SetName(field, "Answer");
        var send = RunParts.Button("Send", () => Submit(id, field.Text ?? ""));
        return RunParts.Right(field, send);
    }

    private void Submit(int id, string value)
    {
        if (job.Running && !job.StopRequested && job.Question?.Id == id) answer(id, value);
    }
}
