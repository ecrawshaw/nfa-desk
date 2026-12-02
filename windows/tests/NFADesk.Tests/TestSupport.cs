using System.Text.Json;
using NFADesk.Core;

namespace NFADesk.Tests;

internal static class Protocol
{
    public static BridgeEvent Event(string json) => JsonSerializer.Deserialize<BridgeEvent>(json, Engine.Json)!;
    public static string Json(object value) => JsonSerializer.Serialize(value, Engine.Json);
}

internal sealed class TestDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("nfadesk-test-").FullName;
    public string Join(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
