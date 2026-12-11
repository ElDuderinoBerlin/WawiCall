using System.Collections.Immutable;
using DevExpress.XtraEditors;
using Microsoft.Extensions.DependencyInjection;
using Quantarix.DevExpressExtensions.Controls;
using WawiCallPro.App.Diagnostics;
using WawiCallPro.App.Hosting;
using WawiCallPro.App.Views;
using WawiCallPro.Interfaces.Audio;
using WawiCallPro.Interfaces.Companies;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.App.Tests;

public sealed partial class AppShellTests
{
    [TestMethod]
    public Task GlobalMuteShortcutOnlyChangesTheConnectedCall()
    {
        var call = CommandCall() with { Direction = CallDirection.Incoming };
        var phone = new CallAudioDouble(call with { State = CallState.Ended });
        return WithWorkspace(async (workspace, services, _) =>
        {
            using var main = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            main.PrepareForBackgroundRun();
            main.Show();
            await main.PendingCallUpdates;
            await main.ObserveCallAsync(call with { State = CallState.Connected, Revision = call.Revision + 1 });
            main.ExecuteHotkey(AppHotkeyAction.ToggleMicrophoneMute, IntPtr.Zero);
            Assert.IsTrue(phone.Audio.MicrophoneMuted);
            var dialog = main.PhoneWindows<FrmCallerLookup>().Single();
            Assert.AreEqual("Stumm aufheben", Field<SimpleButton>(Field<CallControlPanel>(dialog, "callControls"), "muteMicrophone").Text);
            await main.ObserveCallAsync(call with { State = CallState.Held, Revision = call.Revision + 2 });
            main.ExecuteHotkey(AppHotkeyAction.ToggleMicrophoneMute, IntPtr.Zero);
            Assert.IsTrue(phone.Audio.MicrophoneMuted);
            await main.PrepareToCloseAsync();
        }, phone);
    }

    [TestMethod]
    public Task AudioMeterShowsTheCurrentLevelByDefaultAndKeepsHistoryOnlyInRollingMode() => RunStaAsync(() =>
    {
        using var meter = new AudioLevelMeter { Size = new(128, 16) };
        Assert.AreEqual(AudioLevelMeterRenderMode.Static, meter.RenderMode);
        var silence = RenderPixels();

        meter.Position = 50;
        var halfLevel = RenderPixels();
        Assert.IsFalse(silence.SequenceEqual(halfLevel));
        meter.Position = 100;
        meter.Position = 50;
        CollectionAssert.AreEqual(halfLevel, RenderPixels());
        meter.Position = 0;
        CollectionAssert.AreEqual(silence, RenderPixels());

        meter.RenderMode = AudioLevelMeterRenderMode.Rolling;
        meter.Position = 100;
        meter.Position = 0;
        Assert.IsFalse(silence.SequenceEqual(RenderPixels()));
        meter.Clear();
        CollectionAssert.AreEqual(silence, RenderPixels());

        meter.RenderMode = AudioLevelMeterRenderMode.Static;
        meter.SetSpectrum([0, 0, 0, 0]);
        var silentSpectrum = RenderPixels();
        meter.SetSpectrum([80, 0, 0, 0]);
        var lowerBand = RenderPixels();
        Assert.IsFalse(silentSpectrum.SequenceEqual(lowerBand));
        meter.Position = 100;
        CollectionAssert.AreEqual(lowerBand, RenderPixels());
        meter.SetSpectrum([0, 0, 0, 80]);
        Assert.IsFalse(lowerBand.SequenceEqual(RenderPixels()));
        meter.Clear();
        CollectionAssert.AreEqual(silentSpectrum, RenderPixels());
        return Task.CompletedTask;

        int[] RenderPixels()
        {
            using var bitmap = new Bitmap(meter.Width, meter.Height);
            meter.DrawToBitmap(bitmap, new Rectangle(Point.Empty, meter.Size));
            return Enumerable.Range(0, bitmap.Width * bitmap.Height)
                .Select(index => bitmap.GetPixel(index % bitmap.Width, index / bitmap.Width).ToArgb()).ToArray();
        }
    });

