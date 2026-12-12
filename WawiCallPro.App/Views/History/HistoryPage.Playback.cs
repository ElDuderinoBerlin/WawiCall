using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using DevExpress.Utils;
using DevExpress.Utils.Svg;
using DevExpress.XtraEditors;
using DevExpress.XtraEditors.Controls;
using DevExpress.XtraEditors.Repository;
using DevExpress.XtraGrid.Columns;
using DevExpress.XtraGrid.Views.Base;
using DevExpress.XtraGrid.Views.Grid;
using DevExpress.XtraGrid.Views.Layout;
using DevExpress.XtraLayout.Utils;
using Quantarix.DevExpressExtensions.Controls;
using WawiCallPro.Audio;
using WawiCallPro.App.Hosting;
using WawiCallPro.Interfaces.Audio;

namespace WawiCallPro.App.Views;

public partial class HistoryPage
{
    private const string PlaybackRelation = nameof(HistoryRow.PlayerDetails);
    private const int SeekScale = 10000;
    private const string OpenFolderText = "Ordner öffnen";
    private readonly AudioLevelMeter _recordingSpectrum = new();
    private PlayerRow? _player;
    private HistoryPlaybackTransport? _transport;
    private HistoryRecordingPreview? _preview;
    private CancellationTokenSource? _previewCancellation;
    private Task _readingPreview = Task.CompletedTask;
    private Bitmap? _spectrumImage;
    private ImmutableArray<int> _spectrumBands = AudioSpectrum.Silence;
    private bool _spectrumImageDirty = true;
    private bool _updatingPlayer;
    private bool _draggingPosition;
    private bool _playerLayoutPending;
    private int _playbackRequest;
    private SvgImage? _startIcon;
    private SvgImage? _pauseIcon;

