using System.IO;
using DevExpress.XtraEditors;
using WawiCallPro.App.Hosting;
using WawiCallPro.Audio;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.App.Views;

public partial class FrmAudioMix : XtraForm
{
    private readonly IAudioFileConversion? _audio;
    private readonly AppUiState? _state;
    private CancellationTokenSource? _request;
    private Task _running = Task.CompletedTask;
    private bool _closing;
    private bool _backgroundRun;

    public FrmAudioMix()
    {
        InitializeComponent();
        AppIconHelper.Apply(this);
        WindowWorkArea.Attach(this);
        UiButtonSizing.Attach(this);
        format.SelectedIndex = 0;
        UpdateActions();
    }

    internal FrmAudioMix(IAudioFileConversion audio, AppUiState? state) : this()
    {
        _audio = audio;
        _state = state;
        UpdateActions();
    }

    internal void PrepareForBackgroundRun() { _backgroundRun = true; ShowInTaskbar = false; Opacity = 0; }
    protected override bool ShowWithoutActivation => _backgroundRun || base.ShowWithoutActivation;
    protected override CreateParams CreateParams
    {
        get { var parameters = base.CreateParams; if (_backgroundRun) parameters.ExStyle |= 0x08000000; return parameters; }
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (!IsHandleCreated || actions is null) return;
        var width = Math.Max(LogicalToDeviceUnits(480), Math.Max(actions.PreferredSize.Width, filesActions.PreferredSize.Width)
            + layout.Padding.Horizontal);
        var height = layout.Padding.Vertical + actions.PreferredSize.Height + filesActions.PreferredSize.Height
            + format.PreferredSize.Height + target.PreferredSize.Height + Font.Height * 7;
        var minimum = new Size(width + Width - ClientSize.Width, height + Height - ClientSize.Height);
        var limited = WindowWorkArea.LimitMinimum(minimum, WindowWorkArea.GetArea(this));
        if (MinimumSize != limited) MinimumSize = limited;
    }

    private string Extension => format.SelectedIndex switch { 1 => ".mp3", 2 => ".wma", _ => ".wav" };

    private void Add_Click(object? sender, EventArgs e)
    {
        using var waiting = new UiWaitCursor(this);
        using var picker = new XtraOpenFileDialog
        {
            Title = "Audiodateien zum Mischen auswählen",
            Filter = "Audiodateien (*.wav;*.mp3;*.wma)|*.wav;*.mp3;*.wma",
            Multiselect = true,
            CheckFileExists = true,
            RestoreDirectory = true
        };
        if ((_state?.ShowOpenDialog(picker, this, "AudioMixSources-v1") ?? picker.ShowDialog(this)) == DialogResult.OK)
            AddSources(picker.FileNames);
    }

    internal void AddSources(IEnumerable<string> paths)
    {
        var existing = sources.Items.Cast<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
            if (existing.Add(path)) sources.Items.Add(path);
        if (string.IsNullOrWhiteSpace(target.Text) && sources.Items.Count > 0 && sources.Items[0] is string first)
            target.Text = Path.Combine(Path.GetDirectoryName(first)!, Path.GetFileNameWithoutExtension(first) + "-mix" + Extension);
        status.Text = "";
        UpdateActions();
    }

    private void Remove_Click(object? sender, EventArgs e)
    {
        foreach (var index in sources.SelectedIndices.Cast<int>().OrderDescending().ToArray())
            sources.Items.RemoveAt(index);
        status.Text = "";
        UpdateActions();
    }

    private void Browse_Click(object? sender, EventArgs e)
    {
        using var waiting = new UiWaitCursor(this);
        using var picker = new XtraSaveFileDialog
        {
            Title = "Zieldatei für den Mix auswählen",
            Filter = $"{format.Text}-Datei (*{Extension})|*{Extension}",
            FileName = target.Text.Trim(),
            DefaultExt = Extension.TrimStart('.'),
            AddExtension = true,
            RestoreDirectory = true,
            OverwritePrompt = false
        };
        if ((_state?.ShowSaveDialog(picker, this, "AudioMixTarget-v1") ?? picker.ShowDialog(this)) == DialogResult.OK)
            target.Text = Path.ChangeExtension(picker.FileName, Extension);
    }

    private void Format_Changed(object? sender, EventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(target.Text)) target.Text = Path.ChangeExtension(target.Text.Trim(), Extension);
        UpdateActions();
    }

    private void Selection_Changed(object? sender, EventArgs e) => UpdateActions();
    private void Target_Changed(object? sender, EventArgs e)
    {
        status.Text = "";
        UpdateActions();
    }
    private async void Mix_Click(object? sender, EventArgs e) => await MixAsync();

    internal Task MixAsync()
    {
        if (!mix.Enabled) return Task.CompletedTask;
        var request = _request = new CancellationTokenSource();
        var output = Path.ChangeExtension(target.Text.Trim(), Extension);
        target.Text = output;
        var paths = sources.Items.Cast<string>().ToArray();
        UpdateActions();
        return _running = MixCoreAsync(paths, output, request);
    }

    private async Task MixCoreAsync(string[] paths, string output, CancellationTokenSource request)
    {
        using var waiting = new UiWaitCursor(this);
        status.Text = "Audiodateien werden gemischt …";
        try
        {
            await _audio!.MixAsync(paths, output, request.Token);
            if (!IsDisposed) status.Text = $"{format.Text}-Datei gespeichert.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (!IsDisposed) status.Text = "Vorgang abgebrochen.";
        }
        catch (Exception error)
        {
            if (!IsDisposed) status.Text = error switch
            {
                AudioFileConversionException => error.Message,
                Mp3ConversionException { Failure: Mp3ConversionFailure.EncoderUnavailable or Mp3ConversionFailure.UnsupportedFormat }
                    => "Für dieses Zielformat ist kein passender Windows-Encoder verfügbar.",
                _ => "Audiodateien konnten nicht gemischt werden. Quellen und Zieldatei prüfen."
            };
        }
        finally
        {
            _request = null;
            request.Dispose();
            if (!IsDisposed) UpdateActions();
        }
    }

    private void UpdateActions()
    {
        var available = _audio is not null && _request is null && !_closing;
        add.Enabled = sources.Enabled = target.Enabled = browse.Enabled = format.Enabled = available;
        remove.Enabled = available && sources.SelectedIndices.Count > 0;
        mix.Enabled = available && sources.Items.Count >= 2 && !string.IsNullOrWhiteSpace(target.Text);
        cancel.Enabled = _request is not null;
    }

    private void Cancel_Click(object? sender, EventArgs e) => CancelMix();
    private void Close_Click(object? sender, EventArgs e) => Close();
    private void CancelMix() => _request?.Cancel();

    internal Task StopAsync()
    {
        _closing = true;
        CancelMix();
        UpdateActions();
        return _running;
    }

    private async void AudioMix_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_running.IsCompleted) return;
        e.Cancel = true;
        if (_closing) return;
        await StopAsync();
        if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Close));
    }
}
