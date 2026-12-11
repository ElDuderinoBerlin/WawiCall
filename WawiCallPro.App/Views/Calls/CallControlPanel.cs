using System.ComponentModel;
using DevExpress.XtraEditors;
using WawiCallPro.App.Hosting;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.App.Views;

/// <summary>Commands belong to one stable call ID; only observed service states enable subsequent actions.</summary>
public partial class CallControlPanel : XtraUserControl
{
    private ITelephonyService? _telephony;
    private CallSnapshot? _call;
    private readonly PageOperation _operation;
    private readonly PageOperation _recordingOperation;
    private readonly PageOperation _dtmfOperation;
    private readonly PageOperation _audioOperation;
    private readonly Queue<(char Digit, Guid? Participant, bool LocalOnly)> _dtmfQueue = new();
    private bool _enteringConsultationNumber;
    private bool _recordingBusy;
    private bool _confirmingRecording;
    private readonly Func<bool> _confirmRecordingConsent;
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<bool>? RecordingConsentRequired { get; set; }
    private LiveRecordingState _displayedRecordingState;
    private LiveRecordingFailure? _displayedRecordingFailure;
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _stopTask;
    private bool _busy;
    private bool _disposed;
    private bool _arrangingControls;
    private readonly SimpleButton[] _dtmfButtons = [];

    public CallControlPanel() : this(null) { }

    public override Size GetPreferredSize(Size proposedSize) =>
        layout.GetPreferredSize(new Size(proposedSize.Width, 0));

    internal CallControlPanel(Func<bool>? confirmRecordingConsent)
    {
        InitializeComponent();
        consultationNumber.Properties.DataSource = _numberChoices;
        _confirmRecordingConsent = confirmRecordingConsent ?? ConfirmRecordingConsent;
        _dtmfButtons = [dtmfOne, dtmfTwo, dtmfThree, dtmfFour, dtmfFive, dtmfSix,
            dtmfSeven, dtmfEight, dtmfNine, dtmfStar, dtmfZero, dtmfHash];
        UiButtonSizing.Attach(this);
        UiButtonSizing.Apply(answerButton, endButton, holdButton, recordingButton, muteMicrophone);
        UiButtonSizing.Apply(consultationButton, cancelConsultationNumber, mergeConferenceButton);
        UiButtonSizing.Apply(removeFirstParticipant, removeSecondParticipant);
        UiButtonSizing.Apply(_dtmfButtons);
        _operation = new(this, statusLabel);
        _recordingOperation = new(this, recordingStatus);
        _dtmfOperation = new(message => dtmfStatus.Text = message, this, showWaiting: false);
        _audioOperation = new(this, statusLabel);
        UpdateButtons();
    }

    internal void Bind(ITelephonyService? telephony, CallSnapshot call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (_busy || _audioOperation.IsRunning || _stopTask is not null) throw new InvalidOperationException("Call controls are busy or stopping.");
        if (_telephony is not null) _telephony.CallChanged -= Call_Changed;
        if (_telephony is ILiveCallRecordingService previous) previous.RecordingChanged -= Recording_Changed;
        _telephony = telephony; _call = call;
        if (_telephony is not null) _telephony.CallChanged += Call_Changed;
        if (_telephony is ILiveCallRecordingService recordings) recordings.RecordingChanged += Recording_Changed;
        ShowStatus(); UpdateButtons();
    }

    internal void Observe(CallSnapshot call)
    {
        if (_disposed || _stopTask is not null || _call is null || call.Id != _call.Id || call.Revision < _call.Revision) return;
        if (IsEnded(_call) && !IsEnded(call)) return;
        _call = call;
        ShowStatus(); UpdateButtons();
    }

