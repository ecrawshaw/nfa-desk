using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using NFADesk.Core;
using NFADesk.Views;

namespace NFADesk.Tests;

public sealed class SetupWizardTests
{
    [Fact(Skip = "Set NFADESK_TEST_HELPER to a helper checkout with its test environment installed.",
        SkipUnless = nameof(QueueAddTests.HasFixtureHelper), SkipType = typeof(QueueAddTests))]
    public async Task ContinueWithBadDateLinksToTheSameInlineError()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new TestDirectory();
        var workspace = await QueueAddTests.MakeFixtureAsync(directory, empty: true, token);
        await HeadlessTest.RunAsync(async () =>
        {
            var model = QueueAddTests.CreateModel(directory, workspace);
            model.SetupDraft.Step = SetupStep.You;
            model.ShowSetupWizard = true;
            var wizard = new SetupWizardView(model);
            var window = new Window { Content = wizard, Width = 950, Height = 720 };
            window.Show();
            try
            {
                var advance = await WaitForAsync(() => Button(window, "Continue"), token);
                var date = NamedInput(window, "Date of birth");
                date.Text = "4/31/80";
                Click(advance);

                var summary = await WaitForAsync(() => window.GetVisualDescendants().OfType<InfoBar>()
                    .SingleOrDefault(bar => bar.IsOpen && bar.Title == "Fix these before you continue"), token);
                Assert.Equal(InfoBarSeverity.Error, summary.Severity);
                Assert.Equal(SetupStep.You, model.SetupDraft.ResumeStep);
                var link = Assert.Single(((StackPanel)summary.Content!).Children.OfType<HyperlinkButton>());
                var message = Assert.IsType<TextBlock>(link.Content).Text;
                Assert.Contains("04/15/1980", message);
                var field = date.FindAncestorOfType<SettingsFields.ErrorField>()!;
                Assert.Contains(field.Children.OfType<TextBlock>(), text => text.IsVisible && text.Text == message);

                Click(link);
                await WaitForAsync(() => date.IsFocused ? date : null, token);
                date.Text = "4/5/80";
                Assert.Equal("4/5/80", date.Text);
                advance.Focus();
                Assert.Equal("04/05/1980", date.Text);
                await WaitForAsync(() => !summary.IsOpen ? summary : null, token);
                Assert.DoesNotContain(field.Children.OfType<TextBlock>(), text => text.IsVisible && text.Text == message);
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact(Skip = "Set NFADESK_TEST_HELPER to a helper checkout with its test environment installed.",
        SkipUnless = nameof(QueueAddTests.HasFixtureHelper), SkipType = typeof(QueueAddTests))]
    public async Task ChangeAndContinueReturnsToCheckWithUpdatedAnswer()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new TestDirectory();
        var workspace = await QueueAddTests.MakeFixtureAsync(directory, empty: true, token);
        await HeadlessTest.RunAsync(async () =>
        {
            var model = QueueAddTests.CreateModel(directory, workspace);
            model.SetupDraft.Step = SetupStep.Check;
            model.ShowSetupWizard = true;
            var window = new Window { Content = new SetupWizardView(model), Width = 950, Height = 720 };
            window.Show();
            try
            {
                var change = await WaitForAsync(() => ChangeCleo(window), token);
                Click(change);
                Assert.Equal(SetupStep.Cleo, model.SetupDraft.ResumeStep);
                var state = NamedInput(window, "State");
                NamedInput(window, "Street").Text = "000-00-0000 OAK ST";
                state.Focus();
                state.Text = "georgia";
                var advance = await WaitForAsync(() => Button(window, "Continue"), token);
                advance.Focus();
                Assert.Equal("GA", state.Text);
                Click(advance);

                await WaitForAsync(() => ChangeCleo(window), token);
                Assert.Equal(SetupStep.Check, model.SetupDraft.ResumeStep);
                Assert.Equal("Georgia", model.SetupDraft.Settings?.At("cleo.address.state")?.Text);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "GA");
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "[hidden] OAK ST");
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("000-00-0000", StringComparison.Ordinal) == true);
            }
            finally { window.Close(); }
        }, token);
    }

    private static TextBox NamedInput(Window window, string name) => window.GetVisualDescendants().OfType<TextBox>()
        .Single(input => AutomationProperties.GetName(input) == name);

    private static Button? ChangeCleo(Window window) => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
        button.IsEffectivelyEnabled && AutomationProperties.GetName(button) == "Change CLEO");

    private static Button? Button(Window window, string text) => window.GetVisualDescendants().OfType<Button>()
        .FirstOrDefault(button => button.IsEffectivelyEnabled && Equals(button.Content, text));

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

    private static async Task<T> WaitForAsync<T>(Func<T?> find, CancellationToken token) where T : class
    {
        for (var attempt = 0; attempt < 150; attempt++)
        {
            if (find() is { } result) return result;
            await Task.Delay(50, token);
        }
        throw new TimeoutException("The setup control did not reach the expected state.");
    }
}
