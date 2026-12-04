# Lexware-Stammdaten und Dokumente im Gespräch

## Datenquellen

| Bereich | Lexware Pro über Quantarix.Lexware.APIService | Financial Office über Quantarix.Pcfk.DataAccess |
| --- | --- | --- |
| Geschäftspartner | Kunden- bzw. Lieferantendatensatz des ausgewählten Mandanten. Der SDK-Client bietet Abrufe per interner ID und per Geschäftsnummer. | Geschäftspartner über die vorhandenen Kunden- und Lieferanten-Repositories. Die interne Datensatz-ID bleibt Bestandteil des Mandantenschlüssels. |
| Anschriften | Rechnungs- bzw. Bestellanschrift, Lieferanschrift und beim Kunden Zusatzanschriften. Je nach Anschrift liefert die API Namensfelder, Zusatz, Anschrift, Telefon, Mobil, Fax, E-Mail und weitere Felder. | Das Plugin ordnet die vorhandenen Haupt- und weiteren Anschriften über seine Stammdatenadapter zu. |
| Kontaktpersonen | `contactPersons` am Geschäftspartner enthält eigene Rufnummern und E-Mail-Adressen sowie die Verknüpfung zur Anschrift. Der SDK-Client führt zusätzlich Anrede, Titel, Position, Abteilung und Freitext, soweit vom Server bereitgestellt. | Die explizite Beziehung über `fk_kunde2kontaktperson` bindet Kontaktpersonen an den Geschäftspartner. Die Darstellung verwendet die Kontaktfelder des Adapters. |
| Dokumente | `OrderData.documents` liefert die Dokumenthistorie je Vorgang. Der Abruf filtert und prüft die Geschäftsnummer im gewählten Mandanten und zeigt Name, Beschreibung, Vorgang und Zeitpunkt. Der eigenständige DMS-Abruf im installierten API-Schema bietet Zeitraum und Dokumenttyp als Filter, aber keinen Geschäftspartnerfilter. | `PcfkDokumentRepository.GetByKundeAsync` liest die über Kontakte mit dem Geschäftspartner verbundenen Einträge. Die Beschreibung wird angezeigt. Dateipfade werden nicht geöffnet. |
| Weitere Stammfelder | Die API kennt unter anderem Matchcode, Freifelder, Kommentar, Preisgruppe und Zahlungsbedingungen. Diese Felder brauchen eine fachliche, editionsübergreifende Zuordnung, bevor sie in der Gesprächsansicht erscheinen. | Datenverfügbarkeit und Bedeutung der Felder muss pro Feld mit dem Pro-Vertrag abgeglichen werden. |

Der lesende SDK-Check für König Petra, Kundennummer **10001** in **Musterfirma**, lieferte eine Rechnungsanschrift, eine Lieferanschrift, eine Zusatzanschrift und zwei Kontaktpersonen. Der separate Abruf über die Vorgänge lieferte 173 Einträge der Dokumenthistorie.

## Darstellung und Gültigkeit

- Die Desktop-Shell bettet die Stammdaten-View und die Dokumenten-View des aktiven Plugins ein. Die Datenverträge `IPartyRecordDirectory` und `IPartyDocumentSource` halten GraphQL- und Pcfk-Modelle aus der Shell heraus.
- Nach der Zuordnung kann die Stammdaten-View sofort den passenden Stand aus dem autorisierten Telefonindex anzeigen. Die Shell prüft Mandant und Indexgeneration. Der Live-Abruf ersetzt die Anzeige im selben Gespräch, wenn die Zuordnung noch aktuell ist. Laufende Aktualisierungen werden über die Statuszeile angezeigt.
- Die Stammdatenansicht verwendet beschriftete Zeilen für Geschäftspartner, einzelne Anschriften und Kontaktpersonen. Die bestehende Bearbeitung der Stammdatenanschrift bleibt erreichbar. Die Dokumente erhalten einen eigenen Untertab.
- Die Mehrfachauswahl zeigt Name, Mandant, Rolle und Nummer in eigenen Popup-Spalten. Die Shell speichert die ausgewählte Zuordnung direkt.
