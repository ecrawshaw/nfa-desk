using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using NFADesk.Core;
using NFADesk.ViewModels;
using NFADesk.ViewModels.Settings;
using static NFADesk.Views.FilingControls;

namespace NFADesk.Views;

/// <summary>Makes a signed 5320.23 template (ATF copy + CLEO copy) in the app: the helper's build_5320 via engine
/// template_form / template_check / template_build. The SSN box is optional; its value lives only in this sheet's
/// answers and the one template_build call, and is printed on the ATF copy (never saved in settings).</summary>
public sealed class TemplateBuilderSheet : FilingSheet
{
    internal sealed record Field(string Key, string Label, string Kind, bool Required, string[]? Choices);
    internal sealed record Group(string Title, string? Note, Field[] Fields);
    internal sealed record FormPayload(Group[] Groups, Dictionary<string, JsonElement> Values);
    private sealed record Checked(string[] Problems);
    internal sealed record Built(string Atf, string Cleo, string[] Previews);

    private readonly int person;
    private readonly IReadOnlyDictionary<string, string> known;
    private readonly Dictionary<string, Func<object?>> readers = [];
    private readonly ContentControl body = new();
    private readonly ContentControl footer = new();
    private readonly StackPanel problems = Stack(4);
    private readonly SignaturePad pad = new();
    private Built? built;
    private bool working;

    public TemplateBuilderSheet(MainViewModel model, int person, IReadOnlyDictionary<string, string>? known = null) : base(model, 760, 820)
    {
        this.person = person;
        this.known = known ?? new Dictionary<string, string>();
        Content = Layout(Stack(4, ViewParts.Text("Make your 5320.23 template", 22, true),
                Secondary("Answer once, sign, and the app makes the ATF copy and the CLEO copy. Each filing stamps the serial, caliber and date.", 13)),
            body, footer, 12);
        body.Content = Loading("Loading the questionnaire…");
        footer.Content = Footer(null, CloseButton());
        AttachedToVisualTree += (_, _) => _ = LoadAsync();
    }

    /// <summary>The built copies once the person chose "Use this template"; null when cancelled.</summary>
    internal Built? Result { get; private set; }

    protected override bool PreventClose => working;

    private async Task LoadAsync()
    {
        try
        {
            var form = await Model.EngineAsync<FormPayload>("template_form", new { person = person + 1 });
            ShowForm(form);
        }
        catch (Exception ex) { body.Content = Label(ex.Message, ErrorBrush); }
    }

    private static string Initial(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private void ShowForm(FormPayload form)
    {
        var panel = Stack(18);
        foreach (var group in form.Groups)
        {
            var section = Stack(10, ViewParts.Text(group.Title, 16, true));
            if (group.Note is { Length: > 0 }) section.Children.Add(Secondary(group.Note, 12));
            foreach (var field in group.Fields)
            {
                var start = known.TryGetValue(field.Key, out var k) && k.Length > 0 ? k
                    : form.Values.TryGetValue(field.Key, out var v) ? Initial(v) : "";
                var list = form.Values.TryGetValue(field.Key, out var raw) && raw.ValueKind == JsonValueKind.Array
                    ? raw.EnumerateArray().Select(x => x.GetString() ?? "").ToHashSet() : [];
                section.Children.Add(Editor(field, start, list));
            }
            panel.Children.Add(section);
        }
        panel.Children.Add(Stack(8, ViewParts.Text("Sign", 16, true),
            Secondary("Sign with your mouse, trackpad or pen, the way you sign on paper. It goes on the signature line of both copies.", 12),
            new Border { Child = pad, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Background = Brushes.White, CornerRadius = new CornerRadius(4) },
            ViewParts.Button("Clear signature", pad.Clear)));
        panel.Children.Add(problems);
        body.Content = Scroll(panel);
        footer.Content = Footer(null, CloseButton(), ViewParts.Button("Make the PDFs", () => _ = BuildAsync(), accent: true));
    }

    private Control Editor(Field field, string start, HashSet<string> list)
    {
        var label = field.Required ? field.Label : $"{field.Label} · optional";
        switch (field.Kind)
        {
            case "yesno" or "choice":
                var groupName = $"tpl-{field.Key}";
                var buttons = (field.Choices ?? []).Select(choice => new RadioButton
                {
                    Content = choice, GroupName = groupName, IsChecked = choice == start, Margin = new Thickness(0, 0, 14, 0)
                }).ToArray();
                readers[field.Key] = () => buttons.FirstOrDefault(b => b.IsChecked == true)?.Content as string ?? "";
                var row = ViewParts.Row(buttons.Cast<Control>().ToArray());
                return Stack(4, new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, row);
            case "multichoice":
                var boxes = (field.Choices ?? []).Select(choice => new CheckBox { Content = choice, IsChecked = list.Contains(choice) }).ToArray();
                readers[field.Key] = () => boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Content!).ToArray();
                var wrap = new WrapPanel();
                foreach (var box in boxes) { box.Margin = new Thickness(0, 0, 14, 4); wrap.Children.Add(box); }
                return Stack(4, ViewParts.Text(label), wrap);
            default:
                var input = Named(new TextBox
                {
                    Text = start, HorizontalAlignment = HorizontalAlignment.Stretch,
                    Watermark = field.Kind switch { "date" => "MM/DD/YYYY", "state" => "e.g. GA", "zip" => "5 digits", _ => "" }
                }, field.Label);
                if (field.Kind == "secret")
                {
                    input.PasswordChar = '•';
                    input.RevealPassword = false;
                }
                readers[field.Key] = () => input.Text?.Trim() ?? "";
                return Stack(4, ViewParts.Text(label), input);
        }
    }

