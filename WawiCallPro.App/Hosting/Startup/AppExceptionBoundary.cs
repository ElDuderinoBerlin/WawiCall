using WawiCallPro.Utilities.Diagnostics;
using WawiCallPro.Utilities.Operations;
using Microsoft.Extensions.Logging;
using WawiCallPro.Utilities.Licensing;

namespace WawiCallPro.App.Hosting;

/// <summary>Installed before UI/host construction; synchronous persistence also works during process termination.</summary>
internal sealed class AppExceptionBoundary(ICrashReporter reports) : IDisposable
{
    private readonly object _gate = new();
    private readonly Queue<(Exception Error, CrashOrigin Origin)> _earlyFailures = new();
    private RuntimeFailureState? _runtime;
    private bool _installed;
    private bool _uiReady;
    private ILogger? _logger;
    internal Exception? Failure { get; private set; }
    internal CrashReceipt? Receipt { get; private set; }

    internal void Install()
    {
        if (_installed) return;
        Application.ThreadException += OnUiFailure;
        TaskScheduler.UnobservedTaskException += OnTaskFailure;
        AppDomain.CurrentDomain.UnhandledException += OnProcessFailure;
        _installed = true;
    }

    internal void Attach(RuntimeFailureState runtime, ILogger logger)
    {
        lock (_gate)
        {
            _runtime = runtime;
            _logger = logger;
            while (_earlyFailures.TryDequeue(out var entry)) LogFailure(logger, entry.Error, entry.Origin);
            if (Failure is { } failure) runtime.Report(failure);
        }
    }

    internal void AllowUiRecovery()
    {
        lock (_gate) _uiReady = true;
    }

    internal void Report(Exception exception, CrashOrigin origin)
    {
        if (IsCancellationOnly(exception)) return;
        lock (_gate)
        {
            if (_logger is { } logger) LogFailure(logger, exception, origin);
            else if (_earlyFailures.Count < 32) _earlyFailures.Enqueue((exception, origin));
            if (origin == CrashOrigin.UiThread && _uiReady && !RequiresShutdown(exception)) return;
            if (Failure is not null) return;
            Failure = exception;
            if (exception is not LicenseAccessException) Receipt = reports.Capture(exception, origin);
            _runtime?.Report(exception);
        }
    }

    private static void LogFailure(ILogger logger, Exception exception, CrashOrigin origin)
    {
        try { OperationEvents.Write(logger, origin == CrashOrigin.UiThread ? OperationEvent.UiFailed : OperationEvent.BackgroundFailed, exception); }
        catch (Exception error)
        {
            // A logging provider can already be disposed during shutdown. Preserve the original failure.
            System.Diagnostics.Debug.WriteLine(error.GetType().Name);
        }
    }

    private static bool RequiresShutdown(Exception exception) => exception switch
    {
        LicenseAccessException or OutOfMemoryException or AccessViolationException or StackOverflowException
            or System.Runtime.InteropServices.SEHException => true,
        AggregateException aggregate => aggregate.InnerExceptions.Any(RequiresShutdown),
        { InnerException: { } inner } => RequiresShutdown(inner),
        _ => false
    };

    private void OnUiFailure(object sender, ThreadExceptionEventArgs args) => Report(args.Exception, CrashOrigin.UiThread);
    private void OnTaskFailure(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        Report(args.Exception, CrashOrigin.BackgroundTask);
        args.SetObserved();
    }
    private void OnProcessFailure(object sender, UnhandledExceptionEventArgs args) =>
        Report(args.ExceptionObject as Exception ?? new InvalidOperationException("Non-exception process failure."), CrashOrigin.Process);

    internal static bool IsCancellationOnly(Exception exception) => exception is OperationCanceledException
        || exception is AggregateException aggregate && aggregate.InnerExceptions.Count > 0 && aggregate.InnerExceptions.All(IsCancellationOnly);

    public void Dispose()
    {
        if (!_installed) return;
        Application.ThreadException -= OnUiFailure;
        TaskScheduler.UnobservedTaskException -= OnTaskFailure;
        AppDomain.CurrentDomain.UnhandledException -= OnProcessFailure;
        lock (_gate) _runtime = null;
        _installed = false;
    }
}
