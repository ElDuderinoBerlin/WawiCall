namespace WawiCallPro.Telephony.Sip;

/// <summary>Optionally joins the audio of two existing SIP sessions without owning their dialogs.</summary>
public interface ISipConferenceMediaFactory
{
    Task<IAsyncDisposable> JoinAsync(ISipMediaSession first, ISipMediaSession second);
}
