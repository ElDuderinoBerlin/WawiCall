using System.Collections.Immutable;
using System.IO;
using DevExpress.Utils;
using DevExpress.XtraEditors;
using WawiCallPro.App.Hosting;
using WawiCallPro.Audio;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Utilities.Configuration;

namespace WawiCallPro.App.Views;

public partial class SettingsPage
{
    private static string RecordingSourceDescription(int index)
    {
        const string common = "\r\nDie eigene Stimme wird im selben Kanal gespeichert.\r\nGilt für neue Gespräche.";
        return index switch
        {
            (int)RecordingReceiveSource.Rtp => "Erfasst die empfangene Stimme im Medienpfad." + common,
            (int)RecordingReceiveSource.PlaybackLoopback => "Erfasst alle Töne der Gesprächsausgabe, auch die anderer Programme." + common,
            _ => ""
        };
    }

    private void RecordingSource_Changed(object? sender, EventArgs e) =>
        recordingSourceEdit.ToolTip = RecordingSourceDescription(recordingSourceEdit.SelectedIndex);

    private void RecordingSource_Popup(object? sender, EventArgs e)
    {
        if (recordingSourceEdit.GetPopupEditForm()?.ListBox is { } list)
        {
            list.ShowToolTips = true;
            list.ToolTipController = recordingSourceToolTips;
        }
    }

    private void RecordingSource_GetActiveObjectInfo(object? sender, ToolTipControllerGetActiveObjectInfoEventArgs e)
    {
        var list = recordingSourceEdit.GetPopupEditForm()?.ListBox;
        if (list is null || e.SelectedControl != list) return;
        var index = list.IndexFromPoint(e.ControlMousePosition);
        var description = RecordingSourceDescription(index);
        if (description.Length != 0)
            e.Info = new ToolTipControlInfo(index, description);
    }

    private const string CustomRingtone = "{custom-wav}";
    private const string MicrophoneMonitorCaption = "Mithören";
    private IAudioDeviceCatalog? _audioDevices;
    private IDisposable? _audioDeviceSubscription;
    private int _audioDevicesChanged;
    private int _audioDeviceReadVersion;
    private readonly CancellationTokenSource _audioDeviceLifetime = new();
    private Task _audioDeviceRefresh = Task.CompletedTask;
    private AudioDeviceCatalog? _audioCatalog;
    private AudioDeviceCatalog? _deferredAudioCatalog;
    private WindowsIncomingRingtone? _ringtones;
    private IAudioEndpointMeterFactory? _meterFactory;
    private EndpointMeterDisplay? _captureMeter, _playbackMeter, _ringMeter;
    private PageOperation? _ringtoneOperation;
    private CancellationTokenSource? _stopRingtonePreview;
    private AudioPlaybackVolume? _ringtonePreviewVolume;
    private IReadOnlyList<string> _windowsRingtones = [];
    private string? _customRingtonePath;
    private CSCore.WaveFormat? _customRingtoneFormat;
    private bool _audioStopped;
    private CancellationTokenSource? _microphoneMonitor;
    private readonly AudioPlaybackVolume _microphoneMonitorVolume = new(0);
    private Task _microphoneMonitorTask = Task.CompletedTask;

    internal void ConfigureAudioDevices(IAudioDeviceCatalog catalog)
    {
        _audioDevices = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _ringtones = (catalog as WindowsAudioDeviceCatalog)?.Ringtones;
        _meterFactory = catalog as IAudioEndpointMeterFactory;
        _captureMeter = new EndpointMeterDisplay(capturePeak, AudioEndpointDirection.Capture);
        _playbackMeter = new EndpointMeterDisplay(playbackPeak, AudioEndpointDirection.Playback);
        _ringMeter = new EndpointMeterDisplay(ringPeak, AudioEndpointDirection.Playback);
        StopAudioDeviceChanges();
        if (!_audioStopped && catalog is IAudioDeviceChanges changes)
            _audioDeviceSubscription = changes.Subscribe(QueueAudioDeviceChange);
    }

