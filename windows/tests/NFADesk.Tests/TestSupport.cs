using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using NFADesk.Core;

[assembly: AvaloniaTestApplication(typeof(NFADesk.Tests.HeadlessTest))]

namespace NFADesk.Tests;

internal static class HeadlessTest
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static HeadlessUnitTestSession Session => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(HeadlessTest).Assembly);

    public static Task RunAsync(Action action, CancellationToken token) => Session.Dispatch(action, token);

    public static Task RunAsync(Func<Task> action, CancellationToken token) =>
        Session.Dispatch(async () =>
        {
            await action();
            return true;
        }, token);
}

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
