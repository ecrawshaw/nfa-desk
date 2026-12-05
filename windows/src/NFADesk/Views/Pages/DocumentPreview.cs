using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Pages;

namespace NFADesk.Views;

internal static class DocumentPreview
{
    public static async Task ShowAsync(MainViewModel model, DocumentCatalog.Document file, Window owner)
    {
        var extension = Path.GetExtension(file.Path).ToLowerInvariant();
        if (extension is not (".txt" or ".csv" or ".json" or ".zip"))
        {
            model.OpenPath(file.Path);
            return;
        }

        var preview = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            FontFamily = FontFamily.Parse("monospace"), Text = "Reading document…"
        };
        var window = new Window
        {
            Title = file.Name, Width = 720, Height = 500, MinWidth = 320, MinHeight = 240,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var close = ViewParts.Button("Close", window.Close);
        close.IsCancel = true;
        var actions = ViewParts.Row(ViewParts.Button("Open", () => model.OpenPath(file.Path), accent: true), close);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 12, Margin = new Thickness(16) };
        Grid.SetRow(actions, 1);
        grid.Children.AddRange([preview, actions]);
        window.Content = grid;
        window.Opened += async (_, _) =>
        {
            try
            {
                preview.Text = extension == ".zip" ? await Task.Run(() => ReadArchive(file.Path)) : await ReadTextAsync(file.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                preview.Text = ex.Message;
            }
        };
        await window.ShowDialog(owner);
    }

    private static async Task<string> ReadTextAsync(string path)
    {
        using var reader = new StreamReader(path);
        const int limit = 65536;
        var buffer = new char[limit + 1];
        var length = await reader.ReadBlockAsync(buffer);
        return new string(buffer, 0, Math.Min(length, limit)) + (length > limit ? "\n…" : "");
    }

    private static string ReadArchive(string path)
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(path);
        return string.Join('\n', archive.Entries.Take(500).Select(entry => entry.FullName)) +
            (archive.Entries.Count > 500 ? "\n…" : "");
    }
}
