using Avalonia.Controls;
using Avalonia.VisualTree;
using NFADesk.Core;
using NFADesk.Views;
using static NFADesk.Tests.QueueAddTests;

namespace NFADesk.Tests;

public sealed class MarkApprovedTests
{
    [Fact(Skip = "Set NFADESK_TEST_HELPER to a helper checkout with its test environment installed.",
        SkipUnless = nameof(QueueAddTests.HasFixtureHelper), SkipType = typeof(QueueAddTests))]
    public async Task MarkApprovedByHandThenUndo()
    {
        const string serial = "DEMO-004";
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
                InventoryItem Item() => model.Snapshot.Items.Single(item => item.Serial == serial);
                Assert.Equal("Pending", Item().PipelineStatus);
                await UntilAsync(() => owner.GetVisualDescendants().OfType<Button>()
                    .Any(button => Avalonia.Automation.AutomationProperties.GetName(button) == $"Details for {serial}"), "the card");
                Click(Named<Button>(owner, $"Details for {serial}"));
                var details = Assert.Single(owner.OwnedWindows);

                Named<TextBox>(details, "Approval date (MM/DD/YYYY, optional)").Text = "12/01/2026";
                await ConfirmAsync(details, "Mark Approved…", "Cancel");
                Assert.Equal("Pending", (await Engine.SnapshotAsync(workspace)).Items.Single(item => item.Serial == serial).PipelineStatus);

                await ConfirmAsync(details, "Mark Approved…", "Mark Approved");
                await UntilAsync(() => Item().PipelineStatus == "Approved" && !model.Loading, "the approval");
                Assert.Equal(("12/01/2026", true), (Item().Approved, Item().Manual));

                await UntilAsync(() => HasButton(details, "Undo Approved…"), "the undo button");
                await ConfirmAsync(details, "Undo Approved…", "Undo Approved");
                await UntilAsync(() => Item().PipelineStatus == "Pending" && !model.Loading, "the undo");
                Assert.Equal(("", false), (Item().Approved, Item().Manual));
                Assert.Null(model.Error);
            }
            finally
            {
                foreach (var window in owner.OwnedWindows.ToArray()) window.Close();
                owner.Close();
            }
        }, token);
    }

    private static bool HasButton(Window window, string title) =>
        window.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, title) && button.IsEffectivelyEnabled);

    private static async Task ConfirmAsync(Window window, string action, string answer)
    {
        await UntilAsync(() => HasButton(window, action), action);
        Click(GetButton(window, action));
        await UntilAsync(() => HasButton(window, answer), $"{action} confirmation");
        Click(GetButton(window, answer));
        await UntilAsync(() => !HasButton(window, answer), $"{action} confirmation to close");
    }
}
