using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NFADesk;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.Views;

// args: <fixture workspace> <out dir> <scratch dir>
var (workspace, output, scratch) = (args[0], args[1], args[2]);
Directory.CreateDirectory(output);
using var session = HeadlessUnitTestSession.StartNew(typeof(Shots));
await session.Dispatch(() => Shots.RunAsync(workspace, output, scratch), CancellationToken.None);
return 0;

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
        var settingsWindow = new Window { Content = settings, Width = 900, Title = "Settings" };
        settings.ConfigureHost(settingsWindow);
        await Sheet(settingsWindow, "10-settings", settle: 5000);
        await Sheet(new AddItemSheet(model).CreateWindow("Add items"), "11-add-items");
        await Sheet(new PresetSheet(model).CreateWindow("Add from a preset"), "12-add-from-preset");
        await Sheet(new FilingWizard(model).CreateWindow("File queued items"), "13-file");
        await Sheet(new TemplateBuilderSheet(model, 0).CreateWindow("Make a 5320.23 template"), "14-template-builder", settle: 4000);

        model.ShowSetupWizard = true;
        foreach (var step in new[] { SetupStep.Disclaimer, SetupStep.WhoFiles, SetupStep.You, SetupStep.Documents, SetupStep.Cleo, SetupStep.Check })
        {
            await Shot(main, "_settle", 300, save: false);
            if (main.GetVisualDescendants().OfType<SetupWizardView>().FirstOrDefault() is { } wizard)
                typeof(SetupWizardView).GetMethod("Navigate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(wizard, [step]);
            await Shot(main, $"20-setup-{(int)step:00}-{step.ToString().ToLowerInvariant()}");
        }
        main.Close();
        foreach (var failure in Failures) Console.Error.WriteLine(failure);
        return true;
    }

    private static async Task Sheet(Control content, string name, double width, double height, int settle = 1500)
    {
        var window = new Window { Content = content, Width = width, Height = height, Title = name };
        await Sheet(window, name, settle);
    }

    private static async Task Sheet(Window window, string name, int settle = 1500)
    {
        window.Show();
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
