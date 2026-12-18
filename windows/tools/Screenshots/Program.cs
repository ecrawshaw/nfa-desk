using NFADesk.ViewModels.Pages;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using FluentAvalonia.UI.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NFADesk;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.Views;
using SkiaSharp;

// args: <fixture workspace> <out dir> <scratch dir>
var (workspace, output, scratch) = (args[0], args[1], args[2]);
Directory.CreateDirectory(output);
using var session = HeadlessUnitTestSession.StartNew(typeof(Shots));
var succeeded = await session.Dispatch(() => Shots.RunAsync(workspace, output, scratch), CancellationToken.None);
return succeeded ? 0 : 1;

internal static class Shots
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static string output = "";
    private static readonly List<string> Failures = [];

    public static async Task<bool> RunAsync(string workspace, string outDir, string scratch)
    {
        output = outDir;
        Application.Current!.RequestedThemeVariant = Environment.GetEnvironmentVariable("NFADESK_SHOTS_THEME")
            is "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var photo = Path.Combine(workspace, "files", "me.jpg");
        WriteSamplePhoto(photo);
        File.WriteAllText(Path.Combine(workspace, "out", "Inventory sample.csv"), "Serial,Status\nDEMO-001,Queued\n");
        var platform = new Platform(false, scratch, scratch, scratch);
        var model = new MainViewModel(platform, workspace, scratch);
        await model.RefreshInventoryAsync();

        var main = new MainWindow(model) { Width = 1280, Height = 820 };
        main.Show();
        await Shot(main, "01-home");
        var board = main.GetVisualDescendants().OfType<BoardView>().FirstOrDefault();
        if (board?.FindControl<Button>("TableMode") is { } table)
        {
            table.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Shot(main, "02-home-table");
        }
        foreach (var section in new[] { Section.Approvals, Section.CleoPackets, Section.Presets, Section.Documents })
        {
            model.Section = section;
            await Shot(main, $"03-section-{section.ToString().ToLowerInvariant()}");
        }
        model.Section = Section.Inventory;

        var settings = new SettingsView(model);
        var settingsWindow = new Window { Content = settings, Width = 700, Title = "Settings" };
        settings.ConfigureHost(settingsWindow);
        settingsWindow.Show();
        await Shot(settingsWindow, "10-settings", settle: 5000);
        foreach (var section in new[] { "Who files", "You", "Trust", "CLEO", "Documents", "Advanced" })
        {
            var card = settingsWindow.GetVisualDescendants().OfType<SettingsExpander>()
                .Single(expander => (expander.Header as TextBlock)?.Text == section);
            card.IsExpanded = true;
            await Shot(settingsWindow, "_settle", 200, save: false);
            card.BringIntoView();
            await Shot(settingsWindow, $"10-settings-{section.ToLowerInvariant().Replace(' ', '-')}");
            card.IsExpanded = false;
        }
        settingsWindow.Close();
        await Sheet(new SettingsPersonWindow(model, new SettingsOptions(), JSONValue.Object(new Dictionary<string, JSONValue>
        {
            ["photo"] = JSONValue.String(photo),
            ["eft"] = JSONValue.String(Path.Combine(workspace, "files", "prints.eft"))
        }), Path.Combine(workspace, "forms", "5320.23.pdf")), "10-settings-other-person-documents",
            scrollTo: "Choose Their signed 5320.23 PDF");
        await Sheet(new AddItemSheet(model).CreateWindow("Add items"), "11-add-items");
        await Sheet(new PresetSheet(model).CreateWindow("Add from a preset"), "12-add-from-preset");
        await Sheet(new PresetEditorSheet(model, new LibraryPresetCatalog.Preset("ex1", "EX1", "shared",
            [new SubmissionPreset.Variant("9mm-3416", "9mm EX1, 3/4x16 mount", "EX1 9MM", "6.62", [new("9", "9mm Luger"), new("30", "300 Blackout")])]),
            () => { }).CreateWindow("Edit EX1"), "12b-edit-preset");
        await Sheet(new FilingWizard(model).CreateWindow("File queued items"), "13-file");
        await Sheet(new TemplateBuilderSheet(model, 0).CreateWindow("Make a 5320.23 template"), "14-template-builder", settle: 4000);

        await Sheet(new RunPreview(), "15-run-preview", 1280, 820);

        model.ShowSetupWizard = true;
        foreach (var step in new[] { SetupStep.Disclaimer, SetupStep.WhoFiles, SetupStep.You, SetupStep.OtherPeople,
                     SetupStep.Documents, SetupStep.Eligibility, SetupStep.Cleo, SetupStep.Options, SetupStep.Check })
        {
            var button = await WaitForButton(main, candidate => candidate.Content is string text &&
                (text.StartsWith($"{(int)step}    ") || text == $"✓    {step.Title()}"));
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            if (step == SetupStep.Check)
                await WaitForButton(main, candidate => Equals(candidate.Content, "Check again"));
            await Shot(main, $"20-setup-{(int)step:00}-{step.ToString().ToLowerInvariant()}");
            if (step == SetupStep.You) await DateErrorShots(main);
            if (step == SetupStep.Check)
            {
                var documents = await WaitForButton(main, candidate => AutomationProperties.GetName(candidate) == "Change Documents");
                ScrollTo(documents);
                await Shot(main, "21-setup-check-documents");
                var checkAgain = await WaitForButton(main, candidate => Equals(candidate.Content, "Check again"));
                ScrollTo(checkAgain);
                await Shot(main, "21-setup-check-results");
            }
        }
        model.ShowSetupWizard = false;
        model.Section = Section.Inventory;
        model.DidWrite("Settings saved");
        await Shot(main, "22-content-notice", settle: 400);
        main.Close();
        foreach (var failure in Failures) Console.Error.WriteLine(failure);
        return Failures.Count == 0;
    }

    private static void WriteSamplePhoto(string path)
    {
        using var bitmap = new SKBitmap(96, 120);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(72, 93, 119) };
        canvas.Clear(new SKColor(218, 229, 234));
        canvas.DrawCircle(48, 42, 20, paint);
        canvas.DrawOval(48, 110, 38, 42, paint);
        using var image = bitmap.Encode(SKEncodedImageFormat.Jpeg, 85);
        using var stream = File.Create(path);
        image.SaveTo(stream);
    }

    private static async Task DateErrorShots(Window main)
    {
        var date = main.GetVisualDescendants().OfType<TextBox>()
            .Single(input => AutomationProperties.GetName(input) == "Date of birth");
        var original = date.Text;
        date.Text = "4/31/80";
        var advance = await WaitForButton(main, button => Equals(button.Content, "Continue"));
        advance.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var link = await WaitForButton(main, button => button is HyperlinkButton &&
            button.Content is TextBlock { Text: { } message } && message.Contains("04/15/1980"));
        await Shot(main, "21-setup-error-summary");
        link.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Shot(main, "21-setup-date-error");
        date.Text = original;
    }

    private static void ScrollTo(Control target)
    {
        if (target.FindAncestorOfType<ScrollViewer>() is { } viewer && target.TranslatePoint(default, viewer) is { } point)
            viewer.Offset = new Vector(viewer.Offset.X, viewer.Offset.Y + point.Y - 16);
    }

    private static async Task<Button> WaitForButton(Window window, Func<Button, bool> matches)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
                button.IsEffectivelyEnabled && button.IsEffectivelyVisible && matches(button)) is { } button)
                return button;
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }
        throw new InvalidOperationException("Timed out waiting for the setup screen to be ready.");
    }

    private static async Task Sheet(Control content, string name, double width, double height, int settle = 1500)
    {
        var window = new Window { Content = content, Width = width, Height = height, Title = name };
        await Sheet(window, name, settle);
    }

    private static async Task Sheet(Window window, string name, int settle = 1500, string? scrollTo = null)
    {
        window.Show();
        if (scrollTo is not null)
        {
            await Shot(window, "_settle", 200, save: false);
            ScrollTo(await WaitForButton(window, button => AutomationProperties.GetName(button) == scrollTo));
        }
        await Shot(window, name, settle);
        window.Close();
    }

    private static async Task Shot(Window window, string name, int settle = 1500, bool save = true)
    {
        try
        {
            for (var waited = 0; waited < settle; waited += 100)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
            }
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (!save) return;
            using var frame = window.CaptureRenderedFrame();
            if (frame is null) { Failures.Add($"{name}: nothing rendered"); return; }
            var path = Path.Combine(output, name + ".png");
            frame.Save(path);
            Console.WriteLine(path);
        }
        catch (Exception ex) { Failures.Add($"{name}: {ex.Message}"); }
    }
}
