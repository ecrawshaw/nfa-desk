using System.Text.Json;
using NFADesk.Core;

namespace NFADesk.Tests;

public sealed class ModelTests
{
    [Fact]
    public void SnapshotDecodesAndSearches()
    {
        var snapshot = JsonSerializer.Deserialize<Snapshot>("""{"items":[{"id":"a","serial":"DEMO2","kind":"Silencer","caliber":"22","length":"10","status":"filed","filed":"","approved":"","application":"12345678","eform":"","conditions":"","design":"Example","built":false,"pdf":""}],"remote":false,"seen":"","configured":true}""", Engine.Json);
        Assert.NotNull(snapshot);
        var item = Assert.Single(snapshot.Items);
        Assert.True(item.IsWaiting);
        Assert.True(item.Matches("demo"));
        Assert.True(item.Matches("EXAMPLE"));
        Assert.False(item.Matches("nonexistent"));
        Assert.Equal("…5678", InventoryItem.Masked(item.Application));
        Assert.Equal("", InventoryItem.Masked(""));
        Assert.Equal("N/A", item.DisplayModel);
        Assert.Equal("Example", (item with { Model = "Example" }).DisplayModel);
        Assert.Equal("Pending", item.PipelineStatus);
        Assert.Equal("Needs attention", (item with { Status = "pending" }).PipelineStatus);
    }
}
