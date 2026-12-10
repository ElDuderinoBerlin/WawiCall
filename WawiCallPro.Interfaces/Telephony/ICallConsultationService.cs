namespace WawiCallPro.Interfaces.Telephony;

/// <summary>Starts a second dialog on the active account and returns to the first when it ends.</summary>
public interface ICallConsultationService
{
    bool SupportsConsultation => true;
    Task<Guid> StartConsultationAsync(Guid callId, string destination, CancellationToken cancellationToken = default);
    Task CancelConsultationAsync(Guid callId, CancellationToken cancellationToken = default);
    Guid? GetConsultationCallId(Guid callId);
    bool IsConsultationCall(Guid callId);
}