    private static bool IsEnded(CallSnapshot call) => call.State is CallState.Ended or CallState.Failed;
    private bool IsIncomingRinging => _call is { Direction: CallDirection.Incoming, State: CallState.Ringing };
    private void ShowStatus()
    {
        statusLabel.Text = _telephony is null ? "Telefonie nicht verfügbar." : _call?.State switch
        {
            CallState.Created => "Neues Gespräch", CallState.Dialing => "Rufaufbau …", CallState.Ringing => "Klingelt",
            CallState.Connected => "Verbunden", CallState.Held => "Gespräch wird gehalten",
            CallState.Ended => "Gespräch beendet", CallState.Failed => "Gespräch fehlgeschlagen", _ => "Kein Gespräch"
        };
    }
    private void UpdateButtons()
    {
        if (_disposed) return;
        var available = !_busy && _stopTask is null && !_lifetime.IsCancellationRequested && _telephony is not null && _call is not null && !IsEnded(_call);
        endButton.Text = IsIncomingRinging ? "Ablehnen" : ConferenceActive ? "Konferenz beenden" : "Auflegen";
        endButton.Enabled = available && (IsIncomingRinging || _call!.Direction == CallDirection.Outgoing
            || _call.State is CallState.Connected or CallState.Held);
        holdButton.Text = _call?.State == CallState.Held ? "Fortsetzen" : "Halten";
        holdButton.Enabled = available && (_call!.State is CallState.Connected or CallState.Held) && ConsultationCallId is null;
        UpdateConsultation();
        if (!CanSendDtmf)
        {
            _dtmfQueue.Clear();
            dtmfStatus.Text = "";
        }
        UpdateKeypad();
        UpdateRecording();
        UpdateAudio();
    }

    private void Layout_Controls(object? sender, LayoutEventArgs e)
    {
        if (!IsHandleCreated || _disposed || _arrangingControls || _dtmfButtons.Length == 0) return;
        const int keysPerRow = 3;
        const int audioColumns = 6;
        const int rowsAboveKeypad = 6;
        var margin = endButton.Margin;
        var meterMargin = new Padding(margin.Left, LogicalToDeviceUnits(2), margin.Right, LogicalToDeviceUnits(2));
        var keyWidth = dtmfOne.MinimumSize.Width + margin.Horizontal;
        var actionTextWidth = Math.Max(TextRenderer.MeasureText("Aufnahme wiederholen", recordingButton.Font).Width,
            TextRenderer.MeasureText("Teilnehmer hinzufügen", answerButton.Font).Width);
        var coveredWidth = Math.Max(actionTextWidth + recordingButton.Padding.Horizontal, recordingButton.MinimumSize.Width)
            + margin.Horizontal;
        var audioSlot = Math.Max(keyWidth, (coveredWidth + keysPerRow - 1) / keysPerRow);
        var gap = LogicalToDeviceUnits(12);
        var available = layout.ClientSize.Width - layout.Padding.Horizontal;
        var sideBySide = audioColumns * audioSlot + keysPerRow * keyWidth + gap <= available;
        var keyColumn = sideBySide ? audioColumns : 0;
        var numberRow = sideBySide ? 0 : rowsAboveKeypad;
        var keyRow = numberRow + (_enteringConsultationNumber ? 1 : 0);
        var keypadMoved = layout.GetRow(dtmfOne) != keyRow;

        _arrangingControls = true;
        layout.SuspendLayout();
        try
        {
            if (_enteringConsultationNumber)
            {
                var numberCell = new TableLayoutPanelCellPosition(keyColumn, numberRow);
                var numberMargin = new Padding(margin.Left + (sideBySide ? gap : 0), margin.Top, margin.Right, margin.Bottom);
                var numberWidth = TextRenderer.MeasureText("+491234567890123", consultationNumber.Font).Width + LogicalToDeviceUnits(30);
                var numberSize = new Size(numberWidth, 0);
                if (layout.GetCellPosition(consultationNumber) != numberCell) layout.SetCellPosition(consultationNumber, numberCell);
                if (layout.GetColumnSpan(consultationNumber) != (sideBySide ? 4 : 6))
                    layout.SetColumnSpan(consultationNumber, sideBySide ? 4 : 6);
                if (consultationNumber.Margin != numberMargin) consultationNumber.Margin = numberMargin;
                if (consultationNumber.MaximumSize != numberSize) consultationNumber.MaximumSize = numberSize;
            }
            var targetWidth = TextRenderer.MeasureText("Zweites Gespräch · +491234567890123", dtmfTarget.Font).Width
                + LogicalToDeviceUnits(30);
            var usableTargetWidth = Math.Min(targetWidth, Math.Max(0, available - keysPerRow * audioSlot - dtmfTarget.Margin.Horizontal));
            if (dtmfTarget.Width != usableTargetWidth) dtmfTarget.Width = usableTargetWidth;
            for (var column = 0; column < audioColumns + keysPerRow; column++)
            {
                var width = column < audioColumns ? audioSlot :
                    sideBySide ? keyWidth + (column == audioColumns ? gap : 0) : 0;
                var style = layout.ColumnStyles[column];
                if (style.SizeType != SizeType.Absolute) style.SizeType = SizeType.Absolute;
                if (style.Width != width) style.Width = width;
            }
            for (var index = 0; index < _dtmfButtons.Length; index++)
            {
                var button = _dtmfButtons[index];
                var cell = new TableLayoutPanelCellPosition(keyColumn + index % keysPerRow, keyRow + index / keysPerRow);
                if (!layout.GetCellPosition(button).Equals(cell)) layout.SetCellPosition(button, cell);
                var inset = sideBySide && index % keysPerRow == 0
                    ? new Padding(margin.Left + gap, margin.Top, margin.Right, margin.Bottom) : margin;
                if (button.Margin != inset) button.Margin = inset;
                var anchor = sideBySide ? AnchorStyles.Left | AnchorStyles.Right : AnchorStyles.Left;
                if (button.Dock != DockStyle.None) button.Dock = DockStyle.None;
                if (button.Anchor != anchor) button.Anchor = anchor;
            }
            if (volumeLabel.Margin != meterMargin) volumeLabel.Margin = meterMargin;
            if (microphoneLabel.Margin != meterMargin) microphoneLabel.Margin = meterMargin;
            if (microphonePeak.Margin != meterMargin) microphonePeak.Margin = meterMargin;
            if (playbackPeak.Margin != meterMargin) playbackPeak.Margin = meterMargin;
            if (conversationVolume.Margin != meterMargin) conversationVolume.Margin = meterMargin;
            if (microphoneVolume.Margin != meterMargin) microphoneVolume.Margin = meterMargin;
            if (conversationVolume.Height != endButton.Height) conversationVolume.Height = endButton.Height;
            if (microphoneVolume.Height != endButton.Height) microphoneVolume.Height = endButton.Height;
        }
        finally
        {
            try { layout.ResumeLayout(true); }
            finally { _arrangingControls = false; }
        }
        if (keypadMoved) Parent?.PerformLayout(this, nameof(PreferredSize));
    }

