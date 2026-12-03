using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using Avalonia.Threading;

namespace NFADesk.Core;

internal sealed class CrashLog(string path)
{
    private static readonly object Sync = new();
    private static readonly Assembly AppAssembly = typeof(CrashLog).Assembly;
    private static readonly string AppVersion = AppAssembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? AppAssembly.GetName().Version?.ToString()
        ?? "unknown";
    internal const string Notice = "An unexpected error occurred. See Debug → Open crash log.";

    internal void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        if (args.ExceptionObject is Exception error) Write("AppDomain", error);
    }

    internal void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        args.SetObserved();
        Write("TaskScheduler", args.Exception);
    }

    internal void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs args)
    {
        args.Handled = true;
        Write("UI dispatcher", args.Exception);
    }

    private void Write(string source, Exception error)
    {
        try
        {
            var entry = new StringBuilder()
                .Append(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))
                .Append(" [").Append(source).Append("] NFA Desk ").AppendLine(AppVersion);
            AppendException(entry, error);
            lock (Sync)
            {
                Platform.CreatePrivateDirectory(Path.GetDirectoryName(path)!);
                var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.Read };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using var stream = new FileStream(path, options);
                using var writer = new StreamWriter(stream);
                writer.WriteLine(entry);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void AppendException(StringBuilder entry, Exception error)
    {
        // Exception.ToString() can include helper output, record values or file names in free-form text.
        // Write the diagnostic structure directly so custom exception formatting cannot expose those values.
        entry.Append(error.GetType().FullName).Append(" (0x")
            .Append(error.HResult.ToString("X8", CultureInfo.InvariantCulture)).AppendLine(")");
        if (error is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                entry.Append(" ---> ");
                AppendException(entry, inner);
            }
        }
        else if (error.InnerException is { } inner)
        {
            entry.Append(" ---> ");
            AppendException(entry, inner);
        }
        entry.Append(new StackTrace(error, fNeedFileInfo: true).ToString());
    }
}
