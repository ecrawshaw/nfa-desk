using System.Diagnostics;

namespace NFADesk.Core;

public sealed class StopFile : IDisposable
{
    public const string Variable = "NFADESK_STOP_FILE";
    public static TimeSpan GracePeriod { get; } = TimeSpan.FromSeconds(30);
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"nfadesk-{Guid.NewGuid():N}.stop");

    public void Attach(ProcessStartInfo info) => info.Environment[Variable] = Path;

    public void Request()
    {
        using var signal = new FileStream(Path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
    }

    public void Dispose()
    {
        try { File.Delete(Path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