    private bool CanSendDtmf => !_disposed && _stopTask is null && !_lifetime.IsCancellationRequested
        && _telephony is not null && _call is { } call && !IsEnded(call)
        && (ConferenceActive ? dtmfTarget.SelectedItem is ConferenceTarget : call.State == CallState.Connected);

    private void UpdateKeypad()
    {
        foreach (var button in _dtmfButtons)
        {
            button.Enabled = _enteringConsultationNumber ? consultationNumber.Enabled : CanSendDtmf;
            button.ToolTip = _enteringConsultationNumber ? "Ziffer zur Rückrufnummer hinzufügen." : "Tonwahl senden.";
        }
    }

    private async void DtmfButton_Click(object? sender, EventArgs e)
    {
        if (sender is SimpleButton { Text.Length: 1 } button) await EnterKeypadDigitAsync(button.Text[0]);
    }

    private async void DtmfButton_KeyPress(object? sender, KeyPressEventArgs e)
    {
        var digit = char.ToUpperInvariant(e.KeyChar);
        if (!"0123456789*#ABCD".Contains(digit)) return;
        e.Handled = true;
        await EnterKeypadDigitAsync(digit);
    }

    private Task EnterKeypadDigitAsync(char digit)
    {
        if (!_enteringConsultationNumber) return SendDtmfAsync(digit);
        if (!consultationNumber.Enabled || !"0123456789*#".Contains(digit)
            || consultationNumber.Text.Length >= consultationNumber.Properties.MaxLength)
            return Task.CompletedTask;
        var number = consultationNumber.Text + digit;
        EnsureEditableNumber(number);
        consultationNumber.EditValue = number;
        return SendDtmfAsync(digit, localOnly: true);
    }

    internal Task SendDtmfAsync(char digit) => SendDtmfAsync(digit, localOnly: false);

