using System.Text;

namespace NFADesk.Core;

/// <summary>Frames bytes before decoding, so split UTF-8 codepoints survive reads.</summary>
public sealed class LineSplitter(Action<byte[]> onLine)
{
    private readonly List<byte> buffer = [];
    private readonly object sync = new();

    public void Feed(ReadOnlySpan<byte> bytes, bool finish = false)
    {
        lock (sync)
        {
            foreach (var value in bytes)
            {
                if (value == (byte)'\n') Emit();
                else buffer.Add(value);
            }
            if (finish && buffer.Count > 0) Emit();
        }
    }

    private void Emit()
    {
        var line = buffer.ToArray();
        buffer.Clear();
        onLine(line);
    }
}

public sealed class FilingLineParser
{
    private readonly List<string> lines = [];
    private readonly LineSplitter splitter;

    public FilingLineParser() => splitter = new LineSplitter(bytes =>
    {
        var line = Encoding.UTF8.GetString(bytes);
        if (!string.IsNullOrWhiteSpace(line)) lines.Add(line);
    });

    public IReadOnlyList<string> Feed(ReadOnlySpan<byte> bytes, bool finish = false)
    {
        lines.Clear();
        splitter.Feed(bytes, finish);
        return lines.ToArray();
    }
}
