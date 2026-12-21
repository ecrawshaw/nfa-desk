using System.Text.Json;
using NFADesk.Core;
using NFADesk.ViewModels;

namespace NFADesk.Tests;

public sealed class ManagedHelperTests
{
    private const string BundleInfo = ".nfa-desk-bundle";
    private const string Manifest = ".nfa-desk-manifest";
    private const string Pending = ".nfa-desk-manifest-pending";

    [Fact]
    public void UpdateReplacesOnlyManagedCodeAndKeepsExecutables()
    {
        using var fixture = new Fixture();
        fixture.Version("one");
        Put(fixture.Bundle, "src/ui.py", "old");
        Put(fixture.Bundle, "src/stale.py", "remove");
        Put(fixture.Bundle, "atf", "old");
        fixture.Install();
        string[] protectedPaths = ["data/trust.yaml", "forms/form.pdf", "out/result", "files/document", ".venv/bin/python",
            ".uv/bin/uv", ".browser-profile/profile", "src/local.py"];
        foreach (var path in protectedPaths) Put(fixture.Managed, path, path);
        Put(fixture.Managed, "src/ui.py", "locally edited");
        Put(fixture.Bundle, "src/ui.py", "new");
        var command = Put(fixture.Bundle, "atf", "new");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(command, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        File.Delete(Path.Combine(fixture.Bundle, "src/stale.py"));
        fixture.Version("two");
        fixture.Install();

        Assert.Equal("new", Read(fixture.Managed, "src/ui.py"));
        Assert.False(Exists(fixture.Managed, "src/stale.py"));
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(Path.Combine(fixture.Managed, "atf")).HasFlag(UnixFileMode.UserExecute));
        Assert.Equal(["atf", "src/ui.py"], fixture.ReadManifest());
        Assert.Equal(Read(fixture.Bundle, BundleInfo), Read(fixture.Managed, BundleInfo));
        Assert.True(Exists(fixture.Managed, ".nfa-desk-managed"));
        foreach (var path in protectedPaths) Assert.Equal(path, Read(fixture.Managed, path));
    }

    [Fact]
    public void UnchangedBundleDoesNoWorkButMissingFileRepairsIt()
    {
        using var fixture = new Fixture();
        fixture.Version("one");
        Put(fixture.Bundle, "src/ui.py", "code");
        Put(fixture.Bundle, "install.cmd", "installer");
        fixture.Install();
        var time = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var manifest = Path.Combine(fixture.Managed, Manifest);
        File.SetLastWriteTimeUtc(manifest, time);
        Put(fixture.Managed, "src/ui.py", "edited");
        fixture.Install();
        Assert.Equal(time, File.GetLastWriteTimeUtc(manifest));
        Assert.Equal("edited", Read(fixture.Managed, "src/ui.py"));

        File.Delete(Path.Combine(fixture.Managed, "install.cmd"));
        fixture.Install();
        Assert.Equal("installer", Read(fixture.Managed, "install.cmd"));
        Assert.Equal("code", Read(fixture.Managed, "src/ui.py"));
    }

    [Fact]
    public void InterruptedSyncRestartsWithNewerBundleEvenIfOldManifestWasNotCommitted()
    {
        using var fixture = new Fixture();
        fixture.Version("one");
        Put(fixture.Bundle, "src/ui.py", "one");
        fixture.Install();
        // The interrupted update installed code and metadata but had yet to commit its manifest.
        Put(fixture.Managed, "src/ui.py", "two");
        Put(fixture.Managed, "src/partial.py", "partial update");
        Put(fixture.Managed, "src/local.py", "local");
        Put(fixture.Managed, Pending, "[\"src/ui.py\",\"src/partial.py\"]");
        fixture.Version("three");
        Put(fixture.Managed, BundleInfo, Read(fixture.Bundle, BundleInfo));
        Put(fixture.Bundle, "src/ui.py", "three");
        fixture.Install();
        Assert.Equal(["src/ui.py"], fixture.ReadManifest());
        Assert.Equal("three", Read(fixture.Managed, "src/ui.py"));
        Assert.Equal("local", Read(fixture.Managed, "src/local.py"));
        Assert.False(Exists(fixture.Managed, "src/partial.py"));
        Assert.False(Exists(fixture.Managed, Pending));
    }

    [Fact]
    public void SwitchesBetweenOwnedFilesAndDirectories()
    {
        using var fixture = new Fixture();
        fixture.Version("one");
        Put(fixture.Bundle, "src/a", "one");
        Put(fixture.Bundle, "src/b/nested/code", "one");
        fixture.Install();
        Directory.Delete(Path.Combine(fixture.Bundle, "src"), recursive: true);
        Put(fixture.Bundle, "src/a/code", "two");
        Put(fixture.Bundle, "src/b", "two");
        fixture.Version("two");
        fixture.Install();
        Assert.Equal("two", Read(fixture.Managed, "src/a/code"));
        Assert.Equal("two", Read(fixture.Managed, "src/b"));
    }