    private Task SendDtmfAsync(char digit, bool localOnly)
    {
        if (!CanSendDtmf || (!localOnly && _enteringConsultationNumber)
            || _dtmfQueue.Count >= 32 || !"0123456789*#ABCD".Contains(digit))
            return Task.CompletedTask;
        _dtmfQueue.Enqueue((digit, (dtmfTarget.SelectedItem as ConferenceTarget)?.Id, localOnly));
        if (_dtmfOperation.IsRunning) return Task.CompletedTask;
        var callId = _call!.Id;
        var service = _telephony!;
        return _dtmfOperation.RunAsync(async token =>
        {
            try
            {
                while (_call is { } call && call.Id == callId && !IsEnded(call) && _dtmfQueue.TryDequeue(out var next))
                {
                    if (next.LocalOnly)
                    {
                        if (_enteringConsultationNumber && service is IConversationAudioService audio)
                            await audio.PlayDialPadToneAsync(callId, next.Digit, token);
                    }
                    else if (next.Participant is { } participant && service is ICallConferenceService conference)
                        await conference.SendConferenceDtmfAsync(callId, participant, next.Digit, token);
                    else
                        await service.SendDtmfAsync(callId, next.Digit, token);
                }
                dtmfStatus.Text = "";
            }
            finally { _dtmfQueue.Clear(); }
        });
    }
    private void UpdateRecording()
    {
        if (_disposed) return;
        var recordings = _telephony as ILiveCallRecordingService;
        var snapshot = _call is null ? null : recordings?.GetRecording(_call.Id);
        var state = snapshot?.State ?? LiveRecordingState.Idle;
        // The SIP runtime publishes the ended call before it finishes writing the recording.
        if (recordings is not null && _lifetime.IsCancellationRequested
            && (_call is null || !IsEnded(_call) || state is not (LiveRecordingState.Starting or LiveRecordingState.Recording or LiveRecordingState.Stopping)))
            recordings.RecordingChanged -= Recording_Changed;
        _displayedRecordingState = state;
        _displayedRecordingFailure = snapshot?.Failure;
        recordingButton.Text = state switch
        {
            LiveRecordingState.Starting => "Aufnahme abbrechen",
            LiveRecordingState.Recording => "Aufnahme stoppen",
            LiveRecordingState.Failed => "Aufnahme wiederholen",
            _ => "Aufnahme starten"
        };
        recordingButton.Enabled = !_recordingBusy && !ConferenceActive && _stopTask is null && recordings is not null
            && (_call?.State == CallState.Connected && state is LiveRecordingState.Idle or LiveRecordingState.Completed or LiveRecordingState.Failed
                || _call?.State is CallState.Connected or CallState.Held && state is LiveRecordingState.Starting or LiveRecordingState.Recording);
        recordingStatus.Text = recordings is null ? "Aufnahme nicht verfügbar." : state switch
        {
            LiveRecordingState.Starting or LiveRecordingState.Recording when _call is { } ended && IsEnded(ended)
                => "Aufnahme wird abgeschlossen …",
            LiveRecordingState.Starting => "Aufnahme wird vorbereitet …",
            LiveRecordingState.Recording => "Aufnahme läuft · beide Gesprächsseiten",
            LiveRecordingState.Stopping => "Aufnahme wird abgeschlossen …",
            LiveRecordingState.Completed => "Aufnahme gespeichert.",
            LiveRecordingState.NotSaved => "Aufnahme beim Gesprächsende nicht gespeichert.",
            LiveRecordingState.Failed => WawiCallPro.Utilities.Operations.LiveRecordingMessages.Failure(snapshot?.Failure),
            _ => "Keine Aufnahme"
        };
        recordingButton.ToolTip = recordingStatus.Text;
    }
    private async void Recording_Changed(object? sender, LiveRecordingChangedEventArgs e)
    {
        if (_disposed || !IsHandleCreated || _call?.Id != e.Snapshot.CallId) return;
        try { await InvokeAsync(UpdateRecording, CancellationToken.None); }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }
    private async void Recording_Click(object? sender, EventArgs e) => await ToggleRecordingAsync();
    internal Task ToggleRecordingAsync()
    {
        if (_disposed || _confirmingRecording || !recordingButton.Enabled || _call is null
            || _telephony is not ILiveCallRecordingService recordings)
            return Task.CompletedTask;
        var id = _call.Id;
        var stop = _displayedRecordingState is LiveRecordingState.Starting or LiveRecordingState.Recording;
        if (!stop && RecordingConsentRequired?.Invoke() == true)
        {
            _confirmingRecording = true;
            try { if (!_confirmRecordingConsent()) return Task.CompletedTask; }
            finally { _confirmingRecording = false; }

            if (_disposed || _stopTask is not null || _call is not { State: CallState.Connected } currentCall
                || currentCall.Id != id || !ReferenceEquals(_telephony, recordings) || !recordingButton.Enabled)
                return Task.CompletedTask;
        }

        return _recordingOperation.RunAsync(async token =>
        {
            _recordingBusy = true; recordingButton.Enabled = false;
            try
            {
                var current = recordings.GetRecording(id).State;
                if (stop && current is (LiveRecordingState.Starting or LiveRecordingState.Recording))
                    await recordings.StopLiveRecordingAsync(id, token);
                else if (!stop && current is (LiveRecordingState.Idle or LiveRecordingState.Completed or LiveRecordingState.Failed))
                    await recordings.StartLiveRecordingAsync(id, token);
            }
            finally { _recordingBusy = false; UpdateRecording(); }
        });
    }
    private bool ConfirmRecordingConsent() => XtraMessageBox.Show(this,
        "Das unbefugte Aufnehmen nichtöffentlich gesprochener Worte kann nach § 201 Abs. 1 StGB "
        + "(Verletzung der Vertraulichkeit des Wortes) strafbar sein.\n\n"
        + "Haben alle Gesprächsteilnehmer der Aufnahme zugestimmt?",
        "Gesprächsaufnahme bestätigen", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
        MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private async void Call_Changed(object? sender, CallChangedEventArgs e)
    {
        if (_disposed || _stopTask is not null || !IsHandleCreated) return;
        try { await InvokeAsync(() =>
        {
            if (_call?.Id == e.Call.Id) Observe(e.Call);
            else if (_telephony is ICallConsultationService consultation && consultation.IsConsultationCall(e.Call.Id))
                UpdateButtons();
        }, _lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }
    private async Task CommandAsync(Func<ITelephonyService, Guid, CancellationToken, Task> command)
    {
        if (_disposed || _busy || _stopTask is not null || _call is null || IsEnded(_call) || _telephony is null) return;
        var id = _call.Id;
        await _operation.RunAsync(async token =>
        {
            _busy = true; UpdateButtons();
            try
            {
                await command(_telephony, id, token);
                if (_disposed || _lifetime.IsCancellationRequested) return;
                if (_telephony.GetCalls().FirstOrDefault(call => call.Id == id) is { } observed) Observe(observed);
                ShowStatus();
            }
            finally { _busy = false; UpdateButtons(); }
        });
    }
    private async void Answer_Click(object? sender, EventArgs e)
    {
        if (IsIncomingRinging) await CommandAsync((service, id, token) => service.AnswerAsync(id, token));
        else if (answerButton.Enabled) Consultation_Click(sender, e);
    }
    private async void End_Click(object? sender, EventArgs e)
    {
        if (!endButton.Enabled) return;
        if (IsIncomingRinging) await CommandAsync((service, id, token) => service.RejectAsync(id, token));
        else if (ConferenceActive) await CommandAsync((service, id, token) => ((ICallConferenceService)service).EndConferenceAsync(id, token));
        else await CommandAsync((service, id, token) => service.HangUpAsync(id, token));
    }
    private async void Hold_Click(object? sender, EventArgs e)
    {
        if (!holdButton.Enabled) return;
        if (_call?.State == CallState.Held) await CommandAsync((service, id, token) => service.ResumeAsync(id, token));
        else if (_call?.State == CallState.Connected) await CommandAsync((service, id, token) => service.HoldAsync(id, token));
    }

    private Guid? ConsultationCallId => _call is { } call
        ? (_telephony as ICallConsultationService)?.GetConsultationCallId(call.Id) : null;

    private bool ConferenceActive => _call is { } call && _telephony is ICallConferenceService conference
        && conference.IsConferenceActive(call.Id);

    private void UpdateConsultation()
    {
        var supported = _telephony is ICallConsultationService { SupportsConsultation: true };
        var secondId = ConsultationCallId;
        var active = supported && _call is { } primary && !IsEnded(primary)
            && (secondId.HasValue || primary.State == CallState.Connected);
        var merged = ConferenceActive;
        if (!active || secondId.HasValue) _enteringConsultationNumber = false;
        var canAdd = active && !secondId.HasValue && !_enteringConsultationNumber;
        answerButton.Text = canAdd ? "Teilnehmer hinzufügen" : "Annehmen";
        answerButton.ToolTip = canAdd ? "Rückrufnummer mit dem Tastenfeld eingeben." : "Den eingehenden Anruf verbinden.";
        answerButton.Visible = IsIncomingRinging || canAdd;
        answerButton.Enabled = (IsIncomingRinging || canAdd) && _telephony is not null
            && !_busy && _stopTask is null && !_lifetime.IsCancellationRequested;
        consultationNumber.Visible = active && _enteringConsultationNumber;
        cancelConsultationNumber.Visible = consultationNumber.Visible;
        consultationButton.Visible = active && !merged && !canAdd;
        consultationNumber.Enabled = active && _enteringConsultationNumber && !_busy && _stopTask is null;
        cancelConsultationNumber.Enabled = consultationNumber.Enabled;
        consultationButton.Enabled = active && !_busy && _stopTask is null
            && (!_enteringConsultationNumber || !string.IsNullOrWhiteSpace(consultationNumber.Text));
        consultationButton.Text = secondId.HasValue ? "Rückruf beenden" :
            _enteringConsultationNumber ? "Anrufen" : "Teilnehmer hinzufügen";
        consultationButton.ToolTip = secondId.HasValue
            ? "Zweites Gespräch beenden und das erste Gespräch fortsetzen."
            : _enteringConsultationNumber ? "Das erste Gespräch halten und die eingegebene Nummer anrufen."
                : "Rückrufnummer mit dem Tastenfeld eingeben.";
        var second = secondId is { } id ? _telephony?.GetCalls().FirstOrDefault(call => call.Id == id) : null;
        UpdateConferenceParticipants(second, merged);
        mergeConferenceButton.Visible = active && !merged && second?.State == CallState.Connected
            && _telephony is ICallConferenceService { SupportsConference: true };
        mergeConferenceButton.Enabled = !_busy && _stopTask is null;
        consultationStatus.Text = merged ? "Dreierkonferenz verbunden" : second?.State switch
        {
            CallState.Connected => "Zweites Gespräch verbunden",
            CallState.Ringing => "Zweiter Teilnehmer wird gerufen",
            _ when secondId.HasValue => "Zweites Gespräch wird aufgebaut …",
            _ => ""
        };
        consultationStatus.Visible = _externalStatus is null && consultationStatus.Text.Length > 0;
    }

    private async void MergeConference_Click(object? sender, EventArgs e)
    {
        if (!mergeConferenceButton.Visible || !mergeConferenceButton.Enabled) return;
        await CommandAsync((service, id, token) => service is ICallConferenceService conference
            ? conference.MergeConsultationAsync(id, token) : Task.CompletedTask);
    }

    private void ConsultationNumber_TextChanged(object? sender, EventArgs e) => UpdateConsultation();

    private void CancelConsultationNumber_Click(object? sender, EventArgs e)
    {
        _enteringConsultationNumber = false;
        _dtmfQueue.Clear();
        consultationNumber.EditValue = null;
        UpdateButtons();
        answerButton.Focus();
    }

    private void ConsultationNumber_KeyDown(object? sender, KeyEventArgs e)
    {
        if (consultationNumber.IsPopupOpen) return;
        if (e.KeyCode == Keys.Enter && consultationButton.Enabled)
            consultationButton.PerformClick();
        else if (e.KeyCode == Keys.Escape)
            CancelConsultationNumber_Click(sender, EventArgs.Empty);
        else return;
        e.SuppressKeyPress = true;
    }

    private async void Consultation_Click(object? sender, EventArgs e)
    {
        if (!consultationButton.Enabled) return;
        var destination = consultationNumber.Text.Trim();
        var returning = ConsultationCallId.HasValue;
        if (!returning && !_enteringConsultationNumber)
        {
            _enteringConsultationNumber = true;
            _dtmfQueue.Clear();
            LoadNumberChoices();
            UpdateButtons();
            consultationNumber.Focus();
            return;
        }
        await CommandAsync(async (service, id, token) =>
        {
            if (service is not ICallConsultationService consultation) return;
            if (returning) await consultation.CancelConsultationAsync(id, token);
            else
            {
                await consultation.StartConsultationAsync(id, destination, token);
                RememberConsultationNumber(destination);
                consultationNumber.EditValue = null;
            }
        });
    }

    internal bool TryCallShortcut(Keys key, bool canExecute)
    {
        if (key == (Keys.Alt | Keys.A) && !IsIncomingRinging) return true;
        var button = key switch
        {
            Keys.Alt | Keys.A => answerButton,
            Keys.Alt | Keys.H => holdButton,
            Keys.Alt | Keys.B when IsIncomingRinging => endButton,
            Keys.Alt | Keys.L when _call?.State is CallState.Connected or CallState.Held => endButton,
            Keys.Alt | Keys.R => recordingButton,
            _ => null
        };
        if (button is null) return key is (Keys.Alt | Keys.B) or (Keys.Alt | Keys.L);
        if (canExecute && button.Enabled) button.PerformClick();
        return true;
    }

    private Action<string>? _externalStatus;

    internal string CompactStatusText
    {
        get
        {
            if (_call is null) return "";
            var call = _telephony is null ? "Telefonie nicht verfügbar" : _call.State switch
            {
                CallState.Created => "Neuer Anruf",
                CallState.Dialing => "Rufaufbau",
                CallState.Ringing => "Klingelt",
                CallState.Connected => "Verbunden",
                CallState.Held => "Gehalten",
                CallState.Ended => "Beendet",
                CallState.Failed => "Fehlgeschlagen",
                _ => ""
            };
            var recording = _displayedRecordingState switch
            {
                LiveRecordingState.Starting => "Aufnahme startet",
                LiveRecordingState.Recording => "Aufnahme läuft",
                LiveRecordingState.Stopping => "Speichert Aufnahme",
                LiveRecordingState.Completed => "Aufnahme gespeichert",
                LiveRecordingState.NotSaved => "Aufnahme nicht gespeichert",
                LiveRecordingState.Failed when _displayedRecordingFailure == LiveRecordingFailure.SignalMissing => "Aufnahme: Audiosignal fehlt",
                LiveRecordingState.Failed => "Aufnahmefehler",
                _ => ""
            };
            return string.Join(" · ", new[] { call, recording, dtmfStatus.Text, consultationStatus.Text }.Where(text => text.Length > 0));
        }
    }

    internal void UseStatusBar(Action<string> display)
    {
        var alreadyAttached = _externalStatus is not null;
        _externalStatus = display;
        if (!alreadyAttached)
        {
            foreach (var label in new[] { statusLabel, recordingStatus, dtmfStatus, consultationStatus })
            {
                label.Visible = false;
                layout.Controls.Remove(label);
                label.TextChanged += (_, _) => PublishExternalStatus();
            }
        }
        PublishExternalStatus();
    }

    private void PublishExternalStatus()
    {
        if (_externalStatus is null) return;
        var parts = new[] { statusLabel.Text, recordingStatus.Text, dtmfStatus.Text, consultationStatus.Text };
        _externalStatus(string.Join(" · ", parts.Where(text => !string.IsNullOrWhiteSpace(text))));
    }

    internal Task StopAsync() => _stopTask ??= StopCoreAsync();
    private async Task StopCoreAsync()
    {
        if (_telephony is not null) _telephony.CallChanged -= Call_Changed;
        await _lifetime.CancelAsync();
        UpdateButtons();
        await Task.WhenAll(_operation.StopAsync(), _recordingOperation.StopAsync(), _dtmfOperation.StopAsync(), _audioOperation.StopAsync());
    }
    private void DisposePage()
    {
        if (_disposed) return;
        _disposed = true;
        if (_telephony is not null) _telephony.CallChanged -= Call_Changed;
        if (_telephony is ILiveCallRecordingService recordings) recordings.RecordingChanged -= Recording_Changed;
        _lifetime.Cancel(); _lifetime.Dispose(); _operation.Dispose();
        _recordingOperation.Dispose();
        _dtmfOperation.Dispose();
        _audioOperation.Dispose();
        if (_externalStatus is not null)
        {
            statusLabel.Dispose();
            recordingStatus.Dispose();
            dtmfStatus.Dispose();
            consultationStatus.Dispose();
        }
    }
}
