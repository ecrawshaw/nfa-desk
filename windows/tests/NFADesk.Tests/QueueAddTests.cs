using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.Views;

namespace NFADesk.Tests;

public sealed class QueueAddTests
{
    public static bool HasFixtureHelper => !OperatingSystem.IsWindows() &&
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NFADESK_TEST_HELPER"));

    [Fact]
    public Task PresetSheetRendersBeforeAnyPresetIsSelected() => HeadlessTest.RunAsync(() =>
    {
        using var directory = new TestDirectory();
        var workspace = CreateUninstalledWorkspace(directory);
        var model = CreateModel(directory, workspace);
        var window = new PresetSheet(model).CreateWindow("Add from a preset");
        try
        {
            window.Show();
            Assert.Null(Named<ComboBox>(window, "Design pack").SelectedItem);
            Assert.False(GetButton(window, "Add 0 items").IsEnabled);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Theory(Skip = "Set NFADESK_TEST_HELPER to a helper checkout with its test environment installed.",
        SkipUnless = nameof(HasFixtureHelper))]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddFromPresetAndRefreshInventory(bool empty)
    {
        using var directory = new TestDirectory();
        var token = TestContext.Current.CancellationToken;
        var workspace = await MakeFixtureAsync(directory, empty, token);
        await HeadlessTest.RunAsync(async () =>
        {
            var model = CreateModel(directory, workspace);
            var owner = new MainWindow(model);
            owner.Show();
            try
            {
                await model.RefreshInventoryAsync();
                Assert.Null(model.Error);
                var before = model.Snapshot.Items.Select(item => item.Serial).ToArray();
                Assert.Equal(empty, before.Length == 0);

                var board = owner.GetVisualDescendants().OfType<BoardView>().Single();
                if (!empty) Click(board.FindControl<Button>("TableMode")!);

                var cancelled = await OpenPresetAsync(owner, model, fromLibrary: !empty);
                var cancelRows = await SetPicksAsync(cancelled, multiple: false);
                Assert.Single(cancelRows);
                Click(GetButton(cancelled, "Cancel"));
                Assert.Empty(owner.OwnedWindows);
                Assert.False(model.ShowPresets);
                Assert.Null(model.PresetPreselect);
                var afterCancel = await Engine.SnapshotAsync(workspace);
                Assert.Equal(before, afterCancel.Items.Select(item => item.Serial));

                var sheet = await OpenPresetAsync(owner, model, fromLibrary: false);
                var rows = await SetPicksAsync(sheet, multiple: !empty);
                var add = GetButton(sheet, empty ? "Add 1 item" : "Add 3 items");

                var closedDuringRefresh = new TaskCompletionSource();
                model.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(MainViewModel.Notice) || model.Notice is null) return;
                    // This runs after save has rendered the confirmation, before the refresh posts its result.
                    Dispatcher.UIThread.Post(() =>
                    {
                        try
                        {
                            Assert.True(model.Loading);
                            Click(GetButton(sheet, "Close"));
                            closedDuringRefresh.SetResult();
                        }
                        catch (Exception ex) { closedDuringRefresh.SetException(ex); }
                    }, DispatcherPriority.Send);
                };
                Click(add);
                Click(add);
                sheet.Close();
                Assert.Same(sheet, Assert.Single(owner.OwnedWindows));
                await closedDuringRefresh.Task.WaitAsync(TimeSpan.FromSeconds(8));
                Assert.Empty(owner.OwnedWindows);
                Assert.False(model.ShowPresets);
                await UntilAsync(() => !model.Loading &&
                    rows.All(row => model.Snapshot.Items.Any(item => item.Serial == row.SerialNumber)), "inventory refresh");
                Assert.Null(model.Error);
                Assert.Equal(before.Length + rows.Length, model.Snapshot.Items.Length);
                foreach (var row in rows)
                {
                    var item = Assert.Single(model.Snapshot.Items, item => item.Serial == row.SerialNumber);
                    Assert.Equal((row.Caliber, row.OverallLength, row.Model, "Queued"),
                        (item.Caliber, item.Length, item.DisplayModel, item.PipelineStatus));
                }
                if (empty) await WaitForBoardRowsAsync(board, rows);
                Click(board.FindControl<Button>("TableMode")!);
                var table = board.FindControl<DataGrid>("InventoryTable")!;
                Assert.Equal(model.Snapshot.Items, table.ItemsSource!.Cast<InventoryItem>());
                Click(board.FindControl<Button>("BoardMode")!);
                await WaitForBoardRowsAsync(board, rows);
            }
            finally
            {
                foreach (var window in owner.OwnedWindows.ToArray()) window.Close();
                owner.Close();
            }
        }, token);
    }