    private void ApplyAudioDevices(AudioDeviceSettings settings)
    {
        BindDevice(captureDeviceEdit, _audioCatalog?.Capture ?? [], settings.CaptureDeviceId, settings.CaptureDeviceName);
        BindDevice(playbackDeviceEdit, _audioCatalog?.Playback ?? [], settings.PlaybackDeviceId, settings.PlaybackDeviceName);
        BindDevice(ringDeviceEdit, _audioCatalog?.Playback ?? [], settings.RingDeviceId, settings.RingDeviceName);
        _customRingtonePath = settings.CustomRingtonePath;
        _customRingtoneFormat = null;
        BindRingtones(_customRingtonePath is null ? settings.WindowsRingtoneFile : CustomRingtone);
    }

    private void BindRingtones(string? selected)
    {
        var rows = new List<AudioDeviceChoice> { new("", "Eingebauter Klingelton") };
        rows.AddRange(_windowsRingtones.Select(file => new AudioDeviceChoice(file, Path.GetFileNameWithoutExtension(file))));
        if (_customRingtonePath is { } customPath) rows.Add(new(CustomRingtone, Path.GetFileNameWithoutExtension(customPath)));
        var id = rows.FirstOrDefault(row => string.Equals(row.Id, selected, StringComparison.OrdinalIgnoreCase))?.Id;
        if (selected is not null && id is null) rows.Add(new(selected, "Windows-Klingelton nicht verfügbar"));
        windowsRingtoneEdit.Properties.DataSource = rows;
        windowsRingtoneEdit.EditValue = id ?? selected ?? "";
        UpdateCustomRingtoneInfo();
    }

    private void Ringtone_EditValueChanged(object? sender, EventArgs e) => UpdateCustomRingtoneInfo();

    private void UpdateCustomRingtoneInfo()
    {
        windowsRingtoneEdit.ToolTip = SelectedCustomRingtone;
        customRingtoneInfo.Text = SelectedCustomRingtone is null ? "" : _customRingtoneFormat is { } format
            ? $"{format.SampleRate:N0} Hz · {(format.Channels == 1 ? "Mono" : "Stereo")}"
            : "Eigene Klingeltondatei nicht verfügbar";
    }

    private string? SelectedWindowsRingtone => ReadDevice(windowsRingtoneEdit) is { } selected && selected != CustomRingtone ? selected : null;
    private string? SelectedCustomRingtone => ReadDevice(windowsRingtoneEdit) == CustomRingtone ? _customRingtonePath : null;

    private async void BrowseRingtone_Click(object? sender, EventArgs e)
    {
        using var waiting = new UiWaitCursor(this);
        using var picker = new XtraOpenFileDialog
        {
            Title = "Eigene Klingeltondatei auswählen",
            Filter = "Audiodateien (*.wav;*.mp3;*.ogg;*.wma)|*.wav;*.mp3;*.ogg;*.wma|WAV-Dateien (*.wav)|*.wav|MP3-Dateien (*.mp3)|*.mp3|Ogg/Vorbis-Dateien (*.ogg)|*.ogg|WMA-Dateien (*.wma)|*.wma",
            CheckFileExists = true, RestoreDirectory = true
        };
        var owner = (Control?)FindForm() ?? this;
        if ((_state?.ShowOpenDialog(picker, owner, "CustomRingtone") ?? picker.ShowDialog(owner)) == DialogResult.OK)
            await SelectCustomRingtoneAsync(picker.FileName);
    }

    internal Task SelectCustomRingtoneAsync(string fileName) => _ringtoneOperation?.RunAsync(async token =>
    {
        using var waiting = new UiWaitCursor(this);
        var format = await Task.Run(() => WindowsIncomingRingtone.ProbeCustomRingtone(fileName, token), token);
        if (_audioStopped || IsDisposed) return;
        if (format is null)
        {
            audioStatus.Text = "Eine abspielbare lokale WAV-, MP3-, Ogg/Vorbis- oder WMA-Datei in Mono oder Stereo auswählen.";
            return;
        }
        _customRingtonePath = fileName;
        _customRingtoneFormat = format;
        BindRingtones(CustomRingtone);
        audioStatus.Text = "";
    }) ?? Task.CompletedTask;

