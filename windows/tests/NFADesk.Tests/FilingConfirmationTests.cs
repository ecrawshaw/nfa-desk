using NFADesk.Core;

namespace NFADesk.Tests;

public sealed class FilingConfirmationTests
{
    private static FilePlan Plan(bool items = true, string[]? problems = null) =>
        new(items ? [new("A101", "30", "12", "Example", "Suppressor")] : [],
            problems ?? [], true, [], "your SSN", "CLEO", "");

    private static bool Confirm(FilePlan? plan, bool armed = true, bool loading = false, bool running = false,
        bool hasWorkspace = true, bool hasActiveRun = false, bool force = false, bool acknowledged = false) =>
        FilingConfirmation.CanConfirm(plan, armed, loading, running, hasWorkspace, hasActiveRun, force, acknowledged);

    [Fact]
    public void LoadedReviewRequiresArmingIncludingAfterRemoval()
    {
        var initial = Plan();
        Assert.False(Confirm(null, armed: false, loading: true));
        Assert.False(Confirm(initial, armed: false));
        Assert.True(Confirm(initial));
        Assert.False(Confirm(initial, loading: true));
        Assert.False(Confirm(null));
        var reloaded = Plan();
        Assert.False(Confirm(reloaded, armed: false));
        Assert.True(Confirm(reloaded));
    }

    [Fact]
    public void EverySafetyConditionBlocksConfirmation()
    {
        var review = Plan();
        Assert.False(Confirm(review, running: true));
        Assert.False(Confirm(review, hasWorkspace: false));
        Assert.False(Confirm(review, hasActiveRun: true));
        Assert.False(Confirm(Plan(problems: ["Fix this item first"])));
        Assert.False(Confirm(Plan(items: false)));
        Assert.False(Confirm(review, force: true));
        Assert.True(Confirm(review, force: true, acknowledged: true));
        Assert.False(Confirm(review, armed: false, force: true, acknowledged: true));
        Assert.False(Confirm(review, loading: true, force: true, acknowledged: true));
    }
}