    [Fact(Skip = "Set NFADESK_TEST_HELPER to a helper checkout with its test environment installed.",
        SkipUnless = nameof(HasFixtureHelper))]
    public async Task NavigationAndAddShortcutReachTheirOriginalWorkflows()
    {
        using var directory = new TestDirectory();
        var token = TestContext.Current.CancellationToken;
        var workspace = await MakeFixtureAsync(directory, empty: false, token);
        await HeadlessTest.RunAsync(async () =>
        {
            var model = CreateModel(directory, workspace);
            var owner = new MainWindow(model);
            owner.Show();
            try
            {
                await model.RefreshInventoryAsync();
                var nav = owner.FindControl<NavigationView>("Library")!;
                var documents = nav.MenuItems.OfType<NavigationViewItem>().Single(item => Equals(item.Content, "Documents"));
                var point = documents.TranslatePoint(documents.Bounds.Center - documents.Bounds.Position, owner)!.Value;
                owner.MouseDown(point, MouseButton.Left);
                owner.MouseUp(point, MouseButton.Left);
                Assert.Equal(Section.Documents, model.Section);
                Assert.Same(documents, nav.SelectedItem);

                var more = Named<Button>(owner, "More page actions");
                var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
                Assert.Contains(flyout.Items.OfType<MenuItem>(), item => Equals(item.Header, "File Queued Items…"));
                more.Focus();
                owner.KeyPressQwerty(PhysicalKey.N, RawInputModifiers.Control);
                Assert.IsType<AddItemSheet>(Assert.Single(owner.OwnedWindows).Content);
            }
            finally
            {
                foreach (var window in owner.OwnedWindows.ToArray()) window.Close();
                owner.Close();
            }
        }, token);
    }

