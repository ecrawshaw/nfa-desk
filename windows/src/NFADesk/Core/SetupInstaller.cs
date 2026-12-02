using CommunityToolkit.Mvvm.ComponentModel;

namespace NFADesk.Core;

public sealed partial class SetupInstaller(Platform? platform = null) : HelperSession
{
    [ObservableProperty] private InstallPhase phase;
    [ObservableProperty] private string log = "";
    [ObservableProperty] private int? exitCode;

    public string? Workspace { get; private set; }

    public async Task<int> RunAsync(string workspace)
    {
        if (Running) return -1;
        Workspace = workspace;
        Phase = InstallPhase.Starting;
        Log = "";
        ExitCode = null;
        var info = (platform ?? Platform.Current).Install(workspace);
        info.Environment["NO_COLOR"] = "1";
        try { return await Launch(info, keepInputOpen: false); }
        catch (Exception ex)
        {
            Append(ex.Message);
            ExitCode = -1;
            return -1;
        }
    }

    protected override void ReadStdout(string line) => Append(line);
    protected override void ReadStderr(string line) => Append(line);

    private void Append(string line)
    {
        Log += line + "\n";
        Phase = InstallPhases.Parse(line, Phase);
    }

    protected override void OnExited(int code)
    {
        if (code == 0) Phase = InstallPhase.Complete;
        ExitCode = code;
    }
}
