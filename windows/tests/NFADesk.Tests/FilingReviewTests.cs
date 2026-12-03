using Avalonia.Controls;
using Avalonia.LogicalTree;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.Views;

namespace NFADesk.Tests;

public sealed class FilingReviewTests
{
    [Fact]
    public async Task RemovingAnItemDisarmsImmediatelyAndIgnoresThePreviousReviewTimer()
    {
        var oldDelay = new TaskCompletionSource();
        var newDelay = new TaskCompletionSource();
        var reload = new TaskCompletionSource<FilePlan>();
        var requested = new List<(string[] Serials, bool Force)>();
        var delays = new Queue<Task>([oldDelay.Task, newDelay.Task]);
        var review = new FilingReview(["A101", "A102"], true,
            (serials, force) =>
            {
                requested.Add((serials.ToArray(), force));
                return requested.Count == 1 ? Task.FromResult(Plan("A101", "A102")) : reload.Task;
            }, duration =>
            {
                Assert.Equal(TimeSpan.FromSeconds(1), duration);
                return delays.Dequeue();
            });

        var first = review.LoadAsync();
        Assert.False(review.Loading);
        Assert.False(CanConfirm(review, acknowledged: true));

        var second = review.RemoveAsync("A101");
        Assert.True(review.Loading);
        Assert.Null(review.Plan);
        Assert.False(CanConfirm(review, acknowledged: true));
        Assert.Equal(["A102"], requested[1].Serials);
        Assert.True(requested[0].Force && requested[1].Force);

        oldDelay.SetResult();
        await first;
        Assert.False(review.Armed);

        reload.SetResult(Plan("A102"));
        newDelay.SetResult();
        await second;
        Assert.False(CanConfirm(review, acknowledged: false));
        Assert.True(CanConfirm(review, acknowledged: true));
    }

    [Fact]
    public async Task PreviouslyArmedReviewRequiresFullDelayEvenWhenReloadReturnsSamePlan()
    {
        var plan = Plan("A101", "A102");
        var delay = new TaskCompletionSource();
        var calls = 0;
        var review = new FilingReview(["A101", "A102"], false, (_, _) => Task.FromResult(plan),
            _ => ++calls == 1 ? Task.CompletedTask : delay.Task);

        await review.LoadAsync();
        Assert.True(CanConfirm(review));

        var reloaded = review.RemoveAsync("A101");
        Assert.Same(plan, review.Plan);
        Assert.False(CanConfirm(review));
        delay.SetResult();
        await reloaded;
        Assert.True(CanConfirm(review));
    }

    [Fact]
    public async Task InvalidatedReviewIgnoresAnEngineResponse()
    {
        var pending = new TaskCompletionSource<FilePlan>();
        var review = new FilingReview(["A101"], false, (_, _) => pending.Task,
            _ => throw new InvalidOperationException("A stale plan cannot start the delay."));

        var load = review.LoadAsync();
        review.Invalidate();
        pending.SetResult(Plan("A101"));
        await load;

        Assert.Null(review.Plan);
        Assert.False(CanConfirm(review));
    }

    [Fact]
    public async Task FailedReloadCannotReuseThePreviouslyArmedReview()
    {
        var calls = 0;
        var review = new FilingReview(["A101", "A102"], false, (_, _) =>
            ++calls == 1 ? Task.FromResult(Plan("A101", "A102")) : Task.FromException<FilePlan>(new EngineError("Read failed")),
            _ => Task.CompletedTask);

        await review.LoadAsync();
        Assert.True(CanConfirm(review));
        await review.RemoveAsync("A102");

        Assert.False(review.Loading);
        Assert.Null(review.Plan);
        Assert.Equal("Read failed", review.Error);
        Assert.False(CanConfirm(review));
    }

    [Fact]
    public void ExplicitSerialsTakePrecedenceOverTheSnapshot()
    {
        var snapshot = new Snapshot
        {
            Items = [Item("A101", ""), Item("A102", "queued"), Item("A103", "filed"), Item("A104", "pending")]
        };
        Assert.Equal(["A101", "A102"], FilingReview.InitialSerials([], snapshot));
        Assert.Equal(["A105", "A103"], FilingReview.InitialSerials(["A105", "A103"], snapshot));
    }

    [Fact]
    public Task FilingWizardHasNoDefaultButtonAndStartsWithConfirmDisabled() => HeadlessTest.RunAsync(() =>
    {
        using var root = new TestDirectory();
        var platform = new Platform(true, root.Path, root.Path, root.Path);
        var model = new MainViewModel(platform, environmentOverride: "", executableDirectory: root.Path);
        var wizard = new FilingWizard(model);
        var buttons = wizard.GetLogicalDescendants().OfType<Button>().ToArray();
        var confirm = Assert.Single(buttons, button => Equals(button.Content, "Confirm and open the browser"));
        Assert.False(confirm.IsEnabled);
        Assert.DoesNotContain(buttons, button => button.IsDefault);
    }, TestContext.Current.CancellationToken);

    private static bool CanConfirm(FilingReview review, bool acknowledged = false) =>
        review.CanConfirm(running: false, hasWorkspace: true, hasActiveRun: false, acknowledged);

    private static FilePlan Plan(params string[] serials) =>
        new(serials.Select(serial => new FilePlan.Item(serial, "30", "12", "Example", "Suppressor")).ToArray(),
            [], true, [], "your SSN", "CLEO", "");

    private static InventoryItem Item(string serial, string status) =>
        new(serial, serial, "Suppressor", "30", "12", status, "", "", "", "", "", "", false, "");
}
