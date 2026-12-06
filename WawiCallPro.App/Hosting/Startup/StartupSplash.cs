using DevExpress.LookAndFeel;
using DevExpress.XtraEditors;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Quantarix.Windows.Win32;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Hosting;
using WawiCallPro.Utilities.Configuration;
using WawiCallPro.Utilities.Diagnostics;
using WawiCallPro.Utilities.Operations;

namespace WawiCallPro.App.Hosting;

/// <summary>Independent STA message loop keeps the LxTranslate-style splash animated during host startup.</summary>
internal sealed class StartupSplash : IAsyncDisposable
{
    private readonly TaskCompletionSource<FrmStartupSplashScreen> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _progressGate = new();
    private readonly ILogger<StartupSplash> _logger;
    private readonly Func<FrmStartupSplashScreen> _createForm;
    private ProgressUpdate? _pendingProgress;
    private Thread? _thread;
    private nint _handle;
    private int _closeRequested;

    internal StartupSplash() : this(NullLogger<StartupSplash>.Instance) { }

    public StartupSplash(ILogger<StartupSplash> logger) : this(logger, () => new FrmStartupSplashScreen()) { }

    internal StartupSplash(ILogger<StartupSplash> logger, Func<FrmStartupSplashScreen> createForm)
    {
        _logger = logger;
        _createForm = createForm;
    }

    internal nint WindowHandle => Volatile.Read(ref _handle);
    internal bool HasStarted => _thread is not null || Volatile.Read(ref _closeRequested) != 0;

    internal bool ShouldPreserveForeground()
    {
        var handle = WindowHandle;
        var foreground = User32.GetForegroundWindow();
        return handle != 0 && foreground != 0 && foreground != handle;
    }

    // Called on the main UI thread so the appearance snapshot precedes the new message loop.
    internal async Task ShowAsync(CancellationToken cancellationToken, bool hidden = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_thread is not null) throw new InvalidOperationException("Startup splash has already been started.");
        try
        {
            var skin = UserLookAndFeel.Default.ActiveSkinName;
            var palette = UserLookAndFeel.Default.ActiveSvgPaletteName;
            var font = WindowsFormsSettings.DefaultFont;
            _thread = new Thread(() => RunMessageLoop(skin, palette, font, hidden))
            {
                IsBackground = true,
                Name = "WawiCallPro startup splash"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await AbandonStartupAsync();
            throw;
        }
        catch (Exception exception)
        {
            await AbandonStartupAsync();
            OperationEvents.Write(_logger, OperationEvent.StartupSplashOpenFailed, exception);
        }
    }

    private Task AbandonStartupAsync()
    {
        // Compete with Shown so a splash that becomes ready at the timeout still closes.
        _ready.TrySetCanceled();
        if (_ready.Task.IsCompletedSuccessfully) return CloseAsync();
        Interlocked.Exchange(ref _closeRequested, 1);
        return Task.CompletedTask;
    }