    internal Dictionary<string, object?> Answers() => readers.ToDictionary(pair => pair.Key, pair => pair.Value());

    private async Task BuildAsync()
    {
        if (working) return;
        working = true;
        problems.Children.Clear();
        var signature = Path.Combine(Path.GetTempPath(), $"nfa-desk-signature-{Guid.NewGuid():N}.png");
        try
        {
            var answers = Answers();
            var check = await Model.EngineAsync<Checked>("template_check", new { answers });
            foreach (var problem in check.Problems) problems.Children.Add(Label(problem, ErrorBrush, 13));
            if (check.Problems.Length > 0) return;
            if (pad.IsEmpty)
            {
                problems.Children.Add(Label("Sign in the box above first.", ErrorBrush, 13));
                return;
            }
            pad.SavePng(signature);
            built = await Model.EngineAsync<Built>("template_build", new { answers, signature, person = person + 1 });
            ShowPreview(built);
        }
        catch (Exception ex) { problems.Children.Add(Label(ex.Message, ErrorBrush, 13)); }
        finally
        {
            try { File.Delete(signature); } catch (IOException) { }
            working = false;
        }
    }

    private void ShowPreview(Built result)
    {
        var editor = body.Content;
        var pages = Stack(12, Secondary("Check every answer. This is the ATF copy; the CLEO copy is the same without the SSN, UPIN and serial.", 13));
        foreach (var file in result.Previews)
        {
            try { pages.Children.Add(new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = new Image { Source = new Bitmap(file), Stretch = Stretch.Uniform } }); }
            catch (Exception) { pages.Children.Add(Label($"Couldn't show {Path.GetFileName(file)}", WarningBrush, 12)); }
        }
        pages.Children.Add(Secondary($"Saved in {Path.GetDirectoryName(result.Atf)}", 12));
        body.Content = Scroll(pages);
        footer.Content = Footer(null,
            ViewParts.Button("Back to edit", () => { body.Content = editor; footer.Content = Footer(null, CloseButton(), ViewParts.Button("Make the PDFs", () => _ = BuildAsync(), accent: true)); }),
            ViewParts.Button("Use this template", () => { Result = result; Close(); }, accent: true));
    }

    /// <summary>Builder answers known from the (maybe unsaved) settings form for person <paramref name="index"/>.</summary>
    internal static Dictionary<string, string> Known(SettingsForm form, int index)
    {
        string T(string path) => form.Text(path).Trim();
        var p = $"responsible_persons.{index}";
        var name = string.Join(" ", new[] { "first_name", "middle_name", "last_name", "suffix" }.Select(k => T($"{p}.{k}")).Where(x => x.Length > 0));
        var values = new Dictionary<string, string>
        {
            ["applicant_name"] = T("trust.name"), ["name"] = name,
            ["street"] = T($"{p}.home_address.street"), ["city"] = T($"{p}.home_address.city"),
            ["state"] = T($"{p}.home_address.state"), ["zip"] = T($"{p}.home_address.zip"),
            ["email"] = T($"{p}.email"), ["dob"] = T($"{p}.dob"), ["model"] = T("firearm.model"),
            ["birth_state"] = T($"{p}.place_of_birth.state"),
        };
        if (index == 0)
            foreach (var (key, path) in new[] { ("cleo_agency", "cleo.department"), ("cleo_official", "cleo.official"), ("cleo_title", "cleo.title"),
                         ("cleo_street", "cleo.address.street"), ("cleo_city", "cleo.address.city"), ("cleo_state", "cleo.address.state"), ("cleo_zip", "cleo.address.zip") })
                values[key] = T(path);
        return values.Where(pair => pair.Value.Length > 0).ToDictionary();
    }
}

