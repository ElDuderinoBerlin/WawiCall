using DevExpress.XtraEditors;
using WawiCallPro.Interfaces.Telephony;

namespace WawiCallPro.App.Views;

public partial class CallControlPanel
{
    private void UpdateConferenceParticipants(CallSnapshot? second, bool merged)
    {
        var first = _call;
        firstParticipant.Text = first is null ? "Erstes Gespräch · –" : ParticipantStatus(first, "Erstes Gespräch");
        secondParticipant.Text = second is null ? "Zweites Gespräch · –" : ParticipantStatus(second, "Zweites Gespräch");
        firstParticipant.ToolTip = first is null ? "" : ParticipantName(first, "Erstes Gespräch");
        secondParticipant.ToolTip = second is null ? "" : ParticipantName(second, "Zweites Gespräch");
        removeFirstParticipant.Enabled = merged && !_busy && _stopTask is null && first is not null && !IsEnded(first);
        removeSecondParticipant.Enabled = merged && !_busy && _stopTask is null && second is not null && !IsEnded(second);

        var targets = new List<ConferenceTarget>(2);
        if (merged && first is { State: CallState.Connected })
            targets.Add(new(first.Id, "Erstes Gespräch", firstParticipant.ToolTip));
        if (merged && second is { State: CallState.Connected })
            targets.Add(new(second.Id, "Zweites Gespräch", secondParticipant.ToolTip));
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
        return $"{role} · {state}";
    }

    private void DtmfTarget_Changed(object? sender, EventArgs e)
    {
        dtmfTarget.ToolTip = (dtmfTarget.SelectedItem as ConferenceTarget)?.Description
            ?? "Teilnehmer auswählen, der die Tonwahl empfangen soll.";
        UpdateKeypad();
    }

    private async void RemoveParticipant_Click(object? sender, EventArgs e)
    {
        if (sender is not SimpleButton { Enabled: true } button || !ConferenceActive) return;
        var participant = button == removeFirstParticipant ? _call?.Id : ConsultationCallId;
        if (participant is { } target)
            await CommandAsync((service, id, token) => ((ICallConferenceService)service).RemoveConferenceParticipantAsync(id, target, token));
    }

    private sealed record ConferenceTarget(Guid Id, string Label, string Description)
    {
        public override string ToString() => Label;
    }
}
