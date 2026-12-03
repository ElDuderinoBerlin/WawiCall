using WawiCallPro.Interfaces.PhoneNumbers;

namespace WawiCallPro.Utilities.Persistence;

/// <summary>Observes the active refresh after it acquires the cache service's serialization gate.</summary>
public interface IPhoneCacheRefreshObserver : IProgress<PhoneCacheProgress>
{
    void Started();
    void Completed(PhoneCacheRefreshResult result);
    void Failed();
    void Stopped();
}