    [Fact]
    public void RefusesEscapingAndProtectedManifestPathsAndUnownedFiles()
    {
        using var fixture = new Fixture();
        fixture.Version("one");
        Put(fixture.Bundle, "src/ui.py", "bundle");
        Put(fixture.Root, "outside.txt", "outside");
        Put(fixture.Managed, "data/trust.yaml", "records");
        foreach (var path in new[] { "../../outside.txt", "/outside.txt", "src/../outside.txt", "C:\\outside.txt", "DATA/trust.yaml", "NUL.txt" })
        {
            Put(fixture.Managed, Manifest, JsonSerializer.Serialize(new[] { path }));
            Assert.Throws<IOException>(() => fixture.Helper.Prepare(() => []));
            Assert.False(Exists(fixture.Managed, Pending));
        }
        Put(fixture.Managed, Manifest, "[]");
        Put(fixture.Managed, "src/ui.py", "local");
        Assert.Throws<IOException>(() => fixture.Helper.Prepare(() => []));
        Assert.Equal("local", Read(fixture.Managed, "src/ui.py"));
        Assert.Equal("outside", Read(fixture.Root, "outside.txt"));
        Assert.Equal("records", Read(fixture.Managed, "data/trust.yaml"));
    }

    [Fact]
    public void RefusesSymlinkInManagedPathBeforeCopying()
    {
        using var fixture = new Fixture();
        fixture.Version("one");
        Put(fixture.Bundle, "src/ui.py", "bundle");
        Put(fixture.Root, "outside/ui.py", "outside");
        Directory.CreateDirectory(fixture.Managed);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(fixture.Managed, "src"), Path.Combine(fixture.Root, "outside"));
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xFFFF) == 1314)
        {
            Assert.Skip("This Windows session cannot create symbolic links.");
        }
        Assert.Throws<IOException>(() => fixture.Helper.Prepare(() => []));
        Assert.False(Exists(fixture.Managed, Pending));
        Assert.Equal("outside", Read(fixture.Root, "outside/ui.py"));
    }

    [Fact]
    public void MigrationCopiesOnlyRecordsSkipsExistingAndRunsOnce()
    {
        using var fixture = new Fixture();
        fixture.Version("one");
        Put(fixture.Bundle, "src/ui.py", "code");
        var old = Path.Combine(fixture.Root, "Old");
        string[] paths = ["data/trust.yaml", "data/inventory", "forms/one.pdf", "out/log", ".browser-profile/preferences"];
        string[] skipped = [".venv/bin/python", ".uv/bin/uv", "files/another.pdf", "src/ui.py"];
        foreach (var path in paths.Concat(skipped)) Put(old, path, path);
        Put(fixture.Managed, "forms/one.pdf", "existing");
        Assert.Equal(old, fixture.Helper.Prepare(() => [old]));
        foreach (var path in paths) Assert.Equal(path == "forms/one.pdf" ? "existing" : path, Read(fixture.Managed, path));
        foreach (var path in skipped[..^1]) Assert.False(Exists(fixture.Managed, path));
        Assert.Equal("code", Read(fixture.Managed, "src/ui.py"));
        foreach (var path in paths.Concat(skipped)) Assert.Equal(path, Read(old, path));
        File.Delete(Path.Combine(fixture.Managed, "data/trust.yaml"));
        Assert.Null(fixture.Helper.Prepare(() => throw new InvalidOperationException("Migration must not look for another source")));
        Assert.False(Exists(fixture.Managed, "data/trust.yaml"));
    }

    [Fact]
    public void MigrationResumesAfterTrustWasCopied()
    {
        using var fixture = new Fixture();
        fixture.Version("one");
        var old = Path.Combine(fixture.Root, "Old");
        Put(old, "data/trust.yaml", "original");
        Put(old, "out/log", "remaining");
        Put(fixture.Managed, "data/trust.yaml", "first copy");
        Put(fixture.Managed, ".nfa-desk-migration-pending", JsonSerializer.Serialize(old));
        Assert.Equal(old, fixture.Helper.Prepare(() => []));
        Assert.Equal("first copy", Read(fixture.Managed, "data/trust.yaml"));
        Assert.Equal("remaining", Read(fixture.Managed, "out/log"));
        Assert.Null(fixture.Helper.Prepare(() => [old]));
    }

    [Fact]
    public void StartupKeepsDevDiscoveryAndUsesManagedHelperWhenBundled()
    {
        using var root = new TestDirectory();
        var platform = new Platform(true, root.Join("Roaming"), root.Join("Local"), root.Join("Home"));
        var directory = root.Join("App");
        var sibling = root.Join("App", "eforms-form1");
        var selected = root.Join("Selected");
        var environment = root.Join("Override");
        foreach (var workspace in new[] { sibling, selected, environment })
            foreach (var path in new[] { "src/ui.py", "src/atf.py", "install.cmd", "requirements.txt" }) Put(workspace, path, "");
        var settings = new AppSettingsStore(platform.SettingsPath);
        Put(root.Join("App", "helper"), "src/ui.py", "local helper");
        settings.Write(new AppSettings(selected));
        Assert.Equal(environment, new MainViewModel(platform, environment, directory).Workspace);
        Assert.Equal(selected, new MainViewModel(platform, "", directory).Workspace);
        settings.Write(new AppSettings());
        Assert.Equal(sibling, new MainViewModel(platform, "", directory).Workspace);
        Assert.False(Directory.Exists(platform.ManagedHelperFolder));

        Put(sibling, "data/trust.yaml", "sibling records");
        Put(environment, "data/trust.yaml", "environment records");
        Put(root.Join("App", "helper"), BundleInfo, "{\"helperCommit\":\"commit\",\"appVersion\":\"one\"}");
        Put(root.Join("App", "helper"), "src/ui.py", "bundle");
        var packaged = new MainViewModel(platform, environment, directory);
        Assert.Equal(platform.ManagedHelperFolder, packaged.Workspace);
        Assert.StartsWith($"Your records were copied from {sibling}. From now on NFA Desk uses its own copy", packaged.MigrationNotice);
        Assert.Equal("sibling records", Read(platform.ManagedHelperFolder, "data/trust.yaml"));
        Assert.Null(new MainViewModel(platform, environment, directory).MigrationNotice);
    }

    [Fact]
    public async Task ChosenHelperFolderIsKeptAcrossLaunchesUntilBuiltInIsChosen()
    {
        using var root = new TestDirectory();
        var platform = new Platform(true, root.Join("Roaming"), root.Join("Local"), root.Join("Home"));
        var directory = root.Join("App");
        var own = root.Join("Own");
        foreach (var path in new[] { "src/ui.py", "src/atf.py", "install.cmd", "requirements.txt" }) Put(own, path, "");
        Put(root.Join("App", "helper"), BundleInfo, "{\"helperCommit\":\"commit\",\"appVersion\":\"one\"}");
        Put(root.Join("App", "helper"), "src/ui.py", "bundle");

        var first = new MainViewModel(platform, "", directory);
        Assert.Equal(platform.ManagedHelperFolder, first.Workspace);
        Assert.False(first.UsingOtherHelper);
        Assert.True(await first.UseWorkspaceAsync(own));
        Assert.True(first.UsingOtherHelper);

        var second = new MainViewModel(platform, "", directory);
        Assert.Equal(own, second.Workspace);
        Assert.True(second.UsingOtherHelper);
        await second.UseBuiltInHelperCommand.ExecuteAsync(null);
        Assert.Equal(platform.ManagedHelperFolder, second.Workspace);

        Assert.Equal(platform.ManagedHelperFolder, new MainViewModel(platform, "", directory).Workspace);
        Directory.Delete(own, recursive: true);
        new AppSettingsStore(platform.SettingsPath).Write(new AppSettings(HelperFolder: own));
        Assert.Equal(platform.ManagedHelperFolder, new MainViewModel(platform, "", directory).Workspace);
    }

    private static string Put(string folder, string path, string text)
    {
        var file = Path.Combine(folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private static string Read(string folder, string path) => File.ReadAllText(Path.Combine(folder, path));
    private static bool Exists(string folder, string path) => File.Exists(Path.Combine(folder, path));

    private sealed class Fixture : IDisposable
    {
        private readonly TestDirectory root = new();
        public string Root => root.Path;
        public string Bundle => root.Join("App", "helper");
        public string Managed => root.Join("User", "helper");
        public ManagedHelper Helper => new(Bundle, Managed);
        public void Install() => Assert.Null(Helper.Prepare(() => []));
        public void Version(string version) => Put(Bundle, BundleInfo, JsonSerializer.Serialize(new { helperCommit = "commit", appVersion = version }));
        public string[] ReadManifest() => JsonSerializer.Deserialize<string[]>(Read(Managed, Manifest))!;
        public void Dispose() => root.Dispose();
    }
}
