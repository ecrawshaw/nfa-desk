using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NFADesk.Views;
using SkiaSharp;

namespace NFADesk.Tests;

public sealed class DocumentChipTests
{
    [Fact]
    public async Task SelectedPhotoShowsFileNameStatusAndThumbnail()
    {
        using var root = new TestDirectory();
        var path = root.Join("passport-photo.png");
        using (var photo = new SKBitmap(96, 72))
        {
            photo.Erase(SKColors.CornflowerBlue);
            using var png = photo.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, png.ToArray());
        }

        var token = TestContext.Current.CancellationToken;
        await HeadlessTest.RunAsync(async () =>
        {
            var chip = new DocumentChip(new Button { Content = "Replace…" }, _ => { });
            chip.SetFile(path, path, new("File found", true));
            var window = new Window { Content = chip };
            window.Show();
            try
            {
                var labels = chip.GetVisualDescendants().OfType<TextBlock>().ToArray();
                Assert.Contains(labels, label => label.Text == "passport-photo.png");
                Assert.Contains(labels, label => label.Text == "✓  File found" && label.Classes.Contains("success-text"));
                Assert.DoesNotContain(labels, label => label.Text?.Contains(path, StringComparison.Ordinal) == true);
                Assert.Equal(path, ToolTip.GetTip(chip));

                var thumbnail = Assert.Single(chip.GetVisualDescendants().OfType<Image>());
                for (var attempt = 0; attempt < 100 && thumbnail.Source is null; attempt++)
                    await Task.Delay(20, token);
                var bitmap = Assert.IsType<Bitmap>(thumbnail.Source);
                Assert.True(thumbnail.IsVisible);
                Assert.Equal(new Avalonia.PixelSize(48, 36), bitmap.PixelSize);
            }
            finally { window.Close(); }
        }, token);
    }
}
