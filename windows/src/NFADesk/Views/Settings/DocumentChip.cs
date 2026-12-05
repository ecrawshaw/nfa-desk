using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FluentAvalonia.UI.Controls;

namespace NFADesk.Views;

internal sealed class DocumentChip : Border
{
    protected override Type StyleKeyOverride => typeof(Border);

    internal readonly record struct Status(string Message, bool? Valid = null)
    {
        public static Status FromCheck(string level, string detail) => new(
            $"{(level switch { "ok" => "Valid", "missing" => "Missing", "warn" => "Check", _ => "Problem" })} · {detail}",
            level == "ok");
    }

    private const int ThumbnailSize = 48;
    private readonly Image thumbnail = new() { Stretch = Stretch.Uniform, IsVisible = false };
    private readonly SymbolIcon icon = new() { Symbol = Symbol.Document, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, FontSize = 20 };
    private readonly TextBlock file = ViewParts.BodyStrong(null);
    private readonly TextBlock status = ViewParts.Caption(null);
    private readonly Button show;
    private string path = "";
    private string? resolvedPath;
    private bool attached;
    private int thumbnailRequest;

    public DocumentChip(Button choose, Action<string> reveal, Button? overflow = null)
    {
        Classes.Add("card");
        Padding = new Thickness(8);
        file.TextWrapping = TextWrapping.NoWrap;
        file.TextTrimming = TextTrimming.CharacterEllipsis;
        var preview = new Border
        {
            Width = ThumbnailSize, Height = ThumbnailSize, CornerRadius = new CornerRadius(4), ClipToBounds = true,
            Classes = { "document-preview" }, Child = new Grid { Children = { icon, thumbnail } }
        };
        var details = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
            Classes = { "document-details" }, Children = { file, status } };
        Grid.SetColumn(details, 1);
        show = ViewParts.Button("Show", () => reveal(path));
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right, Classes = { "document-actions" }, Children = { show, choose } };
        if (overflow is not null) actions.Children.Add(overflow);
        Child = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 8, Classes = { "document-layout" }, Children = { preview, details, actions }
        };

        AttachedToVisualTree += (_, _) => { attached = true; RefreshThumbnail(); };
        DetachedFromVisualTree += (_, _) =>
        {
            attached = false;
            thumbnailRequest++;
            SetThumbnail(null);
        };
    }

    public void SetFile(string selected, string? resolved, Status result)
    {
        path = selected;
        resolvedPath = resolved;
        file.Text = path.Length == 0 ? "No file selected" : Path.GetFileName(path.Replace('\\', '/'));
        ToolTip.SetTip(this, resolved ?? (path.Length == 0 ? null : path));
        show.IsEnabled = path.Length > 0;
        SetStatus(result);
        if (attached) RefreshThumbnail();
    }

    public void SetStatus(Status result)
    {
        var message = result.Message;
        if (!string.IsNullOrEmpty(resolvedPath)) message = message.Replace(resolvedPath, file.Text!);
        if (path.Length != 0) message = message.Replace(path, file.Text!);
        status.Text = (result.Valid switch { true => "✓  ", false => "⚠  ", _ => "" }) + message;
        status.Classes.Set("success-text", result.Valid == true);
        status.Classes.Set("document-warning", result.Valid == false);
    }

    private void RefreshThumbnail()
    {
        SetThumbnail(null);
        var request = ++thumbnailRequest;
        if (resolvedPath is { } image && Path.GetExtension(image).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png")
            _ = LoadThumbnailAsync(image, request);
    }

    private async Task LoadThumbnailAsync(string image, int request)
    {
        var bitmap = await Task.Run(() => DecodeThumbnail(image));
        if (request == thumbnailRequest) SetThumbnail(bitmap);
        else bitmap?.Dispose();
    }

    private static Bitmap? DecodeThumbnail(string image)
    {
        try
        {
            using var stream = File.OpenRead(image);
            return Bitmap.DecodeToWidth(stream, ThumbnailSize, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception)
        {
            // Missing, inaccessible, or undecodable photos keep the document icon.
            return null;
        }
    }

    private void SetThumbnail(Bitmap? bitmap)
    {
        var previous = thumbnail.Source as Bitmap;
        thumbnail.Source = bitmap;
        thumbnail.IsVisible = bitmap is not null;
        icon.IsVisible = bitmap is null;
        previous?.Dispose();
    }
}