    private void ConfigurePlayer()
    {
        var detail = new LayoutView(grid);
        grid.ViewCollection.Add(detail);
        grid.LevelTree.Nodes.Add(PlaybackRelation, detail);
        detail.BorderStyle = BorderStyles.NoBorder;
        detail.OptionsBehavior.AutoPopulateColumns = false;
        detail.OptionsBehavior.AllowRuntimeCustomization = false;
        detail.OptionsCustomization.AllowFilter = false;
        detail.OptionsCustomization.AllowSort = false;
        detail.OptionsBehavior.EditorShowMode = EditorShowMode.MouseDown;
        detail.OptionsView.ShowHeaderPanel = false;
        detail.OptionsView.ShowCardCaption = false;
        detail.OptionsView.ShowCardBorderIfCaptionHidden = false;
        detail.OptionsView.ShowCardExpandButton = false;
        detail.OptionsView.ShowCardFieldBorders = false;
        detail.OptionsView.ViewMode = LayoutViewMode.SingleRecord;
        detail.OptionsSingleRecordMode.StretchCardToViewWidth = true;
        detail.CardHorzInterval = 0;
        detail.OptionsBehavior.ScrollVisibility = ScrollVisibility.Never;
        detail.DetailHeight = 160;
        detail.CustomDrawCardFieldValue += Player_DrawAudio;
        detail.MouseDown += Player_WaveformMouseDown;
        detail.HiddenEditor += (_, _) => _draggingPosition = false;
        _recordingSpectrum.LookAndFeel.ParentLookAndFeel = grid.LookAndFeel;
        recordingWaveform.LookAndFeel.ParentLookAndFeel = grid.LookAndFeel;
        _recordingSpectrum.BackColor = Color.Magenta;
        _recordingSpectrum.SetSpectrum(_spectrumBands.AsSpan());

        var seek = new RepositoryItemTrackBar
        {
            Minimum = 0, Maximum = SeekScale, SmallChange = 100, LargeChange = 500,
            TickStyle = TickStyle.None, AutoSize = false, ShowValueToolTip = true
        };
        seek.BeforeShowValueToolTip += PlaybackPosition_BeforeShowValueToolTip;
        seek.MouseDown += (_, _) => _draggingPosition = true;
        seek.MouseUp += (_, _) =>
        {
            _draggingPosition = false;
            SeekFromEditor();
        };
        seek.EditValueChanged += (_, _) =>
        {
            if (!_draggingPosition) SeekFromEditor();
        };
        _startIcon = RibbonIconHelper.Load("PlaybackPlay");
        _pauseIcon = RibbonIconHelper.Load("PlaybackPause");
        playbackColumn.ImageOptions.SvgImageSize = new Size(16, 16);
        playbackColumn.ImageOptions.SvgImage = RibbonIconHelper.Load("PlaybackStart");
        playbackColumn.ImageOptions.Alignment = StringAlignment.Center;
        var toggle = PlayerButton("Abspielen", (_, _) => TogglePlayer());
        toggle.Buttons[0].ImageOptions.SvgImageSize = new Size(16, 16);
        toggle.Buttons[0].ImageOptions.SvgImage = _startIcon;
        var close = PlayerButton("×", (_, _) => ClosePlayer());
        var open = new RepositoryItemHyperLinkEdit { SingleClick = true, TextEditStyle = TextEditStyles.DisableTextEditor };
        open.OpenLink += (_, e) =>
        {
            e.Handled = true;
            OpenRecordingFolder();
        };
        grid.RepositoryItems.AddRange([toggle, close, seek, open]);

        var action = PlayerField(nameof(PlayerRow.Action), toggle);
        var elapsed = PlayerField(nameof(PlayerRow.Elapsed));
        var track = PlayerField(nameof(PlayerRow.Progress), seek);
        track.LayoutViewField.FillControlToClientArea = true;
        var duration = PlayerField(nameof(PlayerRow.Duration));
        var spectrum = PlayerField(nameof(PlayerRow.Spectrum));
        var dismiss = PlayerField(nameof(PlayerRow.Close), close);
        var file = PlayerField(nameof(PlayerRow.File), open);
        var transportFields = new[] { action, elapsed, track, duration, spectrum, dismiss };
        for (var i = 1; i < transportFields.Length; i++)
            transportFields[i].LayoutViewField.Move(transportFields[i - 1].LayoutViewField, InsertType.Right);
        file.LayoutViewField.Move(spectrum.LayoutViewField, InsertType.Bottom);
        var waveform = PlayerField(nameof(PlayerRow.Waveform));
        waveform.LayoutViewField.FillControlToClientArea = true;
        waveform.LayoutViewField.Move(track.LayoutViewField, InsertType.Top);

        view.OptionsDetail.EnableMasterViewMode = true;
        view.OptionsDetail.AllowOnlyOneMasterRowExpanded = true;
        view.OptionsDetail.AllowExpandEmptyDetails = false;
        view.OptionsDetail.ShowDetailTabs = false;
        view.OptionsView.ShowDetailButtons = true;
        view.DetailVerticalIndent = 0;
        view.MasterRowExpanding += (_, e) => e.Allow = !_stopping
            && view.GetRow(e.RowHandle) is HistoryRow { PlayerDetails.Count: > 0 };
        view.MasterRowExpanded += (_, e) =>
        {
            if (view.GetRow(e.RowHandle) is not HistoryRow { PlayerDetails.Count: > 0 } row) return;
            if (_player?.Id != row.Id)
            {
                ClearPlayer();
                _player = row.PlayerDetails[0];
                _transport = new HistoryPlaybackTransport();
                if (_playback is { } playback)
                    _readingPreview = LoadRecordingPreviewAsync(_player, playback, _readingPreview, _playing);
            }
            SizePlayer(detail);
            RenderPlayer();
        };
        view.MasterRowCollapsed += (_, e) =>
        {
            if (_player is { } player && view.GetRow(e.RowHandle) is HistoryRow row && row.Id == player.Id)
                ClearPlayer();
        };
        view.ColumnFilterChanged += (_, _) => RestorePlayerView();
        grid.SizeChanged += QueuePlayerLayout;
        FontChanged += QueuePlayerLayout;
        DpiChangedAfterParent += QueuePlayerLayout;
        var appearance = LookAndFeel;
        appearance.StyleChanged += QueuePlayerLayout;
        Disposed += (_, _) => appearance.StyleChanged -= QueuePlayerLayout;
        SizePlayer(detail);

        void QueuePlayerLayout(object? sender, EventArgs e)
        {
            _spectrumImageDirty = true;
            if (_playerLayoutPending || !IsHandleCreated || Disposing || IsDisposed) return;
            _playerLayoutPending = true;
            BeginInvoke(() =>
            {
                _playerLayoutPending = false;
                if (_stopping || Disposing || IsDisposed) return;
                SizePlayer(detail);
                RestorePlayerView();
            });
        }

        LayoutViewColumn PlayerField(string field, RepositoryItem? editor = null)
        {
            var column = (LayoutViewColumn)detail.Columns.AddField(field);
            column.Visible = true;
            column.OptionsColumn.AllowEdit = editor is not null;
            if (editor is not null) column.ColumnEdit = editor;
            column.ShowButtonMode = ShowButtonModeEnum.ShowAlways;
            column.LayoutViewField.TextVisible = false;
            return column;
        }

    }

