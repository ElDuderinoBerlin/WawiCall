using System.Collections.Immutable;
using WawiCallPro.Interfaces.Capabilities;
using WawiCallPro.Interfaces.Companies;

namespace WawiCallPro.Plugins.Lexware.FinOffice;

/// <summary>Reports implemented adapter coverage, never capabilities inferred from reference libraries.</summary>
internal static class FinOfficeCapabilities
{
    public static CapabilitySet Create(CompanyKey company) => new(company, ForRole(true), ForRole(false));

    private static CapabilitySet ForRole(bool customer)
    {
        var entries = Enum.GetValues<BusinessFeature>().ToImmutableDictionary(feature => feature,
            _ => new CapabilitySupport(FeatureAvailability.Unsupported,
                "Im WawiCallPro-Adapter noch nicht implementiert; kein erfolgreicher Leerabruf und keine Schreibfreigabe.")).ToBuilder();
        entries[BusinessFeature.MasterData] = new(FeatureAvailability.Partial, "Stammdaten-Snapshot mit Identität, Name, E-Mail, Anschriften und Rufnummern; kein vollständiger Stammdateneditor.");
        entries[BusinessFeature.UpdateMasterData] = new(FeatureAvailability.Partial, "Firma, Name, Straße, PLZ, Ort, Telefon und E-Mail der Hauptanschrift.");
        entries[BusinessFeature.UpdateAddresses] = new(FeatureAvailability.Partial, "Ausgewählte Felder der Hauptanschrift im gewählten Mandanten.");
        entries[BusinessFeature.Customers] = new(FeatureAvailability.Partial, "Lesender Kunden-Snapshot; Bankdaten, freie Felder und vollständige Konditionen fehlen.");
        entries[BusinessFeature.Suppliers] = new(FeatureAvailability.Partial, "Lesender Lieferanten-Snapshot; Bankdaten, freie Felder und vollständige Konditionen fehlen.");
        entries[BusinessFeature.ContactPersons] = new(FeatureAvailability.Partial, "Kontaktpersonen mit Besitzerbindung und eigenen Rufnummern; keine Kontaktanschriften.");
        entries[BusinessFeature.BillingAddresses] = new(FeatureAvailability.Supported, "Haupt-/Rechnungsanschrift mit belegten Quellfeldern.");
        entries[BusinessFeature.ShippingAddresses] = new(FeatureAvailability.Partial, "Lieferanschrift aus szLiefer-Feldern; keine ergänzten Firmennamen.");
        entries[BusinessFeature.Orders] = new(FeatureAvailability.Partial, customer
            ? "Lesende Auftragsbestätigungen mit Positionen und Erfassungsdatum."
            : "Lesende Bestellungen mit Positionen und Erfassungsdatum.");
        entries[BusinessFeature.ArticlesByOrder] = new(FeatureAvailability.Partial, "Artikel und Positionen der freigegebenen, nicht stornierten Belegarten.");
        entries[BusinessFeature.OrdersByArticle] = new(FeatureAvailability.Partial, "Belege des Geschäftspartners zum ausgewählten Artikel und zur ausgewählten Einheit der letzten zwölf Monate.");
        entries[BusinessFeature.TopArticles] = new(FeatureAvailability.Partial, "Bestellte Menge je Artikel und Einheit aus nicht stornierten Belegen der letzten zwölf Monate.");
        entries[customer ? BusinessFeature.Suppliers : BusinessFeature.Customers] = new(FeatureAvailability.Unsupported, "Gehört zum jeweils anderen Geschäftspartnerkontext.");
        entries[BusinessFeature.Projects] = new(FeatureAvailability.Partial, customer
            ? "Lesende Projektübersicht nach interner Kunden-ID."
            : "Lesende Projektübersicht über interne Projektreferenzen auf Einkaufsbelegen der letzten zwölf Monate.");
        return new CapabilitySet(entries.ToImmutable());
    }
}