    private static async Task<Window> OpenPresetAsync(Window owner, MainViewModel model, bool fromLibrary)
    {
        if (fromLibrary)
        {
            model.Section = Section.Presets;
            await UntilAsync(() => owner.GetVisualDescendants().OfType<Button>()
                .Any(button => Equals(button.Content, "Use preset…")), "preset library");
            Click(GetButton(owner, "Use preset…"));
            Assert.Equal("ex1", model.PresetPreselect);
        }
        else
        {
            model.Section = Section.Inventory;
            var flyout = Assert.IsType<MenuFlyout>(owner.FindControl<Button>("AddItems")!.Flyout);
            var item = flyout.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "From a preset…"));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        var sheet = Assert.Single(owner.OwnedWindows);
        await UntilAsync(() => Named<ComboBox>(sheet, "Design pack").IsEffectivelyEnabled, "preset catalog");
        return sheet;
    }

    private static async Task<PresetPreview.Row[]> SetPicksAsync(Window sheet, bool multiple)
    {
        var design = Assert.IsType<SubmissionPreset>(Named<ComboBox>(sheet, "Design pack").SelectedItem);
        Assert.Equal("ex1", design.Id);
        var first = design.Variants.First(variant => variant.Calibers.Length > 1);
        var serial = Named<TextBox>(sheet, "First serial number");
        serial.Text = "PRESET-DEMO-101";
        Named<CheckBox>(sheet, $"Include {first.Label}").IsChecked = true;
        var expected = new List<PresetPreview.Row>
        {
            new("PRESET-DEMO-101", first.Calibers[0].Value, first.OverallLength, first.Model)
        };
        if (multiple)
        {
            Named<ComboBox>(sheet, $"Caliber for {first.Label}").SelectedIndex = 1;
            Named<NumericUpDown>(sheet, $"Count for {first.Label}").Value = 2;
            var second = design.Variants.First(variant => variant.Id != first.Id &&
                variant.Calibers.Any(caliber => caliber.Value != first.Calibers[1].Value));
            Named<CheckBox>(sheet, $"Include {second.Label}").IsChecked = true;
            sheet.GetVisualDescendants().OfType<RadioButton>().Single(button => Equals(button.Content, "Use “N/A”")).IsChecked = true;
            expected[0] = expected[0] with { Caliber = first.Calibers[1].Value, Model = "N/A" };
            expected.Add(expected[0] with { SerialNumber = "PRESET-DEMO-102" });
            expected.Add(new("PRESET-DEMO-103", second.Calibers[0].Value, second.OverallLength, "N/A"));
        }
        var title = multiple ? "Add 3 items" : "Add 1 item";
        await UntilAsync(() => sheet.GetVisualDescendants().OfType<Button>()
            .Any(button => Equals(button.Content, title) && button.IsEnabled), "valid preset preview");
        var preview = sheet.GetVisualDescendants().OfType<DataGrid>().Single();
        var rows = preview.ItemsSource!.Cast<PresetPreview.Row>().ToArray();
        Assert.Equal(expected, rows);
        return rows;
    }

    private static Task WaitForBoardRowsAsync(BoardView board, PresetPreview.Row[] rows) =>
        UntilAsync(() => rows.All(row => board.GetVisualDescendants().OfType<TextBlock>()
            .Any(text => text.Text == row.SerialNumber)), "preset rows on the board");

    internal static Button GetButton(Window window, string title) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, title));

    internal static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    internal static T Named<T>(Window window, string name) where T : Control => window.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetName(control) == name);

    internal static async Task UntilAsync(Func<bool> condition, string description)
    {
        var timer = Stopwatch.StartNew();
        while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(8)) await Task.Delay(10);
        Assert.True(condition(), $"Timed out waiting for {description}.");
    }

    internal static Platform TestPlatform(TestDirectory directory) =>
        new(OperatingSystem.IsWindows(), directory.Path, directory.Path, directory.Path);

    internal static MainViewModel CreateModel(TestDirectory directory, string workspace)
    {
        var model = new MainViewModel(TestPlatform(directory), workspace, directory.Path);
        Assert.Equal(workspace, model.Workspace);
        return model;
    }

    private static string CreateUninstalledWorkspace(TestDirectory directory)
    {
        Directory.CreateDirectory(directory.Join("src"));
        foreach (var file in new[] { "src/ui.py", "src/atf.py", TestPlatform(directory).InstallerName, "requirements.txt" })
            File.WriteAllText(directory.Join(file), "");
        return directory.Path;
    }

    internal static async Task<string> MakeFixtureAsync(TestDirectory directory, bool empty, CancellationToken token)
    {
        var workspace = directory.Join("helper");
        var info = Platform.Command("/bin/bash", directory.Path, FixtureScript(),
            Environment.GetEnvironmentVariable("NFADESK_TEST_HELPER")!, workspace);
        Engine.Redirect(info);
        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(token);
        var error = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        Assert.True(process.ExitCode == 0, await output + await error);
        if (empty)
        {
            var inventory = Path.Combine(workspace, "data", "suppressors.csv");
            var header = File.ReadLines(inventory).First();
            File.WriteAllText(inventory, header + "\n");
        }
        return workspace;
    }

    internal static string FixtureScript([CallerFilePath] string testSource = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testSource)!, "../../tools/make-fixture.sh"));
}
