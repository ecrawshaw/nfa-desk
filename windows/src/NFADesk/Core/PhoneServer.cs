using CommunityToolkit.Mvvm.ComponentModel;

namespace NFADesk.Core;

/// <summary>Shares the inventory until the app stops the child or closes its stdin.</summary>
public sealed partial class PhoneServer(Platform? platform = null) : HelperSession
{
    // Use the helper's server implementation with an interruptible wait instead of the CLI's indefinite wait.
    private const string Serve = """
        import os, sys
        sys.path[:0] = sys.argv[1:3]
        from stopwatch import Input, start
        from phone import start as serve

        start(os.environ["NFADESK_STOP_FILE"])
        server, link = serve(on_event=lambda text: print("  phone: " + text))
        try:
            print("Open on your phone (same Wi-Fi): " + link)
            try:
                import segno
            except ImportError:
                pass
            else:
                qr = segno.make_qr(link, error="m")
                print("  qr: " + "/".join("".join(str(cell) for cell in row) for row in qr.matrix))
            Input(sys.stdin).readline()
        except KeyboardInterrupt:
            pass
        finally:
            server.shutdown()
            server.server_close()
        """;

    private const string LinkPrefix = "Open on your phone (same Wi-Fi): ";
    private const string EventPrefix = "  phone: ";
    private readonly List<string> events = [];

    [ObservableProperty] private string link = "";
    [ObservableProperty] private string? error;
    public IReadOnlyList<string> Events => events;

    public void Start(string workspace)
    {
        if (Connected) return;
        Link = "";
        Qr = null;
        Error = null;
        events.Clear();
        OnPropertyChanged(nameof(Events));
        var info = Platform.Command((platform ?? Platform.Current).Python(workspace), workspace, "-c", Serve,
            Path.Combine(AppContext.BaseDirectory, "Resources"), Path.Combine(workspace, "src"));
        try { _ = Launch(info); }
        catch (Exception ex) { Error = ex.Message; }
    }

    public void Stop() => Interrupt();

    protected override void ReadStdout(string line) => Receive(line);
    protected override void ReadStderr(string line) => Receive(line);

    private void Receive(string line)
    {
        var index = line.IndexOf(LinkPrefix, StringComparison.Ordinal);
        if (index >= 0) Link = line[(index + LinkPrefix.Length)..].Trim();
        else if (line.StartsWith(QrPrefix, StringComparison.Ordinal))
            Qr = PhoneQr.Parse(line[QrPrefix.Length..]);
        else if (line.StartsWith(EventPrefix, StringComparison.Ordinal))
        {
            events.Add(line[EventPrefix.Length..]);
            if (events.Count > 20) events.RemoveAt(0);
            OnPropertyChanged(nameof(Events));
        }
    }

    protected override void OnExited(int code)
    {
        if (code != 0 && !StopRequested && Link.Length == 0)
            Error = "The phone page couldn't start. Check setup, or run Install / repair dependencies.";
        Link = "";
        Qr = null;
    }
}
