using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Pages;
using static NFADesk.Views.LibraryParts;

namespace NFADesk.Views;

public sealed class DocumentsPage : UserControl
{
    public DocumentsPage(MainViewModel model)
    {
        var open = ViewParts.Button("Open documents folder", () => model.Reveal("out"));
        open.Bind(IsEnabledProperty, new Avalonia.Data.Binding(nameof(MainViewModel.Workspace))
        {
            Source = model, Converter = Avalonia.Data.Converters.ObjectConverters.IsNotNull
        });
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(28), Spacing = 16,
                Children =
                {
                    Header("Library", "Documents", "Your workspace's generated documents, saved locally.", open),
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
            yield return Heading(group, files.Length);
            yield return files.Length == 0 ? Empty($"No {group.ToLowerInvariant()} saved yet.") :
                Table(files, Column<DocumentCatalog.Document>("Document", file => new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new SelectableTextBlock { Text = file.Name, FontWeight = FontWeight.Medium },
                        Secondary(file.Relative, 12)
                    }
                }), Column<DocumentCatalog.Document>("Modified", file => Secondary(
                    DateTimeOffset.UnixEpoch.AddSeconds(file.Modified).ToLocalTime().ToString("MMM d, yyyy"), 13), 120),
                Column<DocumentCatalog.Document>("Actions", file => Actions(model, file), 310));
        }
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
