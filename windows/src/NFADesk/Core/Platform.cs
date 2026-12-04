using System.Diagnostics;

namespace NFADesk.Core;

public sealed partial class Platform(bool isWindows, string appData, string localAppData, string home)
{
    public static Platform Current { get; } = new(
        OperatingSystem.IsWindows(),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    public bool IsWindows { get; } = isWindows;
    private string SettingsDirectory => IsWindows
        ? Path.Combine(appData, "NFA Desk")
        : Path.Combine(home, "Library", "Application Support", "NFA Desk Windows");
    public string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");
    public string SetupDirectory => Path.Combine(SettingsDirectory, "Setup");
    public string ManagedHelperFolder => IsWindows
        ? Path.Combine(localAppData, "NFA Desk", "helper")
        : Path.Combine(home, "Library", "Application Support", "NFA Desk", "helper");
    public string RunLogs => IsWindows
        ? Path.Combine(localAppData, "NFA Desk", "Logs")
        : Path.Combine(home, "Library", "Application Support", "NFA Desk", "Runs", "Windows");
    public string CrashLogPath => Path.Combine(RunLogs, "crash.log");

    public string Python(string workspace) => IsWindows
        ? Path.Combine(workspace, ".venv", "Scripts", "python.exe")
        : Path.Combine(workspace, ".venv", "bin", "python");

    public string InstallerName => IsWindows ? "install.cmd" : "install.sh";
    public bool IsReady(string workspace)
    {
        var python = Python(workspace);
        if (!File.Exists(python)) return false;
        if (IsWindows || OperatingSystem.IsWindows()) return true;
        try
        {
            const UnixFileMode executable = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            return (File.GetUnixFileMode(python) & executable) != 0;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public ProcessStartInfo Install(string workspace) => IsWindows
        ? Command("cmd.exe", workspace, "/d", "/c", InstallerName)
        : Command("/bin/bash", workspace, "-x", InstallerName);

    public ProcessStartInfo ClassicHelper(string workspace) => IsWindows
        ? new ProcessStartInfo("cmd.exe", "/d /k atf.cmd") { WorkingDirectory = workspace, UseShellExecute = true }
        : Command("open", workspace, "-a", "Terminal", Path.Combine(workspace, "atf"));

    public ProcessStartInfo OpenPath(string path) => IsWindows
        ? new ProcessStartInfo(path) { UseShellExecute = true }
        : Command("open", "", path);

    public ProcessStartInfo RevealPath(string path) => IsWindows
        ? new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
        : Command("open", "", "-R", path);

    public static string Resource(string name) => Path.Combine(AppContext.BaseDirectory, "Resources", name + ".py");

    public static ProcessStartInfo Command(string executable, string workingDirectory, params string[] args)
    {
        var info = new ProcessStartInfo(executable) { WorkingDirectory = workingDirectory };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    public static void Open(ProcessStartInfo info) => Process.Start(info)?.Dispose();

    public static FileStream CreatePrivateFile(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.Read };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    public static void CreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
