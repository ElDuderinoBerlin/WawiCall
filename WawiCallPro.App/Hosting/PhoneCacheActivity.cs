using WawiCallPro.Interfaces.PhoneNumbers;
using WawiCallPro.Utilities.Persistence;

namespace WawiCallPro.App.Hosting;

internal sealed class PhoneCacheActivity(ILogWindowService log) : IPhoneCacheRefreshObserver
{
    private string? _current;
    internal string? Current => Volatile.Read(ref _current);
    internal event Action? Changed;

    public void Started() => Publish("Telefon-Cache wird vorbereitet …");

    public void Report(PhoneCacheProgress value)
    {
        var phase = value.Phase switch
        {
            PhoneCacheRefreshPhase.Reading => "Daten lesen",
            PhoneCacheRefreshPhase.Normalizing => "Nummern verarbeiten",
            _ => "Speichern"
        };
        Publish($"Telefon-Cache {value.CompanyNumber}/{value.CompanyCount} · {phase}");
    }

    public void Completed(PhoneCacheRefreshResult result)
    {
        var updated = result.Companies.Count(company => company.State == PhoneCacheRefreshState.Updated);
        var total = result.Companies.Length;
        var message = $"Telefon-Cache abgeschlossen. Aktualisierte Mandanten: {updated} von {total}.";
        if (updated == total) log.LogNormal(message);
        else log.LogWarning(message);
    }

    public void Failed() => log.LogWarning("Der Telefon-Cache konnte nicht aktualisiert werden. Bitte Datenbank und Warenwirtschaftsverbindung prüfen.");

    public void Stopped() => Publish(null);

    private void Publish(string? status)
    {
        Volatile.Write(ref _current, status);
        Changed?.Invoke();
    }
}
