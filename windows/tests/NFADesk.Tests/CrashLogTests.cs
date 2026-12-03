using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using NFADesk.Core;

namespace NFADesk.Tests;

public sealed class CrashLogTests
{
    private const string PrivateRecord = "SERIAL-DEMO-PRIVATE";
    private const string PrivatePath = "test-user-record.pdf";

    [Fact]
    public void AppendsVersionedExceptionDetailsAndObservesUnobservedTasks()
    {
        using var directory = new TestDirectory();
        var path = directory.Join("Logs", "crash.log");
        var log = new CrashLog(path);
        var error = Assert.IsType<InvalidOperationException>(Record.Exception(ThrowRecordError));
        error.Data["record"] = PrivateRecord;

        log.OnUnhandledException(this, new UnhandledExceptionEventArgs(error, isTerminating: true));
        var taskException = new UnobservedTaskExceptionEventArgs(new AggregateException(error, new IOException(PrivatePath)));
        log.OnUnobservedTaskException(this, taskException);

        Assert.True(taskException.Observed);
        var lines = File.ReadAllLines(path);
        var entries = lines.Where(line => line.Contains("] NFA Desk ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Contains("[AppDomain]", entries[0]);
        Assert.Contains("[TaskScheduler]", entries[1]);
        var version = typeof(CrashLog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        Assert.All(entries, entry =>
        {
            Assert.True(DateTimeOffset.TryParseExact(entry.Split(' ')[0], "O", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var timestamp));
            Assert.Equal(TimeSpan.Zero, timestamp.Offset);
            Assert.EndsWith("NFA Desk " + version, entry);
        });
        var contents = string.Join("\n", lines);
        Assert.Contains(typeof(InvalidOperationException).FullName!, contents);
        Assert.Contains(typeof(AggregateException).FullName!, contents);
        Assert.Contains(typeof(IOException).FullName!, contents);
        Assert.Contains(nameof(ThrowRecordError), contents);
        Assert.DoesNotContain(PrivateRecord, contents);
        Assert.DoesNotContain(PrivatePath, contents);
    }

    [Fact]
    public Task LogsDispatcherExceptionAndKeepsProcessingJobs() => HeadlessTest.RunAsync(async () =>
    {
        using var directory = new TestDirectory();
        var path = directory.Join("Logs", "crash.log");
        var log = new CrashLog(path);
        var dispatcher = Dispatcher.UIThread;
        dispatcher.UnhandledException += log.OnDispatcherException;
        try
        {
            var nextJob = new TaskCompletionSource();
            dispatcher.Post(ThrowRecordError);
            dispatcher.Post(nextJob.SetResult);
            await nextJob.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var contents = File.ReadAllText(path);
            Assert.Contains("[UI dispatcher]", contents);
            Assert.Contains(nameof(ThrowRecordError), contents);
            Assert.DoesNotContain(PrivateRecord, contents);
        }
        finally { dispatcher.UnhandledException -= log.OnDispatcherException; }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public void UnwritableLogDoesNotPreventTaskObservation()
    {
        using var directory = new TestDirectory();
        var fileInsteadOfDirectory = directory.Join("file");
        File.WriteAllText(fileInsteadOfDirectory, "");
        var log = new CrashLog(Path.Combine(fileInsteadOfDirectory, "crash.log"));
        var args = new UnobservedTaskExceptionEventArgs(new AggregateException(new Exception()));
        log.OnUnobservedTaskException(this, args);
        Assert.True(args.Observed);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowRecordError() =>
        throw new InvalidOperationException(PrivateRecord, new FileNotFoundException("Document is missing.", PrivatePath));
}