    [TestMethod]
    public Task CallAudioControlsUseTheActiveCallAndRenderInBothHosts() => RunStaAsync(async () =>
    {
        AppUiStartup.Apply();
        var output = Path.Combine(RenderOutput(), "call-audio");
        Directory.CreateDirectory(output);
        var originalFont = WindowsFormsSettings.DefaultFont;
        var originalAppearance = DevExpress.Utils.AppearanceObject.DefaultFont;
        var look = DevExpress.LookAndFeel.UserLookAndFeel.Default;
        var originalSkin = look.ActiveSkinName;
        var originalPalette = look.ActiveSvgPaletteName;
        try
        {
            foreach (var (fontSize, scale, width, height, skin) in new[]
                { (10F, 1F, 1120, 550, "Basic"), (16F, 1F, 650, 690, "Office 2019 Black"), (10F, 1.5F, 780, 630, "Basic") })
            {
                if (skin == "Basic") look.SetSkinStyle(skin, "Blue Dark"); else look.SetSkinStyle(skin);
                using var font = new Font("Segoe UI", fontSize);
                WindowsFormsSettings.DefaultFont = DevExpress.Utils.AppearanceObject.DefaultFont = font;
                using var dialog = new FrmCallerLookup { Font = font, ClientSize = new Size(width, height) };
                dialog.PrepareForBackgroundRun();
                var call = CommandCall() with { State = CallState.Connected };
                var service = new CallAudioDouble(call);
                service.SupportsConsultation = true;
                dialog.BindCall(call, (_, _) => Task.CompletedTask);
                var panel = Field<CallControlPanel>(dialog, "callControls");
                panel.Bind(service, call);
                dialog.Show();
                dialog.ClientSize = new(width, height);
                using var detailsHost = new FrmCallerLookup { Font = font, Text = "Gesprächsdetails" };
                detailsHost.PrepareForBackgroundRun();
                using var callerLayout = detailsHost.Controls[0];
                detailsHost.Controls.Remove(callerLayout);
                using var details = new CallDetailsPage { Font = font, Dock = DockStyle.Fill };
                detailsHost.Controls.Add(details);
                details.BringToFront();
                var detailsPanel = Field<CallControlPanel>(details, "callControls");
                detailsPanel.Bind(service, call);
                detailsHost.Show();
                detailsHost.MinimumSize = Size.Empty;
                detailsHost.ClientSize = new(width, height);
                if (scale != 1F) { dialog.Scale(new SizeF(scale, scale)); detailsHost.Scale(new SizeF(scale, scale)); }
                details.PerformLayout(); dialog.PerformLayout();
                Assert.IsFalse(detailsPanel.Visible);
                Assert.IsFalse(Field<LabelControl>(details, "callLabel").Visible);
                var answer = Field<SimpleButton>(panel, "answerButton");
                var end = Field<SimpleButton>(panel, "endButton");
                var hold = Field<SimpleButton>(panel, "holdButton");
                var record = Field<SimpleButton>(panel, "recordingButton");
                var slider = Field<TrackBarControl>(panel, "conversationVolume");
                var microphoneSlider = Field<TrackBarControl>(panel, "microphoneVolume");
                var label = Field<LabelControl>(panel, "volumeLabel");
                var microphoneLabel = Field<LabelControl>(panel, "microphoneLabel");
                var muteButton = Field<SimpleButton>(panel, "muteMicrophone");
                var keypad = Field<SimpleButton>(panel, "dtmfOne");
                var table = Field<TableLayoutPanel>(panel, "layout");
                foreach (var control in table.Controls.Cast<Control>().Where(control => control.Visible))
                    Assert.IsTrue(table.ClientRectangle.Contains(control.Bounds), $"Clipped {control.Name}: {control.Bounds}");
                var microphone = Field<Quantarix.DevExpressExtensions.Controls.AudioLevelMeter>(panel, "microphonePeak");
                var playback = Field<Quantarix.DevExpressExtensions.Controls.AudioLevelMeter>(panel, "playbackPeak");
                Assert.AreSame(table, answer.Parent);
                Assert.AreSame(table, slider.Parent);
                Assert.AreSame(table, keypad.Parent);
                Assert.IsFalse(table.Controls.OfType<TableLayoutPanel>().Any());
                Assert.AreEqual(answer.Size, end.Size);
                Assert.AreEqual(answer.Size, record.Size);
                Assert.AreEqual(answer.Top, end.Top);
                Assert.AreEqual(hold.Top, record.Top);
                Assert.AreEqual(answer.Left, hold.Left);
                Assert.AreEqual(answer.Left, label.Left);
                Assert.AreEqual(end.Left, muteButton.Left);
                Assert.AreEqual(end.Left, record.Left);
                Assert.AreEqual(answer.Left, slider.Left);
                Assert.AreEqual(end.Left, microphoneSlider.Left);
                Assert.AreEqual(slider.Top, microphoneSlider.Top);
                Assert.AreEqual(label.Top, microphoneLabel.Top);
                Assert.AreEqual(microphoneSlider.Left, microphoneLabel.Left);
                Assert.AreEqual(end.Width, slider.Width);
                Assert.AreEqual(microphoneSlider.Left, microphone.Left);
                Assert.AreEqual(slider.Left, playback.Left);
                Assert.AreEqual(microphone.Top, playback.Top);
                Assert.IsGreaterThan(slider.Bottom, playback.Top);
                Assert.AreEqual(slider.Width, microphone.Width);
                Assert.AreEqual(slider.Width, playback.Width);
                Assert.IsTrue(microphone.Visible && playback.Visible);
                Assert.AreEqual(65, playback.Position);
                Assert.IsTrue(keypad.Visible && keypad.Enabled);
                Assert.IsTrue(keypad.Right <= keypad.Parent!.ClientSize.Width,
                    $"{width}/{fontSize}/{scale}: {keypad.Bounds} in {keypad.Parent.ClientSize}");

                var volume = Field<TrackBarControl>(panel, "conversationVolume");
                var microphoneVolume = Field<TrackBarControl>(detailsPanel, "microphoneVolume");
                Assert.AreEqual(75, volume.Value);
                Assert.AreEqual(80, microphoneVolume.Value);
                volume.Value = 40;
                microphoneVolume.Value = 55;
                await details.ToggleMicrophoneMuteAsync();
                panel.Observe(call);
                Assert.AreEqual(new ConversationAudioSnapshot(40, true, 0, 65) { MicrophoneVolumePercent = 55 }, service.Audio);
                Assert.AreEqual(55, Field<TrackBarControl>(panel, "microphoneVolume").Value);
                Assert.AreEqual("Stumm aufheben", Field<SimpleButton>(panel, "muteMicrophone").Text);

                var prefix = $"{typeof(MainForm).Assembly.GetName().Name}-{fontSize:0}-{scale:0.0}";
                using (var callerImage = UiAudit.Capture(dialog)) callerImage.Save(Path.Combine(output, prefix + "-caller.png"));
                using (var detailsImage = UiAudit.Capture(detailsHost)) detailsImage.Save(Path.Combine(output, prefix + "-details.png"));

                var secondNumber = Field<LookUpEdit>(panel, "consultationNumber");
                var consultation = Field<SimpleButton>(panel, "consultationButton");
                var numberBounds = secondNumber.Bounds;
                var consultationBounds = consultation.Bounds;
                var keypadEntryBounds = keypad.Bounds;
                Assert.IsTrue(secondNumber.Visible && !secondNumber.Enabled && consultation.Enabled && !answer.Enabled);
                Assert.AreEqual("Teilnehmer hinzufügen", consultation.Text);
                consultation.PerformClick();
                Assert.IsTrue(secondNumber.Enabled);
                Assert.HasCount(1, secondNumber.Properties.Buttons);
                Assert.AreEqual(keypad.Left, secondNumber.Left);
                Assert.AreEqual(Field<SimpleButton>(panel, "dtmfThree").Right, secondNumber.Right);
                Assert.AreEqual(numberBounds, secondNumber.Bounds);
                Assert.AreEqual(consultationBounds, consultation.Bounds);
                Assert.AreEqual(keypadEntryBounds, keypad.Bounds);
                Assert.IsTrue(secondNumber.Bottom <= keypad.Top);
                Assert.IsFalse(consultation.Enabled);
                keypad.PerformClick();
                await Field<PageOperation>(panel, "_dtmfOperation").Completion;
                Assert.AreEqual("1", secondNumber.Text);
                CollectionAssert.AreEqual(new[] { '1' }, service.DialPadTones);
                Assert.IsNull(service.ConsultationDestination);
                Field<SimpleButton>(panel, "cancelConsultationNumber").PerformClick();
                Assert.IsFalse(secondNumber.Enabled);
                consultation.PerformClick();
                Assert.AreEqual("", secondNumber.Text);
                Field<SimpleButton>(panel, "dtmfZero").PerformClick();
                secondNumber.Text += "305550100";
                foreach (var control in table.Controls.Cast<Control>().Where(control => control.Visible))
                    Assert.IsTrue(table.ClientRectangle.Contains(control.Bounds), $"Clipped {control.Name}: {control.Bounds}");
                using (var dialPad = UiAudit.Capture(dialog))
                    dialPad.Save(Path.Combine(output, prefix + "-dial-pad.png"));
                consultation.PerformClick();
                await WaitForOperationAsync(panel);
                Assert.AreEqual("0305550100", service.ConsultationDestination);
                Assert.AreEqual("Rückruf beenden", consultation.Text);
                Assert.IsFalse(hold.Enabled);
                Assert.IsTrue(consultation.Right <= table.ClientSize.Width);
                using (var consultationImage = UiAudit.Capture(dialog))
                    consultationImage.Save(Path.Combine(output, prefix + "-consultation.png"));
                var merge = Field<SimpleButton>(panel, "mergeConferenceButton");
                Assert.IsTrue(merge.Visible);
                Assert.IsFalse(merge.Enabled);
                service.ConnectConsultation();
                panel.Observe(service.GetCalls()[0]);
                Assert.IsTrue(merge.Visible && merge.Enabled);
                Assert.IsTrue(merge.Right <= table.ClientSize.Width);
                using (var mergeImage = UiAudit.Capture(dialog))
                    mergeImage.Save(Path.Combine(output, prefix + "-merge.png"));
                merge.PerformClick();
                await WaitForOperationAsync(panel);
                Assert.IsTrue(service.IsConferenceActive(call.Id));
                Assert.AreEqual("Konferenz beenden", end.Text);
                Assert.IsTrue(merge.Visible);
                Assert.IsFalse(merge.Enabled);
                Assert.IsFalse(record.Enabled);
                var firstKey = Field<SimpleButton>(panel, "dtmfOne");
                var target = Field<ComboBoxEdit>(panel, "dtmfTarget");
                var removeSecond = Field<SimpleButton>(panel, "removeSecondParticipant");
                Assert.IsTrue(removeSecond.Visible && removeSecond.Enabled);
                Assert.IsTrue(Field<SimpleButton>(panel, "removeFirstParticipant").Enabled);
                Assert.IsTrue(Field<LabelControl>(panel, "firstParticipant").Text.EndsWith("Verbunden", StringComparison.Ordinal));
                Assert.IsTrue(Field<LabelControl>(panel, "secondParticipant").Text.EndsWith("Verbunden", StringComparison.Ordinal));
                Assert.IsFalse(firstKey.Enabled);
                Assert.AreEqual(2, target.Properties.Items.Count);
                target.SelectedIndex = 0;
                Assert.IsTrue(firstKey.Enabled);
                await panel.SendDtmfAsync('1');
                target.SelectedIndex = 1;
                await panel.SendDtmfAsync('2');
                var secondId = service.GetConsultationCallId(call.Id)!.Value;
                CollectionAssert.AreEqual(new[] { (call.Id, '1'), (secondId, '2') }, service.ConferenceDigits);
                Assert.IsTrue(target.Right <= table.ClientSize.Width);
                Assert.IsTrue(removeSecond.Right <= table.ClientSize.Width);
                using (var participantsImage = UiAudit.Capture(dialog))
                    participantsImage.Save(Path.Combine(output, prefix + "-participants.png"));
                removeSecond.PerformClick();
                await WaitForOperationAsync(panel);
                Assert.IsNull(service.GetConsultationCallId(call.Id));
                Assert.IsFalse(service.IsConferenceActive(call.Id));
                Assert.AreEqual("Teilnehmer hinzufügen", consultation.Text);

                var keypadBounds = firstKey.Bounds;
                var actionBounds = Field<SimpleButton>(panel, "answerButton").Bounds;
                panel.Observe(call with { State = CallState.Held, Revision = call.Revision + 4 });
                Assert.IsFalse(firstKey.Enabled);
                Assert.AreEqual(keypadBounds, firstKey.Bounds, $"{width}/{fontSize}/{scale}");
                Assert.AreEqual(actionBounds, Field<SimpleButton>(panel, "answerButton").Bounds);
                panel.Observe(call with { State = CallState.Ended, Revision = call.Revision + 5 });
                Assert.IsTrue(firstKey.Visible);
                Assert.IsTrue(Field<Quantarix.DevExpressExtensions.Controls.AudioLevelMeter>(panel, "playbackPeak").Visible);
                Assert.AreEqual(0, Field<Quantarix.DevExpressExtensions.Controls.AudioLevelMeter>(panel, "playbackPeak").Position);
                Assert.IsFalse(volume.Enabled);
                Assert.IsFalse(Field<TrackBarControl>(panel, "microphoneVolume").Enabled);
                Assert.IsFalse(Field<System.Windows.Forms.Timer>(panel, "audioTimer").Enabled);
                Assert.AreEqual(keypadBounds, firstKey.Bounds);
                await detailsPanel.StopAsync();
                await dialog.StopAsync();
            }
        }
        finally
        {
            WindowsFormsSettings.DefaultFont = originalFont;
            DevExpress.Utils.AppearanceObject.DefaultFont = originalAppearance;
            if (string.IsNullOrEmpty(originalPalette)) look.SetSkinStyle(originalSkin); else look.SetSkinStyle(originalSkin, originalPalette);
        }
    });