    private static RepositoryItemButtonEdit PlayerButton(string caption, ButtonPressedEventHandler click)
    {
        var editor = new RepositoryItemButtonEdit { TextEditStyle = TextEditStyles.HideTextEditor };
        editor.Buttons.Clear();
        editor.Buttons.Add(new EditorButton(ButtonPredefines.Glyph) { Caption = caption });
        editor.ButtonClick += click;
        return editor;
    }

    private void SizePlayer(LayoutView detail)
    {
        if (Disposing || IsDisposed) return;
        SizeCard(ActivePlayerView() ?? detail);

        void SizeCard(LayoutView target)
        {
            var actionWidth = LogicalToDeviceUnits(38);
            var timeWidth = TextRenderer.MeasureText("000:00", Font).Width + LogicalToDeviceUnits(8);
            var closeWidth = LogicalToDeviceUnits(28);
            var rightWidth = Math.Max(LogicalToDeviceUnits(76),
                TextRenderer.MeasureText(OpenFolderText, Font).Width + LogicalToDeviceUnits(14));
            FixWidth(nameof(PlayerRow.Action), actionWidth);
            FixWidth(nameof(PlayerRow.Elapsed), timeWidth);
            FixWidth(nameof(PlayerRow.Duration), timeWidth);
            FixWidth(nameof(PlayerRow.Spectrum), rightWidth);
            FixWidth(nameof(PlayerRow.Close), closeWidth);
            FixWidth(nameof(PlayerRow.File), rightWidth);
            var width = grid.ClientSize.Width - LogicalToDeviceUnits(100);
            var size = new Size(0, Math.Max(LogicalToDeviceUnits(62), Font.Height * 2 + LogicalToDeviceUnits(16)));
            if (target.CardMinSize != size) target.CardMinSize = size;
            var field = Field(nameof(PlayerRow.Progress));
            var waveform = Field(nameof(PlayerRow.Waveform));
            var waveformHeight = LogicalToDeviceUnits(26);
            waveform.SizeConstraintsType = DevExpress.XtraLayout.SizeConstraintsType.Custom;
            var minimum = new Size(0, waveformHeight);
            if (waveform.MinSize != minimum) waveform.MinSize = minimum;
            if (waveform.MaxSize != minimum) waveform.MaxSize = minimum;
            var reserved = actionWidth + 2 * timeWidth + rightWidth + closeWidth + LogicalToDeviceUnits(32);
            var trackWidth = Math.Max(LogicalToDeviceUnits(64), width - reserved);
            if (field.EditorPreferredWidth != trackWidth) field.EditorPreferredWidth = trackWidth;
            if (waveform.EditorPreferredWidth != trackWidth) waveform.EditorPreferredWidth = trackWidth;

            LayoutViewField Field(string name) => ((LayoutViewColumn)target.Columns[name]).LayoutViewField;

            void FixWidth(string name, int pixels)
            {
                var item = Field(name);
                var bounds = new Size(pixels, 0);
                if (item.MinSize == bounds && item.MaxSize == bounds) return;
                item.SizeConstraintsType = DevExpress.XtraLayout.SizeConstraintsType.Custom;
                item.MinSize = bounds;
                item.MaxSize = bounds;
            }
        }
    }

