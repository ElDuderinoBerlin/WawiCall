namespace WawiCallPro.Interfaces.Telephony;

/// <summary>Reports terminal call snapshots that are available in the history store.</summary>
public interface ICallHistoryChangeSource
{
    event EventHandler<CallChangedEventArgs>? CompletedCallSaved;
}
