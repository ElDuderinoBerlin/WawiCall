using System.Text.Json;
using WawiCallPro.App.Hosting;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Diagnostics;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.App.Tests;

[TestClass]
public sealed class AppExceptionBoundaryTests
{
    [TestMethod]
    public void EarlyFatalIsCapturedOnceAndForwardedWhenHostBecomesAvailable()
    {
        using var profile = new TemporaryLogProfile();
        var reports = new ProbeReporter(); using var boundary = new AppExceptionBoundary(reports);
        var first = new InvalidOperationException("private-early-error");
        boundary.Report(first, CrashOrigin.Startup);
        boundary.Report(new Exception(), CrashOrigin.Process);
        var state = new RuntimeFailureState();
        using var logs = new SafeFileLoggerProvider(profile.Paths, state);
        boundary.Attach(state, logs.CreateLogger("WawiCallPro.App"));
        boundary.Report(new IOException(), CrashOrigin.Host);
        Assert.AreSame(first, state.Failure);
        Assert.AreEqual(1, reports.Count);
        Assert.HasCount(3, profile.ReadLines());
    }

    [TestMethod]
    public void CancellationOnlyIsIgnoredButMixedAggregateStillFails()
    {
        var reports = new ProbeReporter(); using var boundary = new AppExceptionBoundary(reports);
        boundary.Report(new AggregateException(new TaskCanceledException(), new OperationCanceledException()), CrashOrigin.BackgroundTask);
        Assert.IsNull(boundary.Failure);
        boundary.Report(new AggregateException(new OperationCanceledException(), new IOException()), CrashOrigin.BackgroundTask);
        Assert.IsNotNull(boundary.Failure);
        Assert.AreEqual(1, reports.Count);
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task RunningMessageLoopLogsBothUiFailuresAndProcessesTheNextAction()
    {
        var profile = new TemporaryLogProfile();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException, threadScope: true);
                var reports = new ProbeReporter();
                var state = new RuntimeFailureState();
                using var logs = new SafeFileLoggerProvider(profile.Paths, state);
                using var boundary = new AppExceptionBoundary(reports);
                boundary.Install();
                boundary.Attach(state, logs.CreateLogger("WawiCallPro.App"));
                boundary.AllowUiRecovery();

                using var control = new Control();
                _ = control.Handle;
                using var timeout = new System.Windows.Forms.Timer { Interval = 5000 };
                timeout.Tick += (_, _) => Application.ExitThread();
                var nextActionRan = false;
                control.BeginInvoke(() => throw new InvalidOperationException("private-first-error"));
                control.BeginInvoke(() => throw new IOException("private-second-error"));
                control.BeginInvoke(() => { nextActionRan = true; Application.ExitThread(); });
                timeout.Start();
                Application.Run();

                Assert.IsTrue(nextActionRan);
                Assert.IsNull(state.Failure);
                Assert.IsNull(boundary.Failure);
                Assert.AreEqual(0, reports.Count);
                var lines = profile.ReadLines();
                Assert.HasCount(2, lines);
                using var first = JsonDocument.Parse(lines[0]);
                using var second = JsonDocument.Parse(lines[1]);
                Assert.AreEqual("UiFailed", first.RootElement.GetProperty("Event").GetString());
                Assert.AreEqual("UiFailed", second.RootElement.GetProperty("Event").GetString());
                Assert.AreEqual(nameof(InvalidOperationException), first.RootElement.GetProperty("ExceptionType").GetString());
                Assert.AreEqual(nameof(IOException), second.RootElement.GetProperty("ExceptionType").GetString());
                Assert.DoesNotContain("private-first-error", lines[0]);
                Assert.DoesNotContain("private-second-error", lines[1]);
                done.SetResult();
            }
            catch (Exception exception) { done.TrySetException(exception); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try { await done.Task.WaitAsync(TimeSpan.FromSeconds(15)); }
        finally { if (thread.Join(TimeSpan.FromSeconds(2))) profile.Dispose(); }
    }

    private sealed class ProbeReporter : ICrashReporter
    {
        public int Count { get; private set; }
        public CrashReceipt Capture(Exception exception, CrashOrigin origin) { Count++; return new(Guid.NewGuid(), true); }
    }

    private sealed class TemporaryLogProfile : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("wcp-ui-errors-");
        internal TemporaryLogProfile() => Paths = new(new ConfigurationLocation(_root.FullName));
        internal ApplicationPaths Paths { get; }
        internal string[] ReadLines() => Directory.GetFiles(Path.Combine(_root.FullName, "logs")).SelectMany(File.ReadAllLines).ToArray();
        public void Dispose() => _root.Delete(recursive: true);
    }
}
