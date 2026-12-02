using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NFADesk.Core;

/// <summary>Writes and flushes live protocol records and the app's fixed-button answers.</summary>
public sealed class RunLog : IDisposable
{
    private static readonly object RotationLock = new();
    private readonly object sync = new();
    private readonly FileStream output;

    public static string DirectoryPath => Platform.Current.RunLogs;
    public string Path { get; }

    public RunLog(string kind, string? directory = null, DateTimeOffset? at = null)
    {
        directory ??= DirectoryPath;
        Platform.CreatePrivateDirectory(directory);
        var timestamp = (at ?? DateTimeOffset.Now).ToLocalTime().ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture);
        var safeKind = string.Concat(kind.Where(c => char.IsLetterOrDigit(c) || c == '_'));
        var stem = $"{timestamp} {safeKind}";
        lock (RotationLock)
        {
            var candidate = System.IO.Path.Combine(directory, stem + ".jsonl");
            if (Directory.EnumerateFiles(directory).Any(file =>
                    System.IO.Path.GetFileName(file).StartsWith(stem, StringComparison.Ordinal) &&
                    System.IO.Path.GetExtension(file) == ".jsonl"))
                candidate = System.IO.Path.Combine(directory, $"{stem} ({Guid.NewGuid()}).jsonl");

            Path = candidate;
            output = Platform.CreatePrivateFile(Path);
            try
            {
                foreach (var old in Files(directory).Where(file => file != Path).Skip(49))
                    File.Delete(old);
            }
            catch
            {
                output.Dispose();
                throw;
            }
        }
    }

    public void Stdout(string line, DateTimeOffset? at = null)
    {
        string payload;
        try
        {
            using var _ = JsonDocument.Parse(line);
            payload = $"\"raw\":{line}";
        }
        catch (JsonException) { payload = $"\"t\":\"stdout\",\"text\":{JsonSerializer.Serialize(line)}"; }
        Append(payload, at);
    }

    public void Stderr(string line, DateTimeOffset? at = null) =>
        Append($"\"t\":\"stderr\",\"text\":{JsonSerializer.Serialize(line)}", at);

    public void Answer(int id, string? kind, string value)
    {
        if (kind == "continue" && value.Length == 0 || kind == "yesno" && value is "y" or "n")
            Append($"\"t\":\"answer\",\"id\":{id},\"value\":{JsonSerializer.Serialize(value)}");
    }

    private void Append(string payload, DateTimeOffset? at = null)
    {
        var timestamp = (at ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var bytes = Encoding.UTF8.GetBytes($"{{\"timestamp\":\"{timestamp}\",{payload}}}\n");
        lock (sync)
        {
            output.Write(bytes);
            output.Flush(flushToDisk: true);
        }
    }

    public static IReadOnlyList<string> Files(string? directory = null) =>
        new DirectoryInfo(directory ?? DirectoryPath).EnumerateFiles("*.jsonl")
            .OrderByDescending(file => file.CreationTimeUtc).ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .Select(file => file.FullName).ToArray();

    public void Dispose()
    {
        lock (sync) output.Dispose();
    }
}
