using Avalonia;
using Avalonia.Automation;
using NFADesk.Core;
using Avalonia.Controls;
using Avalonia.Layout;
using FluentAvalonia.UI.Controls;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Pages;
using static NFADesk.Views.LibraryParts;

namespace NFADesk.Views;

public sealed class DocumentsPage : UserControl
{
    public DocumentsPage(MainViewModel model, Control? overflow = null)
    {
        var open = ViewParts.Button("Open documents folder", () => model.Reveal("out"), accent: true);
        open.Bind(IsEnabledProperty, new Avalonia.Data.Binding(nameof(MainViewModel.Workspace))
        {
            Source = model, Converter = Avalonia.Data.Converters.ObjectConverters.IsNotNull
        });
        Content = new ScrollViewer
        {
            Padding = new Thickness(0, 0, 16, 0),
            Content = new StackPanel
            {
                Classes = { "page" }, Spacing = 16,
                Children =
                {
                    Header("Documents", "Your workspace's generated documents, saved locally.", open, overflow),
                    DocumentLibrary.Create(model)
                }
            }
        };
    }
}

internal static class DocumentLibrary
{
    private static readonly string[] Groups = ["Approved PDFs", "5320.23 copies", "CLEO packets", "Exports", "Other documents"];

    public static Control Create(MainViewModel model, string? group = null) =>
        new CatalogSection<DocumentCatalog>(model, "documents", "Reading documents…", true,
            catalog => Render(model, catalog, group is null ? Groups : [group]),
            refresh => Across(Heading(group is null ? "Document library" : "Packets already made"), refresh));

    private static IEnumerable<Control> Render(MainViewModel model, DocumentCatalog catalog, string[] groups)
    {
        foreach (var group in groups)
        {
            var files = catalog.Files.Where(file => file.Group == group).ToArray();
            var columns = new List<DataGridColumn> { Column<DocumentCatalog.Document>("Document", FileLabel) };
            if (group == "CLEO packets")
            {
                columns.Add(Column<DocumentCatalog.Document>("Serial number", file =>
                {
                    var serials = file.Serials is { Length: > 0 } ? string.Join(", ", file.Serials) : "Unknown";
                    var label = ViewParts.Text(serials);
                    ToolTip.SetTip(label, serials);
                    return label;
                }, 144));
                columns.Add(Column<DocumentCatalog.Document>("Mailed", file => Mailed(model, file), 72));
            }
            columns.Add(Column<DocumentCatalog.Document>("Modified", file => ViewParts.Caption(
                DateTimeOffset.UnixEpoch.AddSeconds(file.Modified).ToLocalTime().ToString("MMM d, yyyy")), 108));
            columns.Add(Column<DocumentCatalog.Document>("Actions", file => Actions(model, file), 352));
            yield return SectionCard(Heading(group, files.Length), files.Length == 0
                ? Empty($"No {group.ToLowerInvariant()} saved yet.") : Table(files, columns.ToArray()));
        }
    }

    private static Control Mailed(MainViewModel model, DocumentCatalog.Document file)
    {
        var check = new CheckBox { IsChecked = file.Mailed, IsEnabled = file.Key != null };
        AutomationProperties.SetName(check, $"Mailed: {file.Name}");
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            var mailed = check.IsChecked == true;
            try
            {
                await model.EngineAsync<Ignored>("packet_mailed", new { file.Relative, file.Key, mailed });
                file.Mailed = mailed;
            }
            catch (Exception ex) { check.IsChecked = file.Mailed; model.Error = ex.Message; }
            finally { check.IsEnabled = true; }
        };
        return check;
    }

    private static Control FileLabel(DocumentCatalog.Document file)
    {
        var valid = File.Exists(file.Path);
        var status = ViewParts.Caption(valid ? "✓  File found" : "⚠  Missing");
        status.Classes.Add(valid ? "success-text" : "warning-text");
        var name = ViewParts.TextOf(new SelectableTextBlock(), file.Name, "body-strong");
        name.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
        name.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        var icon = new SymbolIcon { Symbol = Symbol.Document, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        var label = new DockPanel
        {
            Children = { icon, new StackPanel { Spacing = 4, Children = { name, status } } }
        };
        ToolTip.SetTip(label, file.Path);
        return label;
    }

    private static Control Actions(MainViewModel model, DocumentCatalog.Document file)
    {
        var reveal = OperatingSystem.IsWindows() ? "Show in File Explorer" : "Show in Finder";
        var preview = new Button { Content = "Quick Look" };
        preview.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(preview) is Window owner)
                await DocumentPreview.ShowAsync(model, file, owner);
        };
        return ViewParts.Row(preview, ViewParts.Button("Open", () => OpenDocument(model, file.Path)),
            ViewParts.Button(reveal, () => model.RevealPath(file.Path)));
    }
}
