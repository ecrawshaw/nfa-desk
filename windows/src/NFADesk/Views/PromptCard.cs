using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NFADesk.Core;
using static NFADesk.Core.BridgePrompt.PromptKind;

namespace NFADesk.Views;

public sealed class PromptCard : UserControl
{
    private readonly Control? editor;
    private Window? window;
    private bool waitingForFocus;

    public PromptCard(BridgePrompt prompt, GuiSession session)
    {
        if (prompt.Secret) return; // Core cancels secret questions and directs the person to their browser.

        var message = new SelectableTextBlock
        {
            Text = prompt.Message.Length == 0 ? "Continue" : prompt.Message,
            TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        var body = new StackPanel { Spacing = 10 };
        if (prompt.Kind == Pause) body.Children.Add(message);
        else
        {
            var cancel = ViewParts.Button("Cancel", () => Cancel(prompt, session));
            ToolTip.SetTip(cancel, "Same as Ctrl-C at this question (Esc)");
            body.Children.Add(LibraryParts.Across(message, cancel));
        }
        if (prompt.Error is { } error)
        {
            var text = ViewParts.Text(error);
            text.Foreground = Brushes.IndianRed;
            body.Children.Add(text);
        }

        editor = prompt.Kind switch
        {
            Select => (Control)new SelectPrompt(prompt, session),
            Checkbox => new CheckboxPrompt(prompt, session),
            Confirm => new ConfirmPrompt(prompt, session),
            Pause => MakePause(prompt, session),
            _ => new TextPrompt(prompt, session)
        };
        body.Children.Add(editor);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#5C52C9"), 0.08),
            BorderBrush = new SolidColorBrush(Colors.Gray, 0.25),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18),
            Child = body
        };
        Focusable = true;
        if (prompt.Deliberate && prompt.Kind == Confirm)
            AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key == Key.Enter) e.Handled = true;
            }, RoutingStrategies.Tunnel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (editor is null || TopLevel.GetTopLevel(this) is not Window owner) return;
        waitingForFocus = true;
        window = owner;
        window.Activated += WindowActivated;
        Dispatcher.UIThread.Post(FocusEditor, DispatcherPriority.Input);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (window is not null) window.Activated -= WindowActivated;
        window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void WindowActivated(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(FocusEditor, DispatcherPriority.Input);

    private void FocusEditor()
    {
        if (!waitingForFocus || window?.IsActive != true || !IsEffectivelyVisible) return;
        waitingForFocus = false;
        if (editor is SelectPrompt select) select.FocusChoice();
        else if (editor is TextPrompt text) text.FocusInput();
        else Focus();
    }

    private static StackPanel MakePause(BridgePrompt prompt, GuiSession session)
    {
        var proceed = ViewParts.Button("Continue", () => Answer(prompt, session, ""), true);
        proceed.IsDefault = true;
        return ActionRow(proceed);
    }

    internal static void Answer(BridgePrompt prompt, GuiSession session, object value)
    {
        if (ReferenceEquals(prompt, session.Prompt)) session.Answer(value);
    }

    internal static void Cancel(BridgePrompt prompt, GuiSession session)
    {
        if (prompt.Kind != Pause && ReferenceEquals(prompt, session.Prompt)) session.Cancel();
    }

    internal static StackPanel ActionRow(params Control[] buttons)
    {
        var row = ViewParts.Row(buttons);
        row.HorizontalAlignment = HorizontalAlignment.Right;
        return row;
    }
}
