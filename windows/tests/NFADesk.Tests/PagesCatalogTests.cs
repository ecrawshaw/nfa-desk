using System.Text.Json;
using NFADesk.Core;
using NFADesk.ViewModels.Pages;

namespace NFADesk.Tests;

public sealed class PagesCatalogTests
{
    [Fact]
    public void ApprovalsUseTheLastCheckBaselineAndOnlyFiledItemsAreWaiting()
    {
        var snapshot = new Snapshot
        {
            Items =
            [
                Item("old", "approved"), Item("built", "approved", true), Item("new", "approved"),
                Item("filed", "filed"), Item("incomplete", "pending"), Item("queued", "queued")
            ]
        };

        Assert.Empty(ApprovalGroups.From(snapshot, null).NewlyApproved);
        var groups = ApprovalGroups.From(snapshot, new HashSet<string> { "old", "built" });
        Assert.Equal(["old", "new"], groups.ReadyToBuild.Select(item => item.Serial));
        Assert.Equal("built", Assert.Single(groups.Built).Serial);
        Assert.Equal("filed", Assert.Single(groups.Waiting).Serial);
        Assert.Equal("new", Assert.Single(groups.NewlyApproved).Serial);
        Assert.Equal("One new approval. A little closer.", groups.ResultTitle);
    }

    [Theory]
    [InlineData("11/30/2026", "2 days waiting")]
    [InlineData("2026-12-01", "1 day waiting")]
    [InlineData("12/03/2026", "0 days waiting")]
    [InlineData("1/2/2027", "0 days waiting")]
    [InlineData("", "Date unavailable")]
    [InlineData("2026-02-30", "Date unavailable")]
    public void WaitingUsesCalendarDaysAndHandlesMissingAndFutureDates(string filed, string expected) =>
        Assert.Equal(expected, ApprovalGroups.DaysWaiting(filed, new DateOnly(2026, 12, 2)));

    [Fact]
    public void ApprovalSubtitleUsesSnapshotCheckUntilAResultIsAvailable()
    {
        Assert.Equal("Not checked yet", ApprovalGroups.Subtitle(null, "", ""));
        Assert.Equal("Last checked yesterday · Sample", ApprovalGroups.Subtitle(null, "yesterday", "Sample"));
        Assert.StartsWith("Last checked ", ApprovalGroups.Subtitle(DateTimeOffset.Now, "", ""));
    }

    [Fact]
    public void PacketSelectionFollowsFiledOrderAndClearsWhenWorkspaceChanges()
    {
        var selection = new PacketSelection();
        selection.UseWorkspace("one");
        selection.Set("B", true);
        selection.Set("A", true);
        selection.Set("No longer filed", true);
        InventoryItem[] filed = [Item("A", "filed"), Item("B", "filed")];

        selection.UseWorkspace("one");
        Assert.Equal(["A", "B"], selection.Selected(filed));
        selection.UseWorkspace("two");
        Assert.Empty(selection.Selected(filed));
        selection.SetAll(filed, true);
        Assert.Equal(["A", "B"], selection.Selected(filed));
        selection.SetAll(filed, false);
        Assert.Empty(selection.Selected(filed));
    }

    [Fact]
    public void CatalogsReadEngineKeysAndPreserveDocumentAndVariantDetails()
    {
        var docs = JsonSerializer.Deserialize<DocumentCatalog>("""
            {"folder":"sample/out","files":[{"path":"sample/out/one.pdf","name":"one.pdf",
             "relative":"approved/one.pdf","group":"Approved PDFs","modified":1000.25}]}
            """, Engine.Json);
        var doc = Assert.Single(docs!.Files);
        Assert.Equal("approved/one.pdf", doc.Relative);
        Assert.Equal(1000.25, doc.Modified);
        var presets = JsonSerializer.Deserialize<LibraryPresetCatalog>("""
            {"presets":[{"id":"demo","name":"Demo","origin":"shared","variants":[{"id":"a",
             "label":"Variant A","model":"Sample","overall_length":"7.5",
             "calibers":[{"value":"one","label":"Choice"}]}]}],"problems":["Example problem"]}
            """, Engine.Json);
        Assert.Equal("Example problem", Assert.Single(presets!.Problems));
        var preset = Assert.Single(presets.Presets);
        Assert.Equal("shared", preset.Origin);
        var variant = Assert.Single(preset.Variants);
        Assert.Equal("7.5", variant.OverallLength);
        Assert.Equal("Choice", Assert.Single(variant.Calibers).Label);
    }

    private static InventoryItem Item(string serial, string status, bool built = false) =>
        new("inventory:" + serial, serial, "sample", "", "", status, "", "", "", "", "", "", built, "");
}
