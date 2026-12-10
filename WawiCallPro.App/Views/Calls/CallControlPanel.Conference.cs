using DevExpress.XtraEditors;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.App.Views;

public partial class CallControlPanel
{
    private void UpdateConferenceParticipants(CallSnapshot? second, bool merged)
    {
        var first = _call;
        var showParticipants = first is not null && second is not null && !IsEnded(first);
        firstParticipant.Visible = secondParticipant.Visible = showParticipants;
        firstParticipant.Text = first is null ? "" : ParticipantStatus(first, "Erstes Gespräch");
        secondParticipant.Text = second is null ? "" : ParticipantStatus(second, "Zweites Gespräch");
        removeFirstParticipant.Visible = removeSecondParticipant.Visible = merged;
        removeFirstParticipant.Enabled = merged && !_busy && _stopTask is null && first is not null && !IsEnded(first);
        removeSecondParticipant.Enabled = merged && !_busy && _stopTask is null && second is not null && !IsEnded(second);
        dtmfTargetLabel.Visible = dtmfTarget.Visible = merged;

        var targets = new List<ConferenceTarget>(2);
        if (merged && first is { State: CallState.Connected })
            targets.Add(new(first.Id, ParticipantName(first, "Erstes Gespräch")));
        if (merged && second is { State: CallState.Connected })
            targets.Add(new(second.Id, ParticipantName(second, "Zweites Gespräch")));
        dtmfTarget.Enabled = targets.Count > 0;
        if (dtmfTarget.Properties.Items.Cast<ConferenceTarget>().SequenceEqual(targets)) return;

        var selected = (dtmfTarget.SelectedItem as ConferenceTarget)?.Id;
        dtmfTarget.Properties.Items.Clear();
        foreach (var target in targets) dtmfTarget.Properties.Items.Add(target);
        dtmfTarget.SelectedItem = targets.FirstOrDefault(target => target.Id == selected);
    }

    private static string ParticipantName(CallSnapshot call, string role) =>
        call.RemoteAddress is { Presentation: NumberPresentation.Available, OriginalValue: { Length: > 0 } number }
            ? $"{role} · {number}" : role;

    private static string ParticipantStatus(CallSnapshot call, string role)
    {
        var state = call.State switch
        {
            CallState.Connected => "Verbunden",
            CallState.Held => "Gehalten",
            CallState.Ringing => "Klingelt",
            CallState.Ended => "Beendet",
            CallState.Failed => "Fehlgeschlagen",
            _ => "Rufaufbau …"
        };
        return $"{ParticipantName(call, role)} · {state}";
    }

    private void DtmfTarget_Changed(object? sender, EventArgs e)
    {
        foreach (var button in _dtmfButtons) button.Enabled = CanSendDtmf;
    }

    private async void RemoveParticipant_Click(object? sender, EventArgs e)
    {
        if (sender is not SimpleButton { Enabled: true } button || !ConferenceActive) return;
        var participant = button == removeFirstParticipant ? _call?.Id : ConsultationCallId;
        if (participant is { } target)
            await CommandAsync((service, id, token) => ((ICallConferenceService)service).RemoveConferenceParticipantAsync(id, target, token));
    }

    private sealed record ConferenceTarget(Guid Id, string Label)
    {
        public override string ToString() => Label;
    }
}
