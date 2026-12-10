namespace WawiCallPro.Interfaces.Telephony;

/// <summary>Joins the primary call and its connected consultation locally.</summary>
public interface ICallConferenceService
{
    bool SupportsConference { get; }
    bool IsConferenceActive(Guid callId);
    Task MergeConsultationAsync(Guid callId, CancellationToken cancellationToken = default);
}