    [TestMethod]
    public Task ConferenceSuccessorReusesTheCallerDialogWithSeparateNotes()
    {
        var phone = new CallAudioDouble(CommandCall());
        return WithWorkspace(async (workspace, services, _) =>
        {
            await SeedCallerCachesAsync(workspace, services);
            var primary = (await CreateWorkspaceCallAsync(services)) with { State = CallState.Ringing, Revision = 1 };
            phone.SetCall(primary);
            using var form = new MainForm(workspace.Application, workspace.Configuration, workspace, services.GetRequiredService<AppUiState>());
            form.PrepareForBackgroundRun();
            form.Show();
            await form.ObserveCallAsync(primary);
            var dialog = form.PhoneWindows<FrmCallerLookup>().Single();
            Assert.IsTrue(dialog.Visible);
            var notes = Field<CallNotesPanel>(dialog.Page, "notesPanel");
            Field<MemoEdit>(notes, "draftEdit").Text = "Notiz zum ersten Gespräch";
            var second = await CreateWorkspaceCallAsync(services);
            phone.Promote(primary, second with { State = CallState.Connected });

            var survivor = phone.GetCalls().Single();
            await form.ObserveCallAsync(survivor);
            Assert.AreEqual(primary.Id, dialog.CallId);
            await form.ObserveCallAsync(primary with { Revision = primary.Revision + 1, State = CallState.Ended });

            Assert.AreSame(dialog, form.PhoneWindows<FrmCallerLookup>().Single());
            Assert.AreEqual(second.Id, dialog.CallId);
            Assert.AreEqual("", Field<MemoEdit>(Field<CallNotesPanel>(dialog.Page, "notesPanel"), "draftEdit").Text);
            Assert.AreEqual("Notiz zum ersten Gespräch", (await workspace.History.GetCallAsync(primary.Id))!.Notes.Single().Text);
            Assert.IsTrue((await workspace.History.GetCallAsync(second.Id))!.Notes.IsEmpty);
            phone.SetCall(survivor with { State = CallState.Ended });
            await form.PrepareToCloseAsync();
        }, phone);
    }

