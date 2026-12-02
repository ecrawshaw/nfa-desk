using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NFADesk.Core;
using NFADesk.ViewModels.Pages;
using PromptKind = NFADesk.Core.BridgePrompt.PromptKind;

namespace NFADesk.Views;

public sealed class TextPrompt : UserControl
{
    private readonly TextBox? input;

    public TextPrompt(BridgePrompt prompt, GuiSession session)
    {
        if (prompt.Secret) return;
        var path = prompt.Kind == PromptKind.Path;
        input = new TextBox
        {
            Text = prompt.DefaultText, Watermark = prompt.Kind switch
            {
                PromptKind.Path => prompt.Directories ? "Folder path" : "File path",
                PromptKind.Input => "Type an answer, or leave it empty and continue",
                _ => ""
            }
        };
        if (path) input.FontFamily = FontFamily.Parse("monospace");
        var submit = ViewParts.Button("OK", () => PromptCard.Answer(prompt, session, input.Text ?? ""), true);
        submit.IsDefault = true;
        var actions = ViewParts.Row();
        if (path)
        {
            var choose = new Button { Content = "Choose…" };
            choose.Click += async (_, _) =>
            {
                choose.IsEnabled = false;
                try
                {
                    var selected = await ChooseAsync(prompt, input.Text);
                    if (selected is not null && ReferenceEquals(session.Prompt, prompt)) input.Text = selected;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    pickerError.Text = ex.Message;
                    pickerError.IsVisible = true;
                }
                finally { choose.IsEnabled = true; }
            };
            actions.Children.Add(choose);
        }
        actions.Children.Add(submit);
        var suggestions = ViewParts.Row();
        var suggestionsScroll = new ScrollViewer
        {
            Content = suggestions, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
        var body = new StackPanel { Spacing = 8, Children = { LibraryParts.Across(input, actions), suggestionsScroll } };
        if (path)
        {
            body.Children.Add(LibraryParts.Secondary(prompt.Directories
                ? "Drop a folder here, or choose one." : "Drop a file here, or choose one.", 12));
            body.Children.Add(pickerError);
        }
        var target = new Border { Child = body, CornerRadius = new CornerRadius(8) };
        Content = target;
        if (path || prompt.Kind == PromptKind.Text) EnableDrop(target, input, prompt);

        input.TextChanged += (_, _) => RenderSuggestions();
        input.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None) return;
            PromptCard.Answer(prompt, session, input.Text ?? "");
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        RenderSuggestions();

        void RenderSuggestions()
        {
            var text = input.Text ?? "";
            submit.Content = prompt.Kind == PromptKind.Input && text.Length == 0 ? "Continue" : "OK";
            suggestions.Children.Clear();
            foreach (var suggestion in PromptInteraction.Suggestions(prompt, text))
                suggestions.Children.Add(ViewParts.Button(suggestion, () => { input.Text = suggestion; input.Focus(); }));
            suggestionsScroll.IsVisible = suggestions.Children.Count > 0;
        }
    }

    internal void FocusInput()
    {
        if (input is null) return;
        input.Focus();
        input.CaretIndex = input.Text?.Length ?? 0;
    }

    private readonly TextBlock pickerError = new() { IsVisible = false, Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap };

    private async Task<string?> ChooseAsync(BridgePrompt prompt, string? text)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return null;
        IStorageFolder? start = null;
        if (!string.IsNullOrEmpty(text) && System.IO.Path.IsPathFullyQualified(text) &&
            System.IO.Path.GetDirectoryName(text) is { } parent)
            start = await storage.TryGetFolderFromPathAsync(parent);
        using (start)
        {
            IReadOnlyList<IStorageItem> items = prompt.Directories
                ? await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    { Title = prompt.Message, SuggestedStartLocation = start, AllowMultiple = false })
                : await storage.OpenFilePickerAsync(new FilePickerOpenOptions
                    { Title = prompt.Message, SuggestedStartLocation = start, AllowMultiple = false });
            try { return items.FirstOrDefault()?.TryGetLocalPath(); }
            finally { foreach (var item in items) item.Dispose(); }
        }
    }

    private static void EnableDrop(Border target, TextBox input, BridgePrompt prompt)
    {
        DragDrop.SetAllowDrop(target, true);
        DragDrop.SetAllowDrop(input, false);
        string? DroppedPath(DragEventArgs e)
        {
            var items = e.DataTransfer.TryGetFiles();
            if (items?.FirstOrDefault() is not { } item) return null;
            if (prompt.Kind == PromptKind.Path && prompt.Directories != (item is IStorageFolder)) return null;
            return item.TryGetLocalPath();
        }

        void Hover(object? sender, DragEventArgs e)
        {
            var valid = DroppedPath(e) is not null;
            target.BorderBrush = valid ? Brushes.SlateBlue : null;
            target.BorderThickness = valid ? new Thickness(2) : default;
            e.DragEffects = valid ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        target.AddHandler(DragDrop.DragEnterEvent, Hover, RoutingStrategies.Bubble, true);
        target.AddHandler(DragDrop.DragOverEvent, Hover, RoutingStrategies.Bubble, true);
        target.AddHandler(DragDrop.DragLeaveEvent, (_, _) => target.BorderThickness = default);
        target.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            target.BorderThickness = default;
            if (DroppedPath(e) is not { } file) return;
            input.Text = file;
            e.Handled = true;
        }, RoutingStrategies.Bubble, true);
    }
}
