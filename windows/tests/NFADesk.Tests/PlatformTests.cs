using System.Diagnostics;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Tests;

public sealed class PlatformTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PathsAndCommandsMatchPlatformContract(bool windows)
    {
        using var root = new TestDirectory();
        var home = root.Join("Home");
        var appData = root.Join("Roaming");
        var local = root.Join("Local");
        var workspace = root.Join("helper with spaces");
        var path = root.Join("test file.pdf");
        var platform = new Platform(windows, appData, local, home);
        Assert.Equal(Path.Combine(workspace, ".venv", windows ? "Scripts" : "bin", windows ? "python.exe" : "python"),
            platform.Python(workspace));
        Assert.Equal(windows ? Path.Combine(appData, "NFA Desk", "settings.json")
            : Path.Combine(home, "Library", "Application Support", "NFA Desk Windows", "settings.json"), platform.SettingsPath);
        Assert.Equal(windows ? Path.Combine(local, "NFA Desk", "Logs")
            : Path.Combine(home, "Library", "Application Support", "NFA Desk", "Runs", "Windows"), platform.RunLogs);
        Assert.Equal(Path.Combine(platform.RunLogs, "crash.log"), platform.CrashLogPath);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Resources", "engine.py"), Platform.Resource("engine"));
        var installer = platform.Install(workspace);
        Assert.Equal(workspace, installer.WorkingDirectory);
        Assert.Equal(windows ? "cmd.exe" : "/bin/bash", installer.FileName);
        Assert.Equal(windows ? "install.cmd" : "install.sh", installer.ArgumentList[^1]);
        var classic = platform.ClassicHelper(workspace);
        Assert.Equal(windows ? "cmd.exe" : "open", classic.FileName);
        Assert.Equal(windows ? "/d /k atf.cmd" : Path.Combine(workspace, "atf"),
            windows ? classic.Arguments : classic.ArgumentList[^1]);
        Assert.Equal(windows, platform.OpenPath(path).UseShellExecute);
        var reveal = platform.RevealPath(path);
        Assert.Equal(windows ? $"/select,\"{path}\"" : path, windows ? reveal.Arguments : reveal.ArgumentList[^1]);
    }

    [Fact]
    public void LinuxUsesXdgFoldersAndDesktopCommands()
    {
        using var root = new TestDirectory();
        var config = root.Join("config");
        var data = root.Join("share");
        var workspace = root.Join("helper with spaces");
        var file = Path.Combine(root.Join("out"), "test file.pdf");
        var platform = new Platform(HostOS.Linux, config, data, root.Join("Home"));
        Assert.True(platform.IsLinux);
        Assert.False(platform.IsWindows);
        Assert.Equal(Path.Combine(config, "NFA Desk", "settings.json"), platform.SettingsPath);
        Assert.Equal(Path.Combine(data, "NFA Desk", "helper"), platform.ManagedHelperFolder);
        Assert.Equal(Path.Combine(data, "NFA Desk", "Logs"), platform.RunLogs);
        Assert.Equal(Path.Combine(workspace, ".venv", "bin", "python"), platform.Python(workspace));
        Assert.Equal("install.sh", platform.InstallerName);
        var installer = platform.Install(workspace);
        Assert.Equal("/bin/bash", installer.FileName);
        Assert.Equal(workspace, installer.WorkingDirectory);
        var open = platform.OpenPath(file);
        Assert.Equal("xdg-open", open.FileName);
        Assert.Equal(file, open.ArgumentList[^1]);
        var reveal = platform.RevealPath(file);
        Assert.Equal("xdg-open", reveal.FileName);
        Assert.Equal(root.Join("out"), reveal.ArgumentList[^1]);
        Assert.Equal(root.Path, platform.RevealPath(root.Join("out") + Path.DirectorySeparatorChar).ArgumentList[^1]);
    }

    [Theory]
    [InlineData("gnome-terminal", "--working-directory=/w", "--")]
    [InlineData("konsole", "--workdir", "/w")]
    [InlineData("xfce4-terminal", "--working-directory=/w", "-x")]
    [InlineData("xterm", "-e", null)]
    public void LinuxClassicHelperOpensTheFirstTerminalFound(string terminal, string first, string? second)
    {
        var info = Platform.LinuxTerminal("/w", "/w/atf", name => name == terminal);
        Assert.Equal(terminal, info.FileName);
        Assert.Equal("/w", info.WorkingDirectory);
        Assert.Equal(first, info.ArgumentList[0]);
        if (second is not null) Assert.Equal(second, info.ArgumentList[1]);
        Assert.Equal("/w/atf", info.ArgumentList[^1]);
    }

    [Fact]
    public void LinuxClassicHelperPrefersTheSystemDefaultTerminal()
    {
        var info = Platform.LinuxTerminal("/w", "/w/atf", _ => true);
        Assert.Equal("x-terminal-emulator", info.FileName);
        Assert.Equal("xterm", Platform.LinuxTerminal("/w", "/w/atf", _ => false).FileName);
    }

    private static string Helper(Platform platform, string path)
    {
        Directory.CreateDirectory(Path.Combine(path, "src"));
        foreach (var name in new[] { Path.Combine("src", "atf.py"), Path.Combine("src", "ui.py"), platform.InstallerName, "requirements.txt" })
            File.WriteAllText(Path.Combine(path, name), "");
        return path;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DiscoversOverrideSavedAncestorAndSibling(bool windows)
    {
        using var root = new TestDirectory();
        var platform = new Platform(windows, root.Join("Roaming"), root.Join("Local"), root.Join("Home"));
        var sibling = Helper(platform, root.Join("projects", "eforms-form1"));
        var saved = Helper(platform, root.Join("saved"));
        var over = Helper(platform, root.Join("override"));
        var executable = root.Join("projects", "desk", "windows", "src", "App", "bin", "Debug", "net10.0", "win-x64");
        Assert.Equal(over, WorkspaceDiscovery.Find(over, saved, executable, platform));
        Assert.Equal(saved, WorkspaceDiscovery.Find(root.Join("invalid"), saved, executable, platform));
        Assert.Equal(sibling, WorkspaceDiscovery.Find("", null, executable, platform));
        Assert.Equal(sibling, WorkspaceDiscovery.Find(null, null, Path.Combine(sibling, "build"), platform));
        Assert.Null(WorkspaceDiscovery.Find(null, null, root.Join("unrelated"), platform));
        File.Delete(Path.Combine(over, platform.InstallerName));
        Assert.False(WorkspaceDiscovery.IsWorkspace(over, platform));
    }

    [Fact]
    public async Task MainModelUsesAndPersistsTheSelectedWorkspace()
    {
        using var root = new TestDirectory();
        var platform = new Platform(true, root.Join("Roaming"), root.Join("Local"), root.Join("Home"));
        var saved = Helper(platform, root.Join("old"));
        var over = Helper(platform, root.Join("override"));
        var store = new AppSettingsStore(platform.SettingsPath);
        store.Write(new AppSettings(saved, true));
        var model = new MainViewModel(platform, over, root.Join("exe"));
        Assert.Equal(over, model.Workspace);
        Assert.True(model.ClassicTerminal);
        Assert.False(model.Ready);
        Assert.Equal(SetupStep.Install, model.SetupDraft.Step);
        Assert.Equal(saved, store.Read().Workspace);
        Assert.False(await model.UseWorkspaceAsync(root.Join("invalid")));
        Assert.Equal(over, model.Workspace);
        Assert.True(await model.UseWorkspaceAsync(saved));
        Assert.Equal(saved, store.Read().Workspace);
    }

    [Fact]
    public void StopFileSetsUniqueEnvironmentPathCreatesSignalOnlyOnRequestAndCleansUp()
    {
        using var stop = new StopFile();
        using var other = new StopFile();
        var info = new ProcessStartInfo();
        stop.Attach(info);
        Assert.Equal(stop.Path, info.Environment[StopFile.Variable]);
        Assert.NotEqual(stop.Path, other.Path);
        Assert.False(File.Exists(stop.Path));
        stop.Request();
        stop.Request();
        Assert.True(File.Exists(stop.Path));
        Assert.Equal(0, new FileInfo(stop.Path).Length);
        Assert.False(File.Exists(other.Path));
        Assert.Equal(TimeSpan.FromSeconds(30), StopFile.GracePeriod);
        stop.Dispose();
        Assert.False(File.Exists(stop.Path));
    }
}