    private sealed class CallAudioDouble(CallSnapshot call) : ITelephonyService, IConversationAudioService, ICallConsultationService, ICallConferenceService
    {
        internal ConversationAudioSnapshot Audio { get; set; } = new(75, false, 43, 65) { MicrophoneVolumePercent = 80 };
        public List<char> DialPadTones { get; } = [];
        public Task PlayDialPadToneAsync(Guid callId, char digit, CancellationToken token)
        {
            Assert.AreEqual(call.Id, callId);
            DialPadTones.Add(digit);
            return Task.CompletedTask;
        }
        public ConversationAudioSnapshot? GetAudio(Guid callId) => callId == call.Id ? Audio : null;
        public Task SetPlaybackVolumeAsync(Guid callId, int percent, CancellationToken token)
        { Assert.AreEqual(call.Id, callId); Audio = Audio with { PlaybackVolumePercent = percent }; return Task.CompletedTask; }
        public Task SetMicrophoneMutedAsync(Guid callId, bool muted, CancellationToken token)
        { Assert.AreEqual(call.Id, callId); Audio = Audio with { MicrophoneMuted = muted, MicrophonePeakPercent = muted ? 0 : 43 }; return Task.CompletedTask; }
        public Task SetMicrophoneVolumeAsync(Guid callId, int percent, CancellationToken token)
        { Assert.AreEqual(call.Id, callId); Audio = Audio with { MicrophoneVolumePercent = percent }; return Task.CompletedTask; }
        public RegistrationSnapshot Registration { get; } = new(RegistrationState.Registered, DateTimeOffset.UtcNow);
        private CallSnapshot? _consultation;
        private Guid? _previousPrimary;
        private bool _conference;
        public bool SupportsConsultation { get; set; }
        public bool SupportsConference => SupportsConsultation;
        public bool IsConferenceActive(Guid callId) => _conference && callId == call.Id;
        public Guid? GetConferenceSuccessor(Guid callId) => _previousPrimary == callId ? call.Id : null;
        internal void SetCall(CallSnapshot snapshot) => call = snapshot;
        internal void Promote(CallSnapshot first, CallSnapshot second)
        {
            _previousPrimary = first.Id;
            call = second;
        }
        public List<(Guid, char)> ConferenceDigits { get; } = [];
        public Task SendConferenceDtmfAsync(Guid callId, Guid participantCallId, char digit, CancellationToken token)
        {
            Assert.AreEqual(call.Id, callId);
            ConferenceDigits.Add((participantCallId, digit));
            return Task.CompletedTask;
        }
        public Task RemoveConferenceParticipantAsync(Guid callId, Guid participantCallId, CancellationToken token)
        {
            Assert.AreEqual(_consultation!.Id, participantCallId);
            return CancelConsultationAsync(callId, token);
        }
        public Task EndConferenceAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public string? ConsultationDestination { get; private set; }
        public ImmutableArray<CallSnapshot> GetCalls() => _consultation is { } second ? [call, second] : [call];
        public Guid? GetConsultationCallId(Guid callId) => call.Id == callId ? _consultation?.Id : null;
        public bool IsConsultationCall(Guid callId) => _consultation?.Id == callId || _previousPrimary.HasValue && call.Id == callId;
        internal void ConnectConsultation() => _consultation = _consultation! with { State = CallState.Connected };
        public Task MergeConsultationAsync(Guid callId, CancellationToken token)
        {
            Assert.AreEqual(call.Id, callId);
            Assert.AreEqual(CallState.Connected, _consultation!.State);
            _conference = true;
            call = call with { State = CallState.Connected, Revision = call.Revision + 1 };
            return Task.CompletedTask;
        }
        public Task<Guid> StartConsultationAsync(Guid callId, string destination, CancellationToken token)
        {
            Assert.AreEqual(call.Id, callId);
            ConsultationDestination = destination;
            call = call with { State = CallState.Held, Revision = call.Revision + 1 };
            _consultation = call with { Id = Guid.NewGuid(), State = CallState.Ringing, Direction = CallDirection.Outgoing,
                RemoteAddress = new(NumberPresentation.Available, destination) };
            return Task.FromResult(_consultation.Id);
        }
        public Task CancelConsultationAsync(Guid callId, CancellationToken token)
        {
            Assert.AreEqual(call.Id, callId);
            _consultation = null;
            _conference = false;
            call = call with { State = CallState.Connected, Revision = call.Revision + 1 };
            return Task.CompletedTask;
        }
        public event EventHandler<RegistrationChangedEventArgs>? RegistrationChanged { add { } remove { } }
        public event EventHandler<CallChangedEventArgs>? CallChanged { add { } remove { } }
        public Task<Guid> DialAsync(CompanyKey company, string destination, CancellationToken token) => throw new NotSupportedException();
        public Task AnswerAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task RejectAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task HangUpAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task HoldAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task ResumeAsync(Guid callId, CancellationToken token) => throw new NotSupportedException();
        public Task TransferAsync(Guid callId, string destination, CancellationToken token) => throw new NotSupportedException();
        public Task SendDtmfAsync(Guid callId, char digit, CancellationToken token) => throw new NotSupportedException();
    }
}
