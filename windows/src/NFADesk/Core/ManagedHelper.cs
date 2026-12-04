using System.Text.Json;

namespace NFADesk.Core;

internal sealed class ManagedHelper(string bundle, string folder)
{
    private const string BundleInfo = ".nfa-desk-bundle";
    private const string Manifest = ".nfa-desk-manifest";
    private const string Pending = ".nfa-desk-manifest-pending";
    private const string Marker = ".nfa-desk-managed";
    private const string Migration = ".nfa-desk-migration";
    private const string MigrationPending = ".nfa-desk-migration-pending";
    private static readonly string[] Records = ["data", "forms", "out", ".browser-profile"];
    private static readonly HashSet<string> Protected = new([.. Records, "files", ".venv", ".uv"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> DeviceNames = new([
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        .. "123456789¹²³".SelectMany(number => new[] { $"COM{number}", $"LPT{number}" })
    ], StringComparer.OrdinalIgnoreCase);

    public bool IsBundled => Kind(bundle) switch
    {
        null => false,
        Entry.Directory => Kind(Path.Combine(bundle, BundleInfo)) is not null,
        _ => true
    };

    // The lock covers both transactions, including their recovery on the next launch.
    public string? Prepare(Func<IEnumerable<string>> olderWorkspaces)
    {
        if (Kind(bundle) != Entry.Directory) throw UnsafePath(bundle);
        var parent = Path.GetDirectoryName(folder)!;
        Platform.CreatePrivateDirectory(parent);
        var lockPath = Path.Combine(parent, ".nfa-desk-helper.lock");
        if (Kind(lockPath) is { } lockKind && lockKind != Entry.File) throw UnsafePath(lockPath);
        using var fileLock = File.Open(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        switch (Kind(folder))
        {
            case null: Platform.CreatePrivateDirectory(folder); break;
            case Entry.Directory: break;
            default: throw UnsafePath(folder);
        }
        using var writer = new Writer(parent);
        Synchronize(writer);
        return Migrate(writer, olderWorkspaces);
    }

    private void Synchronize(Writer writer)
    {
        var infoPath = Path.Combine(bundle, BundleInfo);
        var info = ReadFile(infoPath) ?? throw UnsafePath(infoPath);
        var files = List(bundle, "").Order(StringComparer.Ordinal).ToArray();
        var manifest = Path.Combine(folder, Manifest);
        var pending = Path.Combine(folder, Pending);
        var infoCopy = Path.Combine(folder, BundleInfo);
        var marker = Path.Combine(folder, Marker);
        var previous = ReadManifest(manifest);
        var journal = ReadManifest(pending);
        var owned = (previous ?? []).Union(journal ?? []).ToHashSet();
        var current = files.ToHashSet();
        ValidateAliases(owned.Union(current));

        var existing = new HashSet<string>();
        var removeFirst = new HashSet<string>();
        var directoriesToRemove = new List<string>();
        foreach (var path in owned.Union(current))
        {
            var (target, blocker) = Inspect(path, owned);
            if (blocker is not null)
            {
                if (current.Contains(path)) removeFirst.Add(blocker);
                continue;
            }
            switch (Kind(target))
            {
                case Entry.File when owned.Contains(path): existing.Add(path); break;
                case Entry.Directory when current.Contains(path):
                    PlanDirectoryRemoval(path, owned.Except(current).ToHashSet(), removeFirst, directoriesToRemove);
                    break;
                case Entry.Directory or null: break;
                default: throw UnsafePath(target);
            }
        }
        var installedInfo = ReadFile(infoCopy);
        var installedMarker = ReadFile(marker);
        if (journal is null && previous?.SetEquals(current) == true && installedInfo is not null &&
            installedInfo.AsSpan().SequenceEqual(info) && installedMarker is not null && existing.SetEquals(current)) return;

        // Record ownership before creating files. A retry with a newer bundle can still remove partial additions.
        writer.Write(JsonSerializer.SerializeToUtf8Bytes(owned.Union(current).Order(StringComparer.Ordinal)), pending);
        foreach (var path in removeFirst) File.Delete(Path.Combine(folder, path));
        foreach (var directory in directoriesToRemove) Directory.Delete(directory);
        foreach (var path in files)
            writer.Copy(Path.Combine(bundle, path), Path.Combine(folder, path), overwrite: owned.Contains(path));
        foreach (var path in existing.Except(current).Except(removeFirst)) File.Delete(Path.Combine(folder, path));
        writer.Write([], marker);
        writer.Write(info, infoCopy);
        writer.Write(JsonSerializer.SerializeToUtf8Bytes(files), manifest);
        File.Delete(pending);
    }

    private (string Target, string? Blocker) Inspect(string path, HashSet<string> owned)
    {
        var parts = Components(path);
        var target = folder;
        for (var index = 0; index < parts.Length - 1; index++)
        {
            target = Path.Combine(target, parts[index]);
            if (Kind(target) is not { } kind || kind == Entry.Directory) continue;
            var blocker = string.Join('/', parts[..(index + 1)]);
            if (kind != Entry.File || !owned.Contains(blocker)) throw UnsafePath(target);
            return (target, blocker);
        }
        return (Path.Combine(target, parts[^1]), null);
    }

    private void PlanDirectoryRemoval(string path, HashSet<string> stale, HashSet<string> files, List<string> directories)
    {
        var directory = Path.Combine(folder, path);
        var prefix = path + "/";
        if (!stale.Any(item => item.StartsWith(prefix, StringComparison.Ordinal))) throw UnsafePath(directory);
        foreach (var item in Directory.EnumerateFileSystemEntries(directory))
        {
            var child = prefix + Path.GetFileName(item);
            switch (Kind(item))
            {
                case Entry.File when stale.Contains(child): files.Add(child); break;
                case Entry.Directory: PlanDirectoryRemoval(child, stale, files, directories); break;
                default: throw UnsafePath(item);
            }
        }
        directories.Add(directory);
    }

    private string? Migrate(Writer writer, Func<IEnumerable<string>> olderWorkspaces)
    {
        var done = Path.Combine(folder, Migration);
        var pending = Path.Combine(folder, MigrationPending);
        if (ReadFile(done) is not null) return null;
        var data = Path.Combine(folder, "data");
        var dataKind = Kind(data);
        var interrupted = ReadFile(pending);
        string old;
        if (interrupted is not null)
        {
            old = JsonSerializer.Deserialize<string>(interrupted) ?? throw UnsafePath(pending);
            if (!Path.IsPathFullyQualified(old)) throw UnsafePath(old);
        }
        else
        {
            if (dataKind == Entry.Directory && Kind(Path.Combine(data, "trust.yaml")) is not null) return null;
            if (olderWorkspaces().FirstOrDefault(HasRecords) is not { } candidate) return null;
            old = Path.GetFullPath(candidate);
        }
        if (dataKind is not (null or Entry.Directory)) throw UnsafePath(data);
        if (!HasRecords(old)) throw UnsafePath(old);
        if (interrupted is null) writer.Write(JsonSerializer.SerializeToUtf8Bytes(old), pending);
        foreach (var name in Records) CopyRecords(Path.Combine(old, name), Path.Combine(folder, name), writer);
        writer.Write([], done);
        File.Delete(pending);
        return old;
    }

    private bool HasRecords(string path)
    {
        if (Kind(path) != Entry.Directory) return false;
        var source = CanonicalDirectory(path);
        var destination = CanonicalDirectory(folder);
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase) ||
            destination.StartsWith(Path.EndsInDirectorySeparator(source) ? source : source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            source.StartsWith(destination + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
        var data = Path.Combine(path, "data");
        return Kind(data) == Entry.Directory && Kind(Path.Combine(data, "trust.yaml")) == Entry.File;
    }

    private static string CanonicalDirectory(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var parent = Path.GetDirectoryName(full);
        if (parent is null) return full;
        var resolved = Path.Combine(CanonicalDirectory(parent), Path.GetFileName(full));
        return new DirectoryInfo(resolved).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? resolved;
    }

    private static void CopyRecords(string source, string destination, Writer writer)
    {
        switch (Kind(source))
        {
            case Entry.Directory:
                if (Kind(destination) is { } existing && existing != Entry.Directory) return;
                Platform.CreatePrivateDirectory(destination);
                foreach (var path in Directory.EnumerateFileSystemEntries(source))
                    CopyRecords(path, Path.Combine(destination, Path.GetFileName(path)), writer);
                break;
            case Entry.File when Kind(destination) is null:
                writer.Copy(source, destination, overwrite: false);
                break;
        }
    }

    private static IEnumerable<string> List(string directory, string prefix)
    {
        foreach (var item in Directory.EnumerateFileSystemEntries(directory))
        {
            var name = Path.GetFileName(item);
            if (prefix.Length == 0 && name == BundleInfo) continue;
            var path = prefix + name;
            Components(path);
            switch (Kind(item))
            {
                case Entry.File: yield return path; break;
                case Entry.Directory:
                    foreach (var child in List(item, path + "/")) yield return child;
                    break;
                default: throw UnsafePath(item);
            }
        }
    }

    private static HashSet<string>? ReadManifest(string path)
    {
        if (ReadFile(path) is not { } data) return null;
        var paths = JsonSerializer.Deserialize<string[]>(data) ?? throw UnsafePath(path);
        foreach (var relative in paths) Components(relative);
        return paths.ToHashSet();
    }

    private static byte[]? ReadFile(string path) => Kind(path) switch
    {
        null => null,
        Entry.File => File.ReadAllBytes(path),
        _ => throw UnsafePath(path)
    };

    private static string[] Components(string? path)
    {
        var parts = path?.Split('/');
        if (parts is null || Protected.Contains(parts[0]) || parts[0].StartsWith(".nfa-desk-", StringComparison.OrdinalIgnoreCase) ||
            parts.Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.Any(char.IsControl) ||
                part.IndexOfAny(['\\', ':', '<', '>', '"', '|', '?', '*']) >= 0 || DeviceNames.Contains(part.Split('.')[0].TrimEnd(' '))))
            throw UnsafePath(path ?? "");
        return parts;
    }

    private static void ValidateAliases(IEnumerable<string> paths)
    {
        var spellings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            var prefix = "";
            foreach (var part in Components(path))
            {
                prefix += "/" + part;
                var key = prefix.Normalize();
                if (spellings.TryGetValue(key, out var prior) && prior != prefix) throw UnsafePath(path);
                spellings[key] = prefix;
            }
        }
    }

    private enum Entry { File, Directory, Other }

    private static Entry? Kind(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0) return Entry.Other;
            return (attributes & FileAttributes.Directory) != 0 ? Entry.Directory : Entry.File;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static IOException UnsafePath(string path) => new($"Cannot use this helper path: {path}");

    private sealed class Writer(string parent) : IDisposable
    {
        private string? stage;

        public void Dispose()
        {
            if (stage is not null) Directory.Delete(stage, recursive: true);
        }

        public void Copy(string source, string destination, bool overwrite) =>
            Publish(destination, overwrite, temporary => File.Copy(source, temporary));

        public void Write(byte[] bytes, string destination) =>
            Publish(destination, overwrite: true, temporary => File.WriteAllBytes(temporary, bytes));

        private void Publish(string destination, bool overwrite, Action<string> make)
        {
            if (stage is null)
            {
                stage = Path.Combine(parent, $".nfa-desk-stage-{Guid.NewGuid():N}");
                Platform.CreatePrivateDirectory(stage);
            }
            var temporary = Path.Combine(stage, "file");
            try
            {
                make(temporary);
                Platform.CreatePrivateDirectory(Path.GetDirectoryName(destination)!);
                File.Move(temporary, destination, overwrite);
            }
            finally { File.Delete(temporary); }
        }
    }
}