    internal Task PreviewRingtoneAsync() => _ringtoneOperation?.RunAsync(async token =>
    {
        if (!previewRingtoneButton.Enabled || _microphoneMonitor is not null || _ringtones is not { } player) return;
        var volume = ringVolumeSlider.Value;
        var settings = (_snapshot?.Options.Devices ?? new()) with
        {
            WindowsRingtoneFile = SelectedWindowsRingtone, CustomRingtonePath = SelectedCustomRingtone,
            RingDeviceId = ReadDevice(ringDeviceEdit), RingDeviceName = ReadDeviceName(ringDeviceEdit), RingVolumePercent = volume,
            PlaybackBufferMilliseconds = decimal.ToInt32(playbackBufferEdit.Value)
        };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        _stopRingtonePreview = stop;
        _ringtonePreviewVolume = new AudioPlaybackVolume(volume);
        browseRingtoneButton.Enabled = false;
        previewRingtoneButton.Text = "Stopp";
        audioStatus.Text = "";
        try
        {
            var selected = await player.PreviewAsync(settings, _ringtonePreviewVolume, stop.Token);
            if (!selected && !_audioStopped) audioStatus.Text = "Klingeldatei nicht verfügbar. Eingebauten Ton abgespielt.";
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception) { if (!_audioStopped) audioStatus.Text = "Klingelton konnte nicht abgespielt werden. Klingelausgabe und Windows-Lautstärke prüfen."; }
        finally
        {
            _stopRingtonePreview = null;
            _ringtonePreviewVolume = null;
            previewRingtoneButton.Text = "Abspielen";
            previewRingtoneButton.Enabled = browseRingtoneButton.Enabled = !_audioStopped && windowsRingtoneEdit.Enabled;
        }
    }) ?? Task.CompletedTask;

    private async void PreviewRingtone_Click(object? sender, EventArgs e)
    {
        if (_stopRingtonePreview is { } stop) await stop.CancelAsync();
        else await PreviewRingtoneAsync();
    }

    private void RingVolumeSlider_EditValueChanged(object? sender, EventArgs e)
    {
        if (_ringtonePreviewVolume is { } preview) preview.Percent = ringVolumeSlider.Value;
    }

    private async void MicrophoneMonitor_Click(object? sender, EventArgs e)
    {
        if (_microphoneMonitor is { } monitor) monitor.Cancel();
        else if (_workspace?.AudioSelfTest is { } audio && !_audioStopped && _ringtoneOperation?.IsRunning != true)
        {
            _microphoneMonitorTask = MonitorMicrophoneAsync(audio);
            await _microphoneMonitorTask;
        }
    }