    private LayoutView? ActivePlayerView()
    {
        if (_player is not { } player) return null;
        var handle = view.LocateByValue(nameof(HistoryRow.Id), player.Id);
        return handle >= 0 && view.GetDetailView(handle, 0) is LayoutView { Columns.Count: > 0 } detail ? detail : null;
    }

    private void View_PlaybackMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || _stopping || _playback is null) return;
        var hit = view.CalcHitInfo(e.Location);
        if (!hit.InRowCell || hit.Column != playbackColumn || view.GetRow(hit.RowHandle) is not HistoryRow row
            || !_playable.Contains(row.Id)) return;

        var mouse = DXMouseEventArgs.GetMouseArgs(e);
        mouse.Handled = true;
        view.FocusedRowHandle = hit.RowHandle;
        view.FocusedColumn = playbackColumn;
        view.ShowEditor();
        if (view.ActiveEditor is ButtonEdit editor) editor.PerformClick(editor.Properties.Buttons[0]);
    }

    private void View_PlaybackDoubleClick(object? sender, EventArgs e)
    {
        if (_stopping || e is not DXMouseEventArgs { Button: MouseButtons.Left } mouse) return;
        var hit = view.CalcHitInfo(mouse.Location);
        if (!hit.InRowCell || hit.Column == playbackColumn
            || view.GetRow(hit.RowHandle) is not HistoryRow { PlayerDetails.Count: > 0 }) return;

        mouse.Handled = true;
        if (!view.GetMasterRowExpanded(hit.RowHandle)) view.ExpandMasterRow(hit.RowHandle);
    }

    private async void Playback_Click(object? sender, ButtonPressedEventArgs e)
    {
        if (_stopping || _playback is null || view.GetFocusedRow() is not HistoryRow row || !_playable.Contains(row.Id)) return;
        if (_player is { } player && player.Id == row.Id)
        {
            if (!player.Playing) await StartPlayerAsync(row.Id);
            return;
        }
        ClosePlayer();
        var request = _playbackRequest;
        view.CloseEditor();
        await _playing;
        if (_stopping || request != _playbackRequest || view.LocateByValue(nameof(HistoryRow.Id), row.Id) < 0) return;
        await StartPlayerAsync(row.Id);
    }

    private async Task StartPlayerAsync(Guid callId)
    {
        var handle = view.LocateByValue(nameof(HistoryRow.Id), callId);
        if (handle < 0 || view.GetRow(handle) is not HistoryRow { PlayerDetails.Count: > 0 }) return;
        if (!view.GetMasterRowExpanded(handle)) view.ExpandMasterRow(handle);
        if (_player is not { } player || player.Id != callId || ActivePlayerView() is null)
        {
            _log?.LogWarning("Der Player konnte in der Gesprächshistorie nicht geöffnet werden.");
            return;
        }
        view.MakeRowVisible(handle);
        var request = ++_playbackRequest;
        await _readingPreview;
        await _playing;
        if (_stopping || request != _playbackRequest || !ReferenceEquals(_player, player) || player.Playing) return;
        _transport = player.StartPosition is { } startPosition ? new HistoryPlaybackTransport(startPosition) : new HistoryPlaybackTransport();
        player.StartPosition = null;
        player.ReachedEnd = false;
        player.Playing = true;
        playerTimer.Start();
        _playing = PlayRecordingAsync(callId, _transport);
        RenderPlayer();
        await _playing;
    }

    private async Task LoadRecordingPreviewAsync(PlayerRow player, IHistoryRecordingPlayback playback,
        Task previousPreview, Task previousPlayback)
    {
        using var cancellation = new CancellationTokenSource();
        _previewCancellation = cancellation;
        try
        {
            // The preview and the player both take the recording's exclusive inspection lease.
            await Task.WhenAll(previousPreview, previousPlayback);
            cancellation.Token.ThrowIfCancellationRequested();
            var preview = await playback.ReadPreviewAsync(player.Id, cancellation.Token);
            if (!_stopping && !cancellation.IsCancellationRequested && ReferenceEquals(_player, player))
            {
                _preview = preview;
                RenderPlayer();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!_stopping && !cancellation.IsCancellationRequested)
                _log?.LogWarning("Der Pegelverlauf der Aufnahme konnte nicht geladen werden.");
        }
        finally
        {
            if (ReferenceEquals(_previewCancellation, cancellation)) _previewCancellation = null;
        }
    }

    private async Task PlayRecordingAsync(Guid callId, HistoryPlaybackTransport transport)
    {
        using var cancellation = new CancellationTokenSource();
        _playbackCancellation = cancellation;
        view.CloseEditor();
        var reachedEnd = false;
        try
        {
            await _playback!.PlayAsync(callId, transport, cancellation.Token);
            reachedEnd = !cancellation.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!_stopping)
                _log?.LogWarning(error is RecordingPlaybackDeviceUnavailableException
                    ? error.Message : "Aufnahme konnte nicht abgespielt werden.", error);
        }
        finally
        {
            _playbackCancellation = null;
            if (!_stopping)
            {
                if (_player is { } player && ReferenceEquals(_transport, transport))
                {
                    playerTimer.Stop();
                    player.Playing = false;
                    player.ReachedEnd = reachedEnd;
                    RenderPlayer();
                }
            }
        }
    }

    private void ClosePlayer()
    {
        var active = _player;
        ClearPlayer();
        if (active is not null)
        {
            var handle = view.LocateByValue(nameof(HistoryRow.Id), active.Id);
            if (handle >= 0) view.SetMasterRowExpanded(handle, false);
        }
    }

    private void ClearPlayer()
    {
        _playbackRequest++;
        playerTimer.Stop();
        _draggingPosition = false;
        var active = _player;
        _player = null;
        _transport = null;
        _preview = null;
        recordingWaveform.SetLevels([]);
        if (active is not null)
        {
            active.Playing = false;
            active.StartPosition = null;
        }
        _previewCancellation?.Cancel();
        _playbackCancellation?.Cancel();
        if (_refreshPending) RequestAutomaticRefresh();
    }

    private void TogglePlayer()
    {
        if (_stopping || _player is not { } player || _transport is not { } transport) return;
        if (player.Playing)
        {
            transport.Paused = !transport.Paused;
            RenderPlayer();
        }
        else _ = StartPlayerAsync(player.Id);
    }

    private void SeekFromEditor()
    {
        if (_updatingPlayer || ActivePlayerView()?.ActiveEditor is not TrackBarControl editor) return;
        SeekPlayer(editor.Value / (double)SeekScale);
    }

    private void PlaybackPosition_BeforeShowValueToolTip(object? sender, TrackBarValueToolTipEventArgs e)
    {
        if (_updatingPlayer || !ToolTipController.DefaultController.Active
            || _player is not { } player || _transport is not { } transport
            || SeekableMedia(player, transport) is not { } media
            || (sender as TrackBarControl ?? ActivePlayerView()?.ActiveEditor as TrackBarControl) is not { } editor)
        {
            e.ShowArgs.Show = false;
            return;
        }

        var position = PositionAtFraction(media.Duration, editor.Value / (double)SeekScale);
        var timestamp = $"{DisplayTime(position)}.{position.Milliseconds:000}";
        var tooltip = new SuperToolTip();
        tooltip.Items.Add(new ToolTipItem { Text = timestamp });
        e.ShowArgs.ToolTip = timestamp;
        e.ShowArgs.SuperTip = tooltip;
        e.ShowArgs.ToolTipType = ToolTipType.SuperTip;
        e.ShowArgs.ToolTipLocation = ToolTipLocation.TopCenter;
    }

    private void Player_WaveformMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || sender is not LayoutView detail || detail != ActivePlayerView()) return;

        var hit = detail.CalcHitInfo(e.Location);
        if (!hit.InFieldValue || hit.Column?.FieldName != nameof(PlayerRow.Waveform)
            || !recordingWaveform.TryGetPosition(WaveformBounds(hit.HitRect), e.X, out var fraction)) return;

        if (SeekPlayer(fraction)) DXMouseEventArgs.GetMouseArgs(e).Handled = true;
    }

    private bool SeekPlayer(double fraction)
    {
        if (_stopping || _player is not { } player || _transport is not { } transport
            || SeekableMedia(player, transport) is not { } media) return false;

        var position = PositionAtFraction(media.Duration, fraction);
        if (player.Playing) transport.Seek(position);
        else player.StartPosition = position;
        RenderPlayer();
        return true;
    }

    private static TimeSpan PositionAtFraction(TimeSpan duration, double fraction) =>
        TimeSpan.FromTicks((long)(duration.Ticks * fraction));

    private HistoryPlaybackMedia? SeekableMedia(PlayerRow player, HistoryPlaybackTransport transport)
    {
        var media = transport.Media ?? (player.Playing ? null : _preview?.Media);
        return media is { CanSeek: true } && media.Duration > TimeSpan.Zero ? media : null;
    }

    private void OpenRecordingFolder()
    {
        if ((_transport?.Media ?? _preview?.Media)?.FilePath is not { } path) return;
        using var waiting = new UiWaitCursor(this);
        try
        {
            if (Path.GetDirectoryName(path) is not { } folder || !Directory.Exists(folder))
            {
                _log?.LogWarning("Der Aufnahmeordner ist nicht mehr verfügbar.");
                return;
            }
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            var start = File.Exists(path)
                ? new ProcessStartInfo(explorer, $"/select,\"{path}\"")
                : new ProcessStartInfo(folder);
            start.UseShellExecute = true;
            using var process = Process.Start(start);
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _log?.LogWarning("Der Aufnahmeordner konnte nicht geöffnet werden.");
        }
    }

    private void PlayerTimer_Tick(object? sender, EventArgs e) => RestorePlayerView();

    private void RestorePlayerView()
    {
        if (_stopping || _player is not { } player) return;
        var handle = view.LocateByValue(nameof(HistoryRow.Id), player.Id);
        if (handle < 0)
        {
            ClosePlayer();
            return;
        }
        if (ActivePlayerView() is null) view.ExpandMasterRow(handle);
        RenderPlayer();
    }

    private void RenderPlayer()
    {
        if (ActivePlayerView() is not { } detail || _player is not { } player || _transport is not { } transport) return;
        var media = transport.Media ?? _preview?.Media;
        var position = player.StartPosition ?? (player.ReachedEnd ? media?.Duration : null) ?? transport.Position;
        UpdateField(nameof(PlayerRow.Elapsed), DisplayTime(position));
        UpdateField(nameof(PlayerRow.Duration), media is null ? "–" : DisplayTime(media.Duration));
        recordingWaveform.SetLevels(_preview is { } preview && preview.Media == media ? preview.Levels : []);
        var action = (RepositoryItemButtonEdit)detail.Columns[nameof(PlayerRow.Action)].ColumnEdit;
        var playing = player.Playing && !transport.Paused;
        action.Buttons[0].Caption = action.Buttons[0].ToolTip = playing ? "Pause" : "Abspielen";
        action.Buttons[0].ImageOptions.SvgImage = playing ? _pauseIcon : _startIcon;
        UpdateField(nameof(PlayerRow.File), media?.FilePath is null ? "" : OpenFolderText);
        if (!_draggingPosition)
        {
            var length = media?.Duration.Ticks ?? 0;
            var progress = length > 0 ? (int)Math.Clamp(position.Ticks * (double)SeekScale / length, 0, SeekScale) : 0;
            _updatingPlayer = true;
            try
            {
                UpdateField(nameof(PlayerRow.Progress), progress);
                if (detail.ActiveEditor is TrackBarControl editor) editor.Value = progress;
            }
            finally { _updatingPlayer = false; }
        }
        detail.Columns[nameof(PlayerRow.Progress)].OptionsColumn.AllowEdit = SeekableMedia(player, transport) is not null;
        var bands = playing ? transport.ReadSpectrum() : AudioSpectrum.Silence;
        if (!bands.AsSpan().SequenceEqual(_spectrumBands.AsSpan()))
        {
            _spectrumBands = bands;
            _recordingSpectrum.SetSpectrum(bands.AsSpan());
            _spectrumImageDirty = true;
            detail.InvalidateCardField(0, detail.Columns[nameof(PlayerRow.Spectrum)]);
        }
        detail.InvalidateCard(0);

        void UpdateField(string field, object value)
        {
            var column = detail.Columns[field];
            if (!Equals(detail.GetRowCellValue(0, column), value)) detail.SetRowCellValue(0, column, value);
        }
    }

    private void Player_DrawAudio(object sender, RowCellCustomDrawEventArgs e)
    {
        if (e.Column.FieldName == nameof(PlayerRow.Waveform))
        {
            e.DefaultDraw();
            recordingWaveform.Draw(e.Cache, WaveformBounds(e.Bounds));
            e.Handled = true;
            return;
        }
        if (e.Column.FieldName != nameof(PlayerRow.Spectrum)) return;
        e.DefaultDraw();
        var size = new Size(Math.Min(LogicalToDeviceUnits(90), e.Bounds.Width - 4),
            Math.Min(LogicalToDeviceUnits(13), e.Bounds.Height - 4));
        if (size.Width <= 0 || size.Height <= 0) return;
        if (_spectrumImageDirty || _spectrumImage?.Size != size)
        {
            // DirectX can retain a texture for an Image instance. Publish a fresh bitmap when the bands change.
            var frame = new Bitmap(size.Width, size.Height);
            try
            {
                _recordingSpectrum.Size = size;
                _recordingSpectrum.DrawToBitmap(frame, new Rectangle(Point.Empty, size));
                frame.MakeTransparent(Color.Magenta);
            }
            catch
            {
                frame.Dispose();
                throw;
            }
            _spectrumImage?.Dispose();
            _spectrumImage = frame;
            _spectrumImageDirty = false;
        }
        e.Cache.DrawImage(_spectrumImage, e.Bounds.X + 2, e.Bounds.Y + (e.Bounds.Height - size.Height) / 2);
        e.Handled = true;
    }

    private Rectangle WaveformBounds(Rectangle cellBounds) =>
        Rectangle.Inflate(cellBounds, -LogicalToDeviceUnits(4), -LogicalToDeviceUnits(2));

    private static string DisplayTime(TimeSpan time) => $"{(int)time.TotalMinutes:00}:{time.Seconds:00}";

    private sealed class PlayerRow(Guid id)
    {
        public Guid Id { get; } = id;
        public bool Playing { get; set; }
        public bool ReachedEnd { get; set; }
        public TimeSpan? StartPosition { get; set; }
        public string Action => "";
        public string Close => "";
        public string File { get; set; } = "";
        public string Spectrum => "";
        public string Waveform => "";
        public string Elapsed { get; set; } = "00:00";
        public string Duration { get; set; } = "–";
        public int Progress { get; set; }
    }
}
