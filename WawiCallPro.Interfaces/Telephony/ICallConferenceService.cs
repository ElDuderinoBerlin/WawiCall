namespace WawiCallPro.Interfaces.Telephony;

/// <summary>Joins the primary call and its connected consultation locally.</summary>
public interface ICallConferenceService
{
    bool SupportsConference { get; }
    bool IsConferenceActive(Guid callId);
    Task MergeConsultationAsync(Guid callId, CancellationToken cancellationToken = default);
    /// <summary>Returns the surviving dialog when the conference's primary dialog has ended.</summary>
    Guid? GetConferenceSuccessor(Guid callId);
    Task SendConferenceDtmfAsync(Guid callId, Guid participantCallId, char digit, CancellationToken cancellationToken = default);
    Task RemoveConferenceParticipantAsync(Guid callId, Guid participantCallId, CancellationToken cancellationToken = default);
    Task EndConferenceAsync(Guid callId, CancellationToken cancellationToken = default);
}