    private void RunMessageLoop(string skin, string? palette, Font font, bool hidden)
    {
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
            using var synchronization = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(synchronization);
            using var form = _createForm();
            form.LookAndFeel.UseDefaultLookAndFeel = false;
            if (string.IsNullOrWhiteSpace(palette)) form.LookAndFeel.SetSkinStyle(skin);
            else form.LookAndFeel.SetSkinStyle(skin, palette);
            form.Font = font;
            if (hidden) form.PrepareForBackgroundRun();
            form.SetStatus("Startanzeige wird vorbereitet …", 1, 100);
            using var progressTimer = new System.Windows.Forms.Timer { Interval = 50 };
            progressTimer.Tick += (_, _) =>
            {
                ProgressUpdate? update;
                lock (_progressGate)
                {
                    update = _pendingProgress;
                    _pendingProgress = null;
                }
                if (update is null) return;
                form.SetStatus(update.Text, update.Percent, 100);
                if (update.Plugins is not null) form.SetLoadedPlugins(update.Plugins);
            };
            form.Shown += (_, _) =>
            {
                // Never access this control's Handle from the main thread.
                Volatile.Write(ref _handle, form.Handle);
                progressTimer.Start();
                if (!_ready.TrySetResult(form) || Volatile.Read(ref _closeRequested) != 0) form.Close();
            };
            if (Volatile.Read(ref _closeRequested) == 0) Application.Run(form);
        }
        catch (Exception exception)
        {
            if (Volatile.Read(ref _closeRequested) != 0 || !_ready.TrySetException(exception))
                OperationEvents.Write(_logger, OperationEvent.StartupSplashLoopFailed, exception);
        }
        finally
        {
            Volatile.Write(ref _handle, 0);
            _stopped.TrySetResult();
        }
    }

    internal async Task UpdateAsync(string text, int step, CancellationToken cancellationToken = default)
        => await UpdateDetailedAsync(text, Math.Clamp(step, 0, 5) * 20, null, cancellationToken);

    internal async Task<bool> SetArchiveSkipAsync(Action? skip)
    {
        if (!_ready.Task.IsCompletedSuccessfully || WindowHandle == 0) return false;
        var form = await _ready.Task.ConfigureAwait(false);
        try
        {
            await form.InvokeAsync(() => form.SetArchiveSkip(skip), CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (InvalidOperationException) when (form.IsDisposed || form.Disposing || _stopped.Task.IsCompleted)
        {
            return false;
        }
    }

    internal Task UpdateDetailedAsync(string text, int percent, string? plugins = null, CancellationToken cancellationToken = default)
    {
        if (_thread is null || Volatile.Read(ref _closeRequested) != 0) return Task.CompletedTask;
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);

        // The splash consumes the latest status on its own STA, without delaying service startup.
        lock (_progressGate)
            _pendingProgress = new(text, percent, plugins ?? _pendingProgress?.Plugins);
        return Task.CompletedTask;
    }

    internal Task CompleteAsync(Form mainForm) => StartupFocusHandoff.CompleteAsync(
        () =>
        {
            var foreground = User32.GetForegroundWindow();
            return foreground != 0 && (foreground == WindowHandle ||
                mainForm.IsHandleCreated && foreground == mainForm.Handle);
        }, CloseAsync,
        () =>
        {
            if (!mainForm.IsDisposed && mainForm.Visible && mainForm.WindowState != FormWindowState.Minimized)
                mainForm.Activate();
        });

    internal async Task CloseAsync()
    {
        if (Interlocked.Exchange(ref _closeRequested, 1) != 0 || _thread is null) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            if (await Task.WhenAny(_ready.Task, _stopped.Task).WaitAsync(timeout.Token) == _ready.Task)
            {
                var form = await _ready.Task;
                if (!form.IsDisposed) await form.InvokeAsync(form.Close, CancellationToken.None).WaitAsync(timeout.Token);
            }
            await _stopped.Task.WaitAsync(timeout.Token);
        }
        catch (InvalidOperationException) when (_stopped.Task.IsCompleted) { }
        catch (OperationCanceledException exception) when (timeout.IsCancellationRequested)
        {
            OperationEvents.Write(_logger, OperationEvent.StartupSplashCloseTimedOut, exception);
        }
        catch (Exception exception)
        {
            OperationEvents.Write(_logger, OperationEvent.StartupSplashCloseFailed, exception);
        }
    }

    public ValueTask DisposeAsync() => new(CloseAsync());

    private sealed record ProgressUpdate(string Text, int Percent, string? Plugins);
}

/// <summary>Runs after DevExpress initialization and before licensing; diagnostic and tray starts stay hidden.</summary>
internal sealed class StartupSplashHost(StartupSplash splash, AppUiState state, IUiDispatcher dispatcher,
    StartupExecutionMode mode, AppWindowOptions window, ApplicationConfigurationService configuration) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        Task showing = Task.CompletedTask;
        await dispatcher.InvokeAsync(() =>
        {
            state.ConfigureTypography(configuration.Current.Options.User);
            state.RestoreAppearance();
            if (!splash.HasStarted && !mode.SuppressNetwork && !mode.ComActivated && !window.Hidden && !configuration.Current.Options.User.StartMinimized)
                showing = splash.ShowAsync(cancellationToken);
        }, cancellationToken);
        await showing;
    }

    public Task StopAsync(CancellationToken cancellationToken) => splash.CloseAsync();
}

/// <summary>Shows an actionable transfer status on the existing splash STA.</summary>
internal sealed class StartupArchiveProgress(StartupSplash splash, IUiDispatcher dispatcher,
    AppUiState appearance, AppWindowOptions window) : IRecordingArchiveTransferProgress
{
    public async Task<bool> StartAsync(Action skip, UserSettings settings, CancellationToken token)
    {
        if (window.Hidden || settings.StartMinimized) return false;
        Task showing = Task.CompletedTask;
        await dispatcher.InvokeAsync(() =>
        {
            AppUiStartup.Apply();
            appearance.ConfigureTypography(settings);
            AppUiStartup.ApplyTypography(settings);
            appearance.RestoreAppearance();
            showing = splash.ShowAsync(token);
        }, token).ConfigureAwait(false);
        await showing.ConfigureAwait(false);
        if (!await splash.SetArchiveSkipAsync(skip).ConfigureAwait(false)) return false;
        await splash.UpdateDetailedAsync("Aufnahmeordner wird geprüft …", 0).ConfigureAwait(false);
        return true;
    }

    public Task ReportAsync(int completedFiles, int totalFiles) =>
        splash.UpdateDetailedAsync($"Aufnahmeordner wird vorbereitet. Dateien {completedFiles:N0} von {totalFiles:N0}",
            totalFiles == 0 ? 100 : (int)(100L * completedFiles / totalFiles));

    public Task StopAsync() => splash.SetArchiveSkipAsync(null);
}
