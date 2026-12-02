using System.Text;

namespace NFADesk.Core;

public sealed record AnsiStyle(bool Bold = false, bool Dim = false, bool Italic = false,
    bool Underline = false, int? Color = null);
public sealed record AnsiRun(string Text, AnsiStyle Style);

public sealed record LogLine(int Id, IReadOnlyList<AnsiRun> Runs)
{
    public string Text => string.Concat(Runs.Select(run => run.Text));
}

/// <summary>Parses 16-colour ANSI into text runs without depending on a UI framework.</summary>
public sealed class AnsiRenderer
{
    private readonly List<LogLine> lines = [];
    private List<AnsiRun> current = [];
    private string pending = "";
    private int nextId;
    private AnsiStyle style = new();
    public IReadOnlyList<LogLine> Lines => lines;
    public IReadOnlyList<LogLine> AllLines => current.Count == 0 ? lines.ToArray() : [.. lines, new(nextId, current.ToArray())];

    public void Clear()
    {
        lines.Clear();
        current.Clear();
        pending = "";
    }

    public void Feed(string chunk)
    {
        var text = pending + chunk;
        pending = "";
        var run = new StringBuilder();
        void Flush()
        {
            if (run.Length == 0) return;
            current.Add(new AnsiRun(run.ToString(), style));
            run.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\x1b')
            {
                var end = FindEscapeEnd(text, i);
                if (end < 0) { pending = text[i..]; break; }
                if (text[i + 1] == '[' && text[end] == 'm')
                {
                    Flush();
                    Apply(text[(i + 2)..end]);
                }
                i = end;
            }
            else if (c == '\n' || (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n'))
            {
                if (c == '\r') i++;
                Flush();
                lines.Add(new LogLine(nextId++, current));
                current = [];
            }
            else if (c == '\r')
            {
                if (i == text.Length - 1) { pending = "\r"; break; }
                run.Clear();
                current.Clear();
            }
            else if (c is not ('\a' or '\b')) run.Append(c);
        }
        Flush();
        if (lines.Count > 5000) lines.RemoveRange(0, lines.Count - 5000);
    }

    private static int FindEscapeEnd(string text, int start)
    {
        if (start == text.Length - 1) return -1;
        if (text[start + 1] == '[')
        {
            for (var i = start + 2; i < text.Length; i++)
                if (char.IsLetter(text[i]) || text[i] == '~') return i;
            return -1;
        }
        if (text[start + 1] == ']')
        {
            for (var i = start + 2; i < text.Length; i++)
            {
                if (text[i] == '\a') return i;
                if (text[i] == '\x1b' && i + 1 < text.Length && text[i + 1] == '\\') return i + 1;
            }
            return -1;
        }
        return start + 1;
    }

    private void Apply(string parameters)
    {
        var codes = parameters.Split(';').Select(value => int.TryParse(value, out var code) ? code : 0).ToArray();
        for (var i = 0; i < codes.Length; i++)
        {
            var code = codes[i];
            style = code switch
            {
                0 => new AnsiStyle(),
                1 => style with { Bold = true },
                2 => style with { Dim = true },
                3 => style with { Italic = true },
                4 => style with { Underline = true },
                22 => style with { Bold = false, Dim = false },
                23 => style with { Italic = false },
                24 => style with { Underline = false },
                >= 30 and <= 37 or >= 90 and <= 97 => style with { Color = code },
                39 => style with { Color = null },
                _ => style
            };
            if (code is 38 or 48) i += i + 1 < codes.Length && codes[i + 1] == 5 ? 2 : 4;
        }
    }
}
