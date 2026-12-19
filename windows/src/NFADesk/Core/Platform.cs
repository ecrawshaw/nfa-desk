using System.Diagnostics;

namespace NFADesk.Core;

public enum HostOS { Windows, Mac, Linux }

public sealed partial class Platform(HostOS os, string appData, string localAppData, string home)
{
    // Linux: .NET maps ApplicationData to $XDG_CONFIG_HOME (~/.config) and LocalApplicationData to $XDG_DATA_HOME
    // (~/.local/share), so the Windows layout under those folders follows the XDG conventions.
    public static Platform Current { get; } = new(
        CurrentOS,
        Folder(Environment.SpecialFolder.ApplicationData),
        Folder(Environment.SpecialFolder.LocalApplicationData),
        Folder(Environment.SpecialFolder.UserProfile));

    // DoNotVerify: without it .NET returns "" for a folder that doesn't exist yet (a fresh Linux account has no
    // ~/.local/share), and every path below would become relative to the current directory.
    private static string Folder(Environment.SpecialFolder folder) =>
        Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);

    public static HostOS CurrentOS =>
        OperatingSystem.IsWindows() ? HostOS.Windows : OperatingSystem.IsMacOS() ? HostOS.Mac : HostOS.Linux;

    public Platform(bool isWindows, string appData, string localAppData, string home)
        : this(isWindows ? HostOS.Windows : HostOS.Mac, appData, localAppData, home) { }

    public HostOS OS { get; } = os;
    public bool IsWindows => OS == HostOS.Windows;
    public bool IsLinux => OS == HostOS.Linux;
    private string SettingsDirectory => OS == HostOS.Mac
        ? Path.Combine(home, "Library", "Application Support", "NFA Desk Windows")
        : Path.Combine(appData, "NFA Desk");
    public string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");
    public string SetupDirectory => Path.Combine(SettingsDirectory, "Setup");
    public string ManagedHelperFolder => OS == HostOS.Mac
        ? Path.Combine(home, "Library", "Application Support", "NFA Desk", "helper")
        : Path.Combine(localAppData, "NFA Desk", "helper");
    public string RunLogs => OS == HostOS.Mac
        ? Path.Combine(home, "Library", "Application Support", "NFA Desk", "Runs", "Windows")
        : Path.Combine(localAppData, "NFA Desk", "Logs");

    /// <summary>"Show in …" wording for the system file manager.</summary>
    public static string FileManager => CurrentOS switch
    {
        HostOS.Windows => "File Explorer", HostOS.Mac => "Finder", _ => "Files",
    };
    public static string ThisComputer => CurrentOS switch
    {
        HostOS.Windows => "this PC", HostOS.Mac => "this Mac", _ => "this computer",
    };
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

    public ProcessStartInfo ClassicHelper(string workspace) => OS switch
    {
        HostOS.Windows => new ProcessStartInfo("cmd.exe", "/d /k atf.cmd") { WorkingDirectory = workspace, UseShellExecute = true },
        HostOS.Mac => Command("open", workspace, "-a", "Terminal", Path.Combine(workspace, "atf")),
        _ => LinuxTerminal(workspace, Path.Combine(workspace, "atf"), FindOnPath),
    };

    public ProcessStartInfo OpenPath(string path) => OS switch
    {
        HostOS.Windows => new ProcessStartInfo(path) { UseShellExecute = true },
        HostOS.Mac => Command("open", "", path),
        _ => Command("xdg-open", "", path),
    };

    // Linux has no portable "select this file" call, so the folder holding it opens (a folder opens its parent).
    public ProcessStartInfo RevealPath(string path) => OS switch
    {
        HostOS.Windows => new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""),
        HostOS.Mac => Command("open", "", "-R", path),
        _ => Command("xdg-open", "", Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } parent ? parent : path),
    };

    /// <summary>
    /// A terminal window running <paramref name="script"/> in <paramref name="workspace"/>: the first terminal found on
    /// PATH, in the order below. Each one takes the command differently.
    /// </summary>
    public static ProcessStartInfo LinuxTerminal(string workspace, string script, Func<string, bool> exists)
    {
        (string Name, string[] Args)[] terminals =
        [
            ("x-terminal-emulator", ["-e", script]),
            ("gnome-terminal", [$"--working-directory={workspace}", "--", script]),
            ("kgx", [$"--working-directory={workspace}", "-e", script]),
            ("ptyxis", [$"--working-directory={workspace}", "--", script]),
            ("konsole", ["--workdir", workspace, "-e", script]),
            ("xfce4-terminal", [$"--working-directory={workspace}", "-x", script]),
            ("mate-terminal", [$"--working-directory={workspace}", "-x", script]),
            ("tilix", [$"--working-directory={workspace}", "-e", script]),
            ("alacritty", ["--working-directory", workspace, "-e", script]),
            ("kitty", ["--directory", workspace, script]),
            ("wezterm", ["start", "--cwd", workspace, "--", script]),
            ("foot", [$"--working-directory={workspace}", script]),
            ("xterm", ["-e", script]),
        ];
        foreach (var (name, args) in terminals)
            if (exists(name)) return Command(name, workspace, args);
        return Command("xterm", workspace, "-e", script);
    }

    public static bool FindOnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(folder => File.Exists(Path.Combine(folder, name)));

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