/// <summary>Draw-to-sign box. Strokes are kept as points; SavePng writes only the inked area, transparent around it.</summary>
public sealed class SignaturePad : Control
{
    private readonly List<List<Point>> strokes = [];
    private List<Point>? current;
    private static readonly Pen Ink = new(Brushes.Black, 2.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

    public SignaturePad()
    {
        Height = 150;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Cursor = new Cursor(StandardCursorType.Cross);
        ClipToBounds = true;
    }

    public bool IsEmpty => strokes.All(stroke => stroke.Count < 2);

    /// <summary>Adds a finished stroke (tests; the pointer handlers do this while drawing).</summary>
    internal void AddStroke(params Point[] points)
    {
        strokes.Add([.. points]);
        InvalidateVisual();
    }

    public void Clear()
    {
        strokes.Clear();
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        e.Pointer.Capture(this);
        current = [e.GetPosition(this)];
        strokes.Add(current);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (current is null) return;
        foreach (var point in e.GetIntermediatePoints(this)) current.Add(point.Position);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        current = null;
        e.Pointer.Capture(null);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));  // hit-testable everywhere
        var baseline = Bounds.Height - 30;
        context.DrawLine(new Pen(Brushes.LightGray, 1), new Point(16, baseline), new Point(Bounds.Width - 16, baseline));
        Draw(context, strokes, default);
    }

    private static void Draw(DrawingContext context, IEnumerable<List<Point>> lines, Vector offset)
    {
        foreach (var stroke in lines)
            for (var i = 1; i < stroke.Count; i++)
                context.DrawLine(Ink, stroke[i - 1] - offset, stroke[i] - offset);
    }

    public void SavePng(string path) => File.WriteAllBytes(path, Png(strokes));

    /// <summary>The strokes as a PNG: black ink on transparent, cropped to the inked area plus a margin, at 3x.
    /// Drawn and encoded here (no renderer), so it is the same on every platform and in tests.</summary>
    internal static byte[] Png(IReadOnlyList<List<Point>> lines)
    {
        const double margin = 6, scale = 3, radius = 1.2 * scale;
        var points = lines.Where(l => l.Count > 1).SelectMany(l => l).ToArray();
        if (points.Length == 0) throw new InvalidOperationException("Nothing is signed");
        var left = points.Min(p => p.X) - margin;
        var top = points.Min(p => p.Y) - margin;
        var width = (int)Math.Ceiling((points.Max(p => p.X) + margin - left) * scale);
        var height = (int)Math.Ceiling((points.Max(p => p.Y) + margin - top) * scale);
        var alpha = new byte[width * height];
        void Dot(double cx, double cy)
        {
            for (var y = (int)(cy - radius - 1); y <= (int)(cy + radius + 1); y++)
                for (var x = (int)(cx - radius - 1); x <= (int)(cx + radius + 1); x++)
                {
                    if (x < 0 || y < 0 || x >= width || y >= height) continue;
                    var d = Math.Sqrt((x + .5 - cx) * (x + .5 - cx) + (y + .5 - cy) * (y + .5 - cy));
                    var a = (byte)Math.Clamp((radius + .5 - d) * 255, 0, 255);
                    if (a > alpha[y * width + x]) alpha[y * width + x] = a;
                }
        }
        foreach (var line in lines.Where(l => l.Count > 1))
            for (var i = 1; i < line.Count; i++)
            {
                var (ax, ay) = ((line[i - 1].X - left) * scale, (line[i - 1].Y - top) * scale);
                var (bx, by) = ((line[i].X - left) * scale, (line[i].Y - top) * scale);
                var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(bx - ax), Math.Abs(by - ay))));
                for (var k = 0; k <= steps; k++) Dot(ax + (bx - ax) * k / steps, ay + (by - ay) * k / steps);
            }
        var raw = new byte[height * (1 + width * 4)];
        for (var y = 0; y < height; y++)
        {
            var row = y * (1 + width * 4);  // filter byte 0, then RGBA (black, alpha = ink)
            for (var x = 0; x < width; x++) raw[row + 1 + x * 4 + 3] = alpha[y * width + x];
        }
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; header[9] = 6;  // 8-bit RGBA
        Chunk(png, "IHDR", header);
        using (var compressed = new MemoryStream())
        {
            using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(raw);
            Chunk(png, "IDAT", compressed.ToArray());
        }
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        var typed = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        png.Write(typed);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(number, Crc(typed));
        png.Write(number);
    }

    private static uint Crc(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}