    private async Task MonitorMicrophoneAsync(IAudioSelfTest audio)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_audioDeviceLifetime.Token);
        _microphoneMonitor = stop;
        MicrophoneMonitorLevel_Changed(this, EventArgs.Empty);
        microphoneMonitorButton.Text = "Stopp";
        audioStatus.Text = "";
        var selected = (_snapshot?.Options.Devices ?? new()) with
        {
            CaptureDeviceId = ReadDevice(captureDeviceEdit),
            CaptureDeviceName = ReadDeviceName(captureDeviceEdit),
            PlaybackDeviceId = ReadDevice(playbackDeviceEdit),
            PlaybackDeviceName = ReadDeviceName(playbackDeviceEdit),
            CaptureBufferMilliseconds = (int)captureBufferEdit.Value,
            PlaybackBufferMilliseconds = (int)playbackBufferEdit.Value
        };
        try { await audio.MonitorAsync(selected, _microphoneMonitorVolume, stop.Token); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!_audioStopped && !IsDisposed) audioStatus.Text = "Mithören fehlgeschlagen. Mikrofon und Gesprächsausgabe prüfen.";
        }
        finally
        {
            _microphoneMonitor = null;
            if (!_audioStopped && !IsDisposed) microphoneMonitorButton.Text = MicrophoneMonitorCaption;
        }
    }

    private void MicrophoneMonitorLevel_Changed(object? sender, EventArgs e) =>
        _microphoneMonitorVolume.Percent = mutedEdit.Checked ? 0 : micVolumeSlider.Value * playVolumeSlider.Value / 100;

    private void VolumeSlider_BeforeShowValueToolTip(object? sender, TrackBarValueToolTipEventArgs e)
    {
        e.ShowArgs.Show = DevExpress.Utils.ToolTipController.DefaultController.Active;
        e.ShowArgs.ToolTipType = DevExpress.Utils.ToolTipType.SuperTip;
        if (sender is TrackBarControl slider) e.ShowArgs.ToolTip = $"{slider.Value} %";
        e.ShowArgs.ToolTipLocation = DevExpress.Utils.ToolTipLocation.TopCenter;
    }

    private static string? ReadDevice(LookUpEdit editor) => editor.EditValue is string { Length: > 0 } value ? value : null;

    private static string? ReadDeviceName(LookUpEdit editor)
    {
        if (ReadDevice(editor) is not { } id || editor.Properties.DataSource is not List<AudioDeviceChoice> rows) return null;
        return rows.FirstOrDefault(row => string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase))?.DeviceName;
    }

    private static void BindDevice(LookUpEdit editor, ImmutableArray<AudioDeviceInfo> devices, string? selected) =>
        BindDevice(editor, devices, selected, ReadDeviceName(editor));

    private static void BindDevice(LookUpEdit editor, ImmutableArray<AudioDeviceInfo> devices, string? selected, string? rememberedName)
    {
        var rows = new List<AudioDeviceChoice> { new("", "Systemstandard") };
        rows.AddRange(devices.Select(device => new AudioDeviceChoice(device.Id, device.DisplayName) { DeviceName = device.DisplayName }));
        var match = AudioDevicePreference.Find(devices, selected, rememberedName);
        if (selected is not null && match is null)
        {
            var label = rememberedName is null ? "Gerät nicht verfügbar" : $"{rememberedName} (nicht verfügbar)";
            rows.Add(new(selected, label) { DeviceName = rememberedName });
        }
        editor.Properties.DataSource = rows;
        editor.EditValue = match?.Id ?? selected ?? "";
    }
    private void Device_EditValueChanged(object? sender, EventArgs e)
    {
        if (sender is not LookUpEdit editor || editor.Properties.DataSource is not List<AudioDeviceChoice> rows) return;
        if (ReferenceEquals(editor, captureDeviceEdit) || ReferenceEquals(editor, playbackDeviceEdit))
            _microphoneMonitor?.Cancel();
        var name = rows.FirstOrDefault(row => string.Equals(row.Id, editor.EditValue as string ?? "", StringComparison.OrdinalIgnoreCase))?.Name ?? "Systemstandard";
        editor.ToolTip = name + (ReferenceEquals(editor, ringDeviceEdit)
            ? ". Änderungen gelten nach einem Neustart." : ". Die Gesprächsauswahl gilt nach dem Speichern.");
    }

    internal Task ReloadAudioDevicesAsync() => _operation?.RunAsync(LoadAudioDevicesAsync) ?? Task.CompletedTask;

    private void QueueAudioDeviceChange()
    {
        if (!IsHandleCreated || IsDisposed || Interlocked.Exchange(ref _audioDevicesChanged, 1) != 0) return;
        try { BeginInvoke((Action)AudioDevicesChangedOnUiThread); }
        catch (InvalidOperationException) { Interlocked.Exchange(ref _audioDevicesChanged, 0); }
    }

    private void AudioDevicesChangedOnUiThread()
    {
        if (!_audioStopped && _audioDeviceRefresh.IsCompleted)
            _audioDeviceRefresh = ReadChangedAudioDevicesAsync(_audioDeviceLifetime.Token);
    }

    private async Task ReadChangedAudioDevicesAsync(CancellationToken token)
    {
        while (!_audioStopped && Interlocked.Exchange(ref _audioDevicesChanged, 0) != 0)
        {
            var catalog = _audioDevices;
            if (catalog is null) return;
            var version = ++_audioDeviceReadVersion;
            try
            {
                var devices = await catalog.ReadAsync(token);
                token.ThrowIfCancellationRequested();
                if (!_audioStopped && version == _audioDeviceReadVersion && ReferenceEquals(catalog, _audioDevices))
                    ApplyAudioDeviceCatalog(devices);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception)
            {
                if (!_audioStopped && !IsDisposed)
                    audioStatus.Text = new AudioDeviceCatalogException().Message;
            }
        }
    }

    private void DevicePopup_Closed(object? sender, DevExpress.XtraEditors.Controls.ClosedEventArgs e)
    {
        if (_deferredAudioCatalog is not null && !IsDisposed && IsHandleCreated)
            BeginInvoke((Action)ApplyDeferredAudioDeviceCatalog);
    }

    private void ApplyDeferredAudioDeviceCatalog()
    {
        if (!_audioStopped && _deferredAudioCatalog is { } devices)
            ApplyAudioDeviceCatalog(devices);
    }

    private void ApplyAudioDeviceCatalog(AudioDeviceCatalog devices)
    {
        static bool Valid(ImmutableArray<AudioDeviceInfo> entries) => !entries.IsDefault
            && entries.All(device => device is not null && !string.IsNullOrWhiteSpace(device.Id) && !string.IsNullOrWhiteSpace(device.DisplayName))
            && entries.Select(device => device.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == entries.Length;

        if (!Valid(devices.Capture) || !Valid(devices.Playback)) throw new AudioDeviceCatalogException();
        var previous = _audioCatalog;
        var captureChanged = previous is null || !previous.Capture.SequenceEqual(devices.Capture);
        var playbackChanged = previous is null || !previous.Playback.SequenceEqual(devices.Playback);
        if (captureChanged && captureDeviceEdit.IsPopupOpen ||
            playbackChanged && (playbackDeviceEdit.IsPopupOpen || ringDeviceEdit.IsPopupOpen))
        {
            _deferredAudioCatalog = devices;
            return;
        }
        _audioCatalog = devices;
        _deferredAudioCatalog = null;
        if (captureChanged) BindDevice(captureDeviceEdit, devices.Capture, ReadDevice(captureDeviceEdit));
        if (playbackChanged)
        {
            BindDevice(playbackDeviceEdit, devices.Playback, ReadDevice(playbackDeviceEdit));
            BindDevice(ringDeviceEdit, devices.Playback, ReadDevice(ringDeviceEdit));
        }
    }

    private void StopAudioDeviceChanges()
    {
        _audioDeviceSubscription?.Dispose();
        _audioDeviceSubscription = null;
        _deferredAudioCatalog = null;
        Interlocked.Exchange(ref _audioDevicesChanged, 0);
        if (_audioStopped && !_audioDeviceLifetime.IsCancellationRequested) _audioDeviceLifetime.Cancel();
    }

    private async Task LoadAudioDevicesAsync(CancellationToken token)
    {
        if (_audioStopped || _audioDevices is null) return;
        SetDeviceEditorsEnabled(false);
        audioStatus.Text = "Audiogeräte werden geladen …";
        var version = ++_audioDeviceReadVersion;
        try
        {
            var devices = await _audioDevices.ReadAsync(token);
            token.ThrowIfCancellationRequested();
            if (_audioStopped || IsDisposed) return;
            if (version == _audioDeviceReadVersion) ApplyAudioDeviceCatalog(devices);
            if (_ringtones is { } ringtones)
                _windowsRingtones = await Task.Run(ringtones.ReadWindowsRingtones, token);
            if (_customRingtonePath is { } customPath)
                _customRingtoneFormat = await Task.Run(() => WindowsIncomingRingtone.ProbeCustomRingtone(customPath, token), token);
            token.ThrowIfCancellationRequested();
            if (_audioStopped || IsDisposed) return;
            BindRingtones(ReadDevice(windowsRingtoneEdit));
            devices = _audioCatalog ?? devices;
            SetDeviceEditorsEnabled(!devices.Suppressed);
            audioStatus.Text = devices.Suppressed ? "Geräteerkennung im Prüfmodus deaktiviert. Zuordnungen bleiben erhalten."
                : devices.Capture.IsEmpty && devices.Playback.IsEmpty ? "Keine aktiven Geräte gefunden. Zuordnungen bleiben erhalten."
                : "";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            if (!_audioStopped && !IsDisposed)
            {
                audioStatus.Text = new AudioDeviceCatalogException().Message;
            }
        }
    }

    private async void AudioSelfTest_Click(object? sender, EventArgs e)
    {
        if (_workspace?.AudioSelfTest is not { } audio || _snapshot is null || FindForm() is not { } owner
            || _operation?.IsRunning == true || _ringtoneOperation?.IsRunning == true) return;
        var draft = _snapshot.Options.Devices with
        {
            CaptureDeviceId = ReadDevice(captureDeviceEdit),
            CaptureDeviceName = ReadDeviceName(captureDeviceEdit),
            PlaybackDeviceId = ReadDevice(playbackDeviceEdit),
            PlaybackDeviceName = ReadDeviceName(playbackDeviceEdit),
            CaptureBufferMilliseconds = (int)captureBufferEdit.Value,
            PlaybackBufferMilliseconds = (int)playbackBufferEdit.Value,
            MicrophoneVolumePercent = micVolumeSlider.Value,
            PlaybackVolumePercent = playVolumeSlider.Value,
            MicrophoneMuted = mutedEdit.Checked
        };
        audioSelfTestButton.Enabled = false;
        _microphoneMonitor?.Cancel();
        await _microphoneMonitorTask;
        if (_audioStopped || IsDisposed) return;
        audioSelfTestButton.Enabled = captureDeviceEdit.Enabled;
        using var wizard = new FrmAudioSelfTest(audio, draft, captureDeviceEdit.Text, playbackDeviceEdit.Text, SaveAudioSelfTestAsync);
        _state?.AttachWindow(wizard, "FrmAudioSelfTest.v1");
        StopAudioMeters();
        try { wizard.ShowDialog(owner); }
        finally { AudioMeterView_Changed(this, EventArgs.Empty); }
    }

    internal async Task SaveAudioSelfTestAsync(AudioDeviceSettings draft, CancellationToken token)
    {
        var snapshot = _snapshot!;
        var devices = snapshot.Options.Devices with
        {
            CaptureDeviceId = draft.CaptureDeviceId,
            CaptureDeviceName = draft.CaptureDeviceName,
            PlaybackDeviceId = draft.PlaybackDeviceId,
            PlaybackDeviceName = draft.PlaybackDeviceName,
            CaptureBufferMilliseconds = draft.CaptureBufferMilliseconds,
            PlaybackBufferMilliseconds = draft.PlaybackBufferMilliseconds,
            MicrophoneVolumePercent = draft.MicrophoneVolumePercent,
            PlaybackVolumePercent = draft.PlaybackVolumePercent,
            MicrophoneMuted = draft.MicrophoneMuted
        };
        await _workspace!.Settings.SaveAsync(snapshot.Options with { Devices = devices }, snapshot, token);
        _snapshot = await _workspace.Settings.LoadAsync(token);
        BindDevice(captureDeviceEdit, _audioCatalog?.Capture ?? [], devices.CaptureDeviceId, devices.CaptureDeviceName);
        BindDevice(playbackDeviceEdit, _audioCatalog?.Playback ?? [], devices.PlaybackDeviceId, devices.PlaybackDeviceName);
        captureBufferEdit.Value = devices.CaptureBufferMilliseconds;
        playbackBufferEdit.Value = devices.PlaybackBufferMilliseconds;
        micVolumeSlider.Value = devices.MicrophoneVolumePercent;
        playVolumeSlider.Value = devices.PlaybackVolumePercent;
        mutedEdit.Checked = devices.MicrophoneMuted;
    }

    private void SetDeviceEditorsEnabled(bool enabled)
    {
        captureDeviceEdit.Enabled = playbackDeviceEdit.Enabled = ringDeviceEdit.Enabled = enabled && !_audioStopped;
        audioSelfTestButton.Enabled = microphoneMonitorButton.Enabled = captureDeviceEdit.Enabled && _workspace?.AudioSelfTest is not null;
        if (!microphoneMonitorButton.Enabled) _microphoneMonitor?.Cancel();
        windowsRingtoneEdit.Enabled = previewRingtoneButton.Enabled = browseRingtoneButton.Enabled = ringDeviceEdit.Enabled && _ringtones is not null;
        AudioMeterView_Changed(this, EventArgs.Empty);
    }

    private void AudioMeterView_Changed(object? sender, EventArgs e)
    {
        if (audioMeterTimer is null || captureDeviceEdit is null) return;
        if (!_audioStopped && _meterFactory is not null && Visible && captureDeviceEdit.Enabled
            && tabs.SelectedTabPage == audioTab && audioPages.SelectedTabPage == audioDevicesTab)
        {
            AudioMeterTimer_Tick(this, EventArgs.Empty);
            audioMeterTimer.Start();
        }
        else
        {
            _microphoneMonitor?.Cancel();
            StopAudioMeters();
        }
    }

    private void AudioMeterTimer_Tick(object? sender, EventArgs e)
    {
        if (_meterFactory is not { } factory) return;
        _captureMeter?.Update(factory, ReadDevice(captureDeviceEdit));
        _playbackMeter?.Update(factory, ReadDevice(playbackDeviceEdit));
        _ringMeter?.Update(factory, ReadDevice(ringDeviceEdit));
    }

    private void StopAudioMeters()
    {
        audioMeterTimer.Stop();
        _captureMeter?.Dispose();
        _playbackMeter?.Dispose();
        _ringMeter?.Dispose();
    }
    private sealed record AudioDeviceChoice(string Id, string Name)
    {
        internal string? DeviceName { get; init; }
    }
}
