namespace NFADesk.Core;

public static class WorkspaceDiscovery
{
    public static bool IsWorkspace(string? path, Platform platform) =>
        !string.IsNullOrWhiteSpace(path) &&
        File.Exists(Path.Combine(path, "src", "ui.py")) &&
        File.Exists(Path.Combine(path, "src", "atf.py")) &&
        File.Exists(Path.Combine(path, platform.InstallerName)) &&
        File.Exists(Path.Combine(path, "requirements.txt"));

    public static string? Find(string? environmentOverride, string? saved, string executableDirectory, Platform platform)
    {
        foreach (var candidate in new[] { environmentOverride, saved })
            if (IsWorkspace(candidate, platform)) return Path.GetFullPath(candidate!);

        return Nearby(executableDirectory, platform).FirstOrDefault();
    }

    internal static IEnumerable<string> Nearby(string executableDirectory, Platform platform)
    {
        // The build output adds several directory levels below the checkout.
        for (var directory = new DirectoryInfo(executableDirectory); directory is not null; directory = directory.Parent)
        {
            if (IsWorkspace(directory.FullName, platform)) yield return directory.FullName;
            var sibling = Path.Combine(directory.FullName, "eforms-form1");
            if (IsWorkspace(sibling, platform)) yield return sibling;
        }
    }
}

/// <param name="HelperFolder">A folder chosen with "Use another helper folder…" while a bundled helper exists.</param>
public sealed record AppSettings(string? Workspace = null, bool ClassicTerminal = false, string? HelperFolder = null);

public sealed class AppSettingsStore(string path)
{
    public AppSettings Read() => File.Exists(path)
        ? System.Text.Json.JsonSerializer.Deserialize<AppSettings>(File.ReadAllBytes(path), Engine.Json) ?? new()
        : new();

    public void Write(AppSettings settings) => PrivateJsonFile.Write(path, settings);
}

internal static class PrivateJsonFile
{
    public static void Write<T>(string path, T value)
    {
        Platform.CreatePrivateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = Platform.CreatePrivateFile(temporary))
                System.Text.Json.JsonSerializer.Serialize(output, value, Engine.Json);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
