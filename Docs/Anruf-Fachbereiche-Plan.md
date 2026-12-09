# Anruf-Fachbereiche · Umsetzungsplan

## Zielbild

Jeder Anruf hat einen Gesprächs-Tab. Im Kopf stehen nach der Zuordnung der Lexware-Mandant, der Kunde oder Lieferant und gegebenenfalls die Kontaktperson. Darunter zeigt ein horizontales DevExpress `WindowsUIButtonPanel` die verfügbaren Fachbereiche. Ein `NavigationFrame` stellt jeweils die ausgewählte Fachansicht dar. Die Anrufsteuerung, der Aufnahmestatus und die Gesprächsnotiz bleiben im selben Gesprächs-Tab erreichbar.

**Beispiel für einen zugeordneten Anruf**

- **Tab** zeigt „Anruf Müller GmbH · 11:44“.
- **Kopf** zeigt „Musterfirma · Müller GmbH · Petra König“.
- **Fachbereiche** sind Stammdaten, Aufträge, Top-Artikel, offene Posten, Zahlungsverhalten, Umsatzentwicklung und Projekte.

Stammdaten ist die Startansicht. Die Leiste zeigt nur Funktionen, die das aktive Lexware-Plugin für den ausgewählten Datensatz anbietet. Bei Lieferanten gelten deren Fachbereiche und Bezeichnungen. Der Tab-Titel folgt weiter dem eingestellten Muster. Ohne Zuordnung erscheinen im Standardfall Rufnummer und Uhrzeit.

## Phase 1 · Fachbereiche und Zuordnung festlegen

- [x] ✅ Die vorhandenen Plugin-Fachansichten je Rolle erfassen. Dazu gehören Stamm- und Kontaktdaten, Aufträge beziehungsweise Bestellungen, Artikelbezug, Top-Artikel, offene Posten, Zahlungsverhalten, Umsatzentwicklung und Projekte, soweit die jeweilige Produktlinie sie anbietet.
- [x] ✅ Pro Fachbereich die sichtbare Bezeichnung, Reihenfolge und die bestehende technische Kennung festlegen. Bereichskennungen für Navigation und Wiederherstellung verwenden.
- [x] ✅ Bei einer Kontaktperson den zugehörigen Kunden oder Lieferanten für dessen Fachansichten verwenden. Den Kontakt separat im Kopf anzeigen. Für jeden Datenabruf den tatsächlich zugeordneten Lexware-Mandanten verwenden.
- [x] ✅ Die bestehende Entscheidung für automatische, manuelle und vorläufige Zuordnung als Grundlage übernehmen. Annehmen und Notizen sind auch bei offener Zuordnung möglich.

### Vorhandene Ansichten je Rolle

| Fachbereich | Kunde in Pro und FinOffice | Lieferant in Pro und FinOffice |
| --- | --- | --- |
| Stamm- und Kontaktdaten | Die Desktop-App zeigt den gewählten Stamm- oder Kontaktdatensatz mit Rufnummern, E-Mail und Adressen. | Dieselbe Ansicht verwendet den Lieferantenstamm oder dessen Kontakt. |
| Aufträge und Artikelbezug | Auftragsbestätigungen mit Artikelpositionen. | Bestellungen mit Artikelpositionen. |
| Einkäufe | Keine eindeutig zugeordneten Einkaufsbelege. | Bestellungen, Wareneingänge und Eingangsrechnungen. |
| Top-Artikel | Ranking aus Auftragspositionen nach Menge je Einheit mit den zugehörigen Belegen. | Gleiches Ranking aus Bestellpositionen. |
| Offene Posten, Zahlungsverhalten, Umsatzentwicklung | Kennungen und Platzhalter sind vorhanden. Die fachlichen Datenansichten stehen noch aus. | Derselbe Stand. |
| Projekte | Direkte Zuordnung zum Kunden. Pro verwendet die Kundennummer, FinOffice die interne Kundenschlüsselbeziehung. | Zuordnung über Projektreferenzen auf Einkaufsbelegen der letzten zwölf Monate. |

Aufträge, Bestellungen und Top-Artikel öffnen standardmäßig mit den letzten zwölf Monaten bis einschließlich heute. Belege sind nach Datum absteigend sortiert. Unter Einstellungen → Darstellung → Kundenakte lassen sich der Belegzeitraum und die Sortierrichtung für neu geöffnete Ansichten festlegen. Über „Von“ und „Bis“ lässt sich der Zeitraum auch bei leerer Liste ändern. Die Auftrags- bzw. Bestellansicht enthält den Artikelbezug. Die Auswertungen unter Top-Artikel teilen sich den Zeitraum und behalten ihre Rangfolge nach Menge oder Umsatz. Einkäufe betrachten die letzten zwölf Monate bis einschließlich heute. Die Kontaktrolle übernimmt für Fachbereiche die Rolle ihres Besitzers gemäß der unten festgelegten Zuordnung.

Quellen im Repository [gemeinsame Fachansichten](../WawiCallPro.Plugin.Windows/Parties/PartyBusinessViews.cs), [Pro](../WawiCallPro.Plugins.Lexware.Pro/LexwarePlugin.cs), [FinOffice](../WawiCallPro.Plugins.Lexware.FinOffice/LexwarePlugin.cs) und [Stammdaten im Gespräch](../WawiCallPro.App/Views/Calls/CallDetailsPage.cs).

### Reihenfolge und Bereichskennungen

| Position | Kennung | Kunde | Lieferant |
| --- | --- | --- | --- |
| 1 | `master-data` | Stammdaten | Stammdaten |
| 2 | `orders` | Aufträge | Bestellungen |
| 3 | `purchases` | Ausgeblendet | Einkäufe |
| 4 | `top-items` | Top-Artikel | Top-Artikel |
| 5 | `open-items` | Offene Posten, sobald verfügbar | Offene Posten, sobald verfügbar |
| 6 | `payment-behavior` | Zahlungsverhalten, sobald verfügbar | Zahlungsverhalten, sobald verfügbar |
| 7 | `revenue-trend` | Umsatzentwicklung, sobald verfügbar | Umsatzentwicklung, sobald verfügbar |
| 8 | `projects` | Projekte | Projekte |

Die Leiste behält diese relative Reihenfolge bei und zeigt nur die für Produktlinie und Besitzerrolle implementierten Fachbereiche. Bei einem vorhandenen Datenabruf bleibt der Bereich auch mit leerem Ergebnis oder Ladefehler erreichbar. Bestellungen zeigen Artikelpositionen, Einkäufe die Einkaufsbelege einschließlich Wareneingängen und Eingangsrechnungen. Der vorhandene Mailbereich gehört weiterhin zum Host.

Die Auswahl in der Leiste und die Zielseite im `NavigationFrame` verwenden dieselbe Bereichskennung. Bei einer neuen Zuordnung ist `master-data` aktiv. Bei einer Wiederherstellung wird die gespeicherte Kennung nur übernommen, wenn der Bereich im wiederhergestellten Kontext angeboten wird. Der Rückfall ist `master-data`. Beschriftung und Position dürfen sich ändern, ohne die Zuordnung einer gespeicherten Kennung zu verändern.

Grundlage der Kennungen ist der [bestehende Katalog der Plugin-Ansichten](../WawiCallPro.Plugin.Windows/Parties/PartyBusinessViews.cs).

### Fachlicher Datensatz und Mandant

| Gewählter Treffer | Schlüssel für Stammdaten und Fachansichten | Gesprächskopf |
| --- | --- | --- |
| Kunde | Gewählter Kundenschlüssel | Mandant · Kunde |
| Lieferant | Gewählter Lieferantenschlüssel | Mandant · Lieferant |
| Kundenkontakt | Kunde im selben Mandanten mit `OwnerExternalId` als Datensatz-ID | Mandant · Kunde · Kontaktperson |
| Lieferantenkontakt | Lieferant im selben Mandanten mit `OwnerExternalId` als Datensatz-ID | Mandant · Lieferant · Kontaktperson |

Die Gesprächszuordnung speichert weiterhin den ausgewählten Treffer einschließlich Kontaktschlüssel. Der daraus abgeleitete Besitzerschlüssel gilt für Fachabrufe und umfasst immer den Mandanten aus der gespeicherten Zuordnung. Gleichnamige Mandanten, sichtbare Kundennummern und die globale Mandantenauswahl dürfen den Schlüssel nicht ersetzen.

Wenn der Besitzer fehlt oder sein Schlüssel von der Antwort abweicht, zeigt der Kopf den zugeordneten Mandanten, die Kontaktperson und einen Hinweis. Die Fachansichten warten auf einen gültigen Besitzer. Bei erneuter Zuordnung verwenden neue Ansichten den neuen Schlüssel. Ladeergebnisse aus der vorherigen Zuordnung dürfen die neue Ansicht nicht befüllen.

Der Gesprächs-Tab löst den Besitzer heute bereits für den Titel auf. In Phase 2 werden die Fachabrufe an denselben Besitzerschlüssel gebunden. [Identität von Stamm- und Kontaktdatensätzen](../WawiCallPro.Interfaces/Parties/PartyKey.cs), [heutiger Ladepfad](../WawiCallPro.App/Views/Calls/CallDetailsPage.cs).

### Automatische, manuelle und vorläufige Zuordnung

| Suchstand | Verhalten im Gesprächs-Tab |
| --- | --- |
| Genau ein positiver Treffer bei vollständigem, aktuellem Suchumfang | Automatische Zuordnung nach der bestehenden Prüfung des Indexstands. Bei ausgehenden Anrufen gilt zusätzlich die vorhandene Prüfung des beim Wählen gesetzten Mandanten. |
| Mehrere positive Treffer | Die Zuordnung bleibt offen. Treffer nach Mandant gruppieren und sowohl Rolle als auch Trefferart anzeigen. Ein genauer Treffer kann vor einem positiven Blocktreffer stehen. In diesem Fall ist weiterhin eine ausdrückliche Auswahl erforderlich. |
| Unvollständige Suche | Den unvollständigen Suchstand anzeigen. Manuelle Auswahl aus verfügbaren Treffern erlauben und als vorläufig anzeigen. |
| Ausdrückliche Auswahl | Die Auswahl als manuell speichern. Auch ein nicht positiver Treffer oder ein Treffer aus einem nicht bereiten Mandanten gilt als vorläufig. Fachansichten verwenden den gewählten Mandanten und Besitzer, sobald der Besitzer aufgelöst ist. |
| Kein Treffer oder Quelle fehlt | Rufnummer und verfügbaren Suchstatus anzeigen. Ohne einen gewählten Datensatz bleiben Kunden- und Lieferantenansichten ausgeblendet. |

Der aktive Mandant beeinflusst die Sortierung der Treffergruppen. Die Gruppe trennt unterschiedliche Mandanten auch bei derselben Rufnummer. Mehrere Fundstellen für denselben Datensatz erscheinen zusammen beim Treffer. Eine spätere automatische Suche überschreibt eine gespeicherte manuelle Wahl nicht. Annehmen und Gesprächsnotizen bleiben bei offener Zuordnung erreichbar und verwenden die Gesprächs-ID.

Grundlage sind die [Trefferentscheidung](../WawiCallPro.Core/PhoneNumbers/CallerMatchDecisionService.cs), der [automatische Zuordnungspfad](../WawiCallPro.App/Hosting/AppCallAssociation.cs), die [Trefferliste mit Notizen](../WawiCallPro.App/Views/Calls/CallerLookupPage.cs), die [Anrufsteuerung](../WawiCallPro.App/Views/Calls/CallControlPanel.cs) und die [Persistenz der Zuordnung](../WawiCallPro.Utilities/Persistence/Database/DatabaseCallAssociation.cs).

## Phase 2 · Fachbereichsleiste im Gesprächs-Tab aufbauen

- [x] ✅ Im Designer ein `TableLayoutPanel` für Kontextzeile, Leiste und Fachinhalt anlegen. Ein `WindowsUIButtonPanel` horizontal ausrichten und die aktive Auswahl sichtbar hervorheben.
- [x] ✅ Den Inhalt mit `NavigationFrame` und `NavigationPage` einbinden. Pro angebotenem Fachbereich eine Auswahl vorsehen. Nach der Zuordnung zunächst Stammdaten aktivieren.
- [x] ✅ Bei schmaler Fläche die Buttons umbrechen lassen und die Leistenhöhe entsprechend anpassen. Tastaturbedienung, Fokus, Beschriftungen und aktiven Skin berücksichtigen.
- [x] ✅ Bei offenem Suchergebnis den Zuordnungsstatus und den Einstieg zur vorhandenen Trefferliste anzeigen. Nach Auswahl den Kopf aktualisieren und die passenden Fachbereiche einblenden.

## Phase 3 · Daten laden und Eingaben erhalten

- [x] ✅ Die bestehende Plugin-View-Lebensdauer nutzen. Eine Fachansicht beim ersten Öffnen laden und beim erneuten Aufruf ihre Filter, Auswahl und Eingaben wieder anzeigen.
- [x] ✅ Beim Umschalten den aktiven Fachbereich eindeutig markieren. Lade-, Leer- und Fehlerzustände im Inhaltsbereich anzeigen.
- [x] ✅ Beim Schließen des Gesprächs oder Wechseln der Zuordnung ausstehende Ladeaufträge beenden. Verspätete Ergebnisse nur übernehmen, wenn sie noch zur angezeigten Auswahl gehören.
- [x] ✅ Bei erneuter Zuordnung bestehende Fachansichten mit ihrem ursprünglichen Mandanten und Datensatz verbunden halten. Ansichten mit ungespeicherten Eingaben über den vorhandenen Schließschutz behandeln.
- [x] ✅ Stammdaten über das injizierte Wawi-Plugin bearbeiten. `IPartyMasterDataDirectory` erweitert `IBusinessDirectory`. Pro schreibt die Rechnungsanschrift des Kunden beziehungsweise die Bestellanschrift des Lieferanten per Lexware-API. Financial Office schreibt die Hauptanschrift des gewählten Mandanten über die Lexware-Stammdatenansicht. Firma, Vor- und Nachname, Straße, PLZ, Ort, Telefon und E-Mail sind im Bearbeitungsmodus änderbar. Die Datensatznummer und die Stammdatenübersicht verwenden Labels.

## Phase 4 · Mehrfachtreffer prüfen

- [x] ✅ Dieselbe Nummer in zwei Mandanten führt zu zwei klar beschrifteten Treffern. Der Anruf kann angenommen werden, während die Zuordnung offen ist.
  Nachweis im Test: Zwei Treffer mit identischem Namen und identischer Rufnummer erscheinen getrennt nach Mandant. Der Telefonie-Testadapter erhält den Annahmebefehl für dieselbe Gesprächs-ID, während die Historie keine Auswahl enthält.
- [x] ✅ Zwei Fundstellen desselben Datensatzes ergeben eine Trefferzeile mit beiden Fundstellen. Gleichnamige Kontakte mit unterschiedlichen Besitzern bleiben getrennt.
  Nachweis im Test: Eine Trefferzeile zeigt beide Telefonfelder in der Detailansicht. Zwei gleichnamige Kontakte mit identischer Kontakt-ID bleiben über ihre unterschiedlichen Besitzer getrennt.
- [x] ✅ Einen exakten Treffer neben einem positiven Stammnummern- oder Blocktreffer anzeigen. Die Trefferart ist erkennbar, und die Auswahl erfolgt ausdrücklich.
  Nachweis im Test: Die Trefferliste benennt Vollnummer, Stammnummer und bestätigten Block. Beide positiven Treffer bleiben sichtbar und die Auswahl erfolgt erst nach dem Übernehmen.
- [x] ✅ Bei fehlendem oder veraltetem Cache für einen Suchmandanten den unvollständigen Suchstand anzeigen. Eine manuelle Auswahl aus einem verfügbaren Treffer bleibt als vorläufig erkennbar.
  Nachweis im Test: Ein vollständig geladener Mandant genügt bei fehlendem oder altem Cache des anderen Mandanten nicht zur automatischen Auswahl. Der Anruf speichert die manuelle Wahl mit unvollständigem Suchstand. Die Statusleiste zeigt sie weiterhin als vorläufig.
- [x] ✅ Nach der Auswahl die Fachansichten ausschließlich für den gewählten Mandanten und Datensatz prüfen. Eine spätere Cache-Aktualisierung überschreibt die manuelle Wahl nicht.
  Nachweis im Test: Der Desktop-Test lädt beide Mandanten über den Telefon-Cache-Dienst neu. Die Fachansicht behält den gewählten Besitzer und ihre Auswahl. Auch wenn nur noch der andere Mandant passt, bleibt die manuelle Wahl nach erneuter Suche und erneutem Öffnen der Trefferliste in der Historie erhalten.

## Phase 5 · Prüfen und abnehmen

- [x] ✅ Die Leiste mit Kunden-, Lieferanten- und Kontaktzuordnung prüfen. Einen Datensatz ohne optionale Fachbereiche sowie den Zustand ohne Zuordnung einschließen.
  Der isolierte Desktop-Test prüft Kunde, Lieferant, Lieferantenkontakt, einen Datensatz nur mit Stammdaten und die offene Zuordnung. Stammdaten sind nach Zuordnung aktiv. Die Reihenfolge und die rollenabhängigen Bezeichnungen stimmen.
- [x] ✅ Den Wechsel zwischen Fachbereichen und zurück prüfen. Filter, Zeilenauswahl und ungespeicherte Eingaben bleiben beim Wechsel erhalten.
  Der Desktop-Test wechselt von Aufträgen über Top-Artikel und Stammdaten zurück. Derselbe Auftrags-Grid behält Filter, fokussierten Beleg und Artikelposition. Der bestehende Stammdaten-Test bestätigt, dass ein ungespeicherter Entwurf nach dem Wechsel erhalten bleibt.
- [x] ✅ Das Layout bei kleinem Fenster, größerer Schrift, höherer DPI und aktivem Skin prüfen. Trefferliste, Leiste, Anrufsteuerung und Notiz müssen bedienbar bleiben.
  Sechs verdeckte Desktop-Renderfälle bestanden. Kontrolliert wurden kleine Fenster, bis 16 pt, simulierte Skalierung bis 150 % und helle sowie dunkle DevExpress-Skins. Die Anrufsteuerung, Trefferliste, Fachbereichsleiste, Notizaktionen und Stammdatenbearbeitung blieben erreichbar.
- [x] ✅ Live-Rückmeldung vom 08.12.2026 zur Stammdatenansicht korrigiert: Der Bearbeitungsabschnitt heißt „Stammdaten“. Geschäftspartner und Tags sind eigene einklappbare Sektionen; Tag-Entwürfe bleiben beim Einklappen und Ausblenden erhalten. Dokumente stehen in einer beim Erstöffnen aufgeklappten Sektion mit sichtbarer Liste, Leermeldung oder Ladefehler. Erneutes Aufklappen verwendet die vorhandene Ansicht. Die Eingabespalte bleibt mit den Geschäftspartnerwerten bündig.
  Elf gezielte Pro-Desktop- und Designer-Vertragstests bestanden; vier zusätzliche Renderfälle bestätigten gefüllte und leere Dokumentlisten sowie einen Ladefehler. Bilder für schmale Fenster, große Schrift, helle/dunkle Skins und simulierte 150-%-Skalierung visuell geprüft. Die gezielte Designer-Syntax-/Ressourcenprüfung für `CallDetailsPage` und `PartyRecordPage` bestand. Das allgemeine Skript stoppt bereits am unveränderten delegierenden Konstruktor von `CallControlPanel`; daraus wurde kein Fehler der geänderten Designer abgeleitet. App und Console regulär in Debug/Any CPU/Pro mit `WawiRegisterDebugCom=false` gebaut: keine Fehler, acht vorhandene Framework-Kompatibilitätswarnungen aus Audio-Abhängigkeiten. Bereitgestellt ist Pro `0.1.909`. Lokale Prüflogs: `.artifacts/anruf-fachbereiche-g1-20261208/`, Renderbilder: `.artifacts/app-shell/settings-ui/`.
- [x] ✅ Beim Beenden mit ungespeicherten Änderungen in Fachansichten fragt WawiCallPro nach. „Ja“ verwirft die Entwürfe und beendet die Anwendung. „Nein“ ist vorausgewählt und lässt die Ansichten geöffnet. Der Hintergrundtest prüft beide Entscheidungen am Schließpfad. Pro Debug/Any CPU `0.1.910` wurde erfolgreich gebaut.
- [x] ✅ Zeitraum und Sortierung für Aufträge und Bestellungen ergänzt. Fünf Pro-Hintergrundtests prüfen die Standardwerte, die Speicherung, ältere Belege, ungültige Datumsgrenzen und den bisherigen Auftragsablauf. Die Renderbilder zeigen gefüllte und leere Listen sowie die Einstellungen bei großer Schrift, schmaler Breite und simulierter Skalierung bis 150 %. App und Console wurden in Pro Debug/Any CPU gebaut. FinOffice wurde gemäß Projektvorgabe nicht gebaut.
- [x] ✅ Deutsche DevExpress-Kontextmenüs über `DevExpress.Win.de` eingebunden. Die App übernimmt die Sprachressourcen passend zur zentralen DevExpress-Version in den Ausgabeordner `de`. Der Grid-Localizer liefert bei `de-DE` im regulären Pro-Debug-Build und im isolierten Debug-Publish die deutschen Texte für Sortierung und Gruppierung.
- [x] ✅ „Speichern“ und „Abbrechen“ bleiben im Stammdateneditor sichtbar. Ohne Änderungen sind sie deaktiviert. Vier Hintergrundtests und Renderbilder mit schmalem Fenster, großer Schrift sowie hellem und dunklem Skin bestätigen die feste Position beim Bearbeiten. Pro Debug/Any CPU `0.1.913` wurde erfolgreich gebaut.
- [x] ✅ Top-Artikel erhalten „Von“, „Bis“ und „Artikel laden“. Beide verfügbaren Auswertungen werden für denselben Zeitraum geladen, der Bis-Tag zählt mit. Die Belege zum ausgewählten Artikel nutzen die globale Datumssortierung. Sieben Pro-Hintergrundtests und Renderbilder bestätigen ältere Belege, leere Listen, den Auswertungswechsel und das Layout bis 150 % simulierter Skalierung. App und Console wurden in Pro Debug/Any CPU gebaut.
- [x] ✅ Die Kundenansicht zeigt während des asynchronen Ladens einen zentrierten Spinner mit dem Namen des gewählten Bereichs. Stammdaten werden zusammen mit Geschäftspartnerdaten, Bearbeitungsfeldern und Dokumenten eingeblendet. Beim Bereichswechsel richtet sich der Spinner nach der neuen Auswahl. Bei Fehlern erscheint ein Ladehinweis im betreffenden Bereich.
  Hintergrundtests mit getrennt verzögerten Stammdaten und Dokumenten prüfen, dass der Inhalt bis zum Ende beider Abrufe verborgen bleibt. Die Renderprüfung umfasst schmale Fenster, große Schrift, helle und dunkle Skins sowie 150 % simulierte Skalierung. Pro Debug/Any CPU `0.1.915` wurde erfolgreich gebaut.
- [x] ✅ Alternativen für bündige, aufklappbare Abschnitte der Kundenansicht bewerten. Die Studie vergleicht die DevExpress-Varianten und empfiehlt einen einheitlichen Abschnittskopf im `TableLayoutPanel`. [Studie zu den Abschnitten der Kundenansicht](Kundenansicht-Abschnitte-Studie.md)
- [x] ✅ Stammdaten, Geschäftspartner, Tags, Anschriften, Kontaktpersonen, Fachabschnitte und Dokumente verwenden das gemeinsame `CollapsibleSection`-UserControl mit DevExpress-`SimpleButton`. Die Titel und Feldbeschriftungen beginnen bündig. Mehrere Abschnitte können gleichzeitig offen bleiben und verwenden eine gemeinsame Wertespalte.
  Elf Pro-Hintergrundtests prüfen Ausrichtung, Bearbeitungsentwürfe, Tags, Dokumente und Designer-Verträge. Die Renderprüfung umfasst gefüllte und leere Dokumentlisten, Ladefehler, schmale Fenster, große Schrift, helle und dunkle Skins sowie 150 % simulierte Skalierung. App und Console wurden in Pro Debug/Any CPU mit deaktivierter COM-Registrierung gebaut.
- [x] ✅ Abschnittsköpfe öffnen ihre Inhalte nach Abschluss des Klickhandlers auf dem UI-Thread. Ein zweiter Klick oder eine programmatische Zustandsänderung kann ein ausstehendes Öffnen verwerfen. Drei gezielte Pro-Hintergrundtests prüfen die Plugin-Sektionen, die Dokumente und den Designer-Vertrag. App und Console wurden in Pro Debug/Any CPU gebaut.
- [x] ✅ Der Ladespinner bleibt über der Kundenansicht, während die Stammdaten hinter ihm aufgebaut werden. Beim Ausblenden sind Editor und Datensatzansicht bereits erstellt und die Ansicht ist bedienbar. Sieben Pro-Hintergrundtests prüfen den Übergang bei getrennt verzögerten Stammdaten und Dokumenten sowie Bereichswechsel und Ladefehler. Renderbilder belegen die Anzeige im hellen und dunklen Skin. App und Console wurden in Pro Debug/Any CPU gebaut.
- [x] ✅ Die Stammdatenansicht wird freigegeben, sobald Editor und Datensatzansicht bereit sind. Der Dokumentabruf läuft separat weiter. Sein Spinner steht im geöffneten Dokumentenabschnitt. Die Hintergrundprüfung hält den Dokumentabruf gezielt an und prüft währenddessen editierbare Stammdaten, den Erhalt des Entwurfs sowie das Zu- und Aufklappen ohne doppelten Abruf. App und Console wurden in Pro Debug/Any CPU gebaut.
- [x] ✅ Der gemeinsame Spinner bleibt beim Öffnen der Kundenansicht bis zum Abschluss der Stammdaten, Dokumente und aller verfügbaren Fachbereiche aktiv. Die Abrufe laufen asynchron. Ein fehlgeschlagener Abruf endet mit einem Hinweis im betroffenen Bereich. Die Hintergrundprüfung gibt getrennt verzögerte Abrufe nacheinander frei und prüft, dass der Spinner auch beim Bereichswechsel bis zum letzten Abschluss sichtbar bleibt.
- [x] ✅ E-Mails erscheinen ausschließlich im Tab des zugeordneten Gesprächs. Navigation, Ribbon und Automation bieten keine globale Nachrichtenansicht an. Der Mailabruf und die Cache-Verwaltung im Ribbon bleiben erreichbar und aktualisieren bei Bedarf den ausgewählten E-Mail-Tab des Gesprächs.
- [ ] Den gemeinsamen G1-Fall mit derselben Rufnummer in zwei Testmandanten durchführen. Den zweiten Treffer wählen, eine Notiz speichern, die App neu starten und Mandant, Besitzer, Kontakt und Notiz in der Historie kontrollieren.

  - [x] ✅ Vorprüfung für den aktuellen Pro-Debug-Build `0.1.921` abgeschlossen. Sieben isolierte Tests bestätigen die ausdrückliche Zuordnung über mehrere Treffer, Kontakt und Mandant in der Historie, die gespeicherte Notiz beim Wiederöffnen sowie das Verhalten ohne eindeutige Zuordnung. SHA-256 der App-DLL `3BC0F94DAEFAFBEED97957CB009AC6567D314024BC7127F23E8031199AE52B77`. Lokaler Prüflog `.artifacts/g1-preflight-current-build.log`. Die Live-Abnahme mit zweitem Anschluss und den freigegebenen Testmandanten bleibt offen.

  - [x] ✅ National übermittelte SIP-Rufnummern mit der für eingehende Anrufe konfigurierten Länderregion abgleichen. Der Test mit der nationalen G1-Rufnummer ergibt vier Treffer in Musterfirma und einen in Musterfirma Klon. Bei der Mehrdeutigkeit bleibt die Auswahl offen. Die Stammdaten des Klon-Treffers wurden über das Pro-Plugin erfolgreich geladen.
  - [x] ✅ Den asynchronen Telefon-Cache-Aufbau beim Start mit Fortschrittsbalken und Mandantenfortschritt in der Statusleiste sowie Abschlussmeldung im Log versehen. Der Hintergrundtest mit beiden Testmandanten hat beide Caches aktualisiert.
  - [x] ✅ Beim Programmstart die automatische Datenbankpflege abwarten und anschließend die Telefon-Caches der ausgewählten, berechtigten Mandanten im Hintergrund füllen oder aktualisieren. Wird die Datenbank erst später eingerichtet, prüft die Wartung nach dem kurzen Prüfintervall erneut.
  - [x] ✅ Die Telefonbedienung aus dem Gesprächs-Tab ausblenden und Treffer dort mit Mandant, Rolle und Name zur ausdrücklichen Auswahl anbieten. Die Auswahl im Feld speichert direkt die Zuordnung und lädt die Fachbereiche. Der automatisierte Test prüft Auswahl und Notiz nach dem Auflegen sowie den gespeicherten Mandanten und Kontaktschlüssel einschließlich Besitzer.
  - [x] ✅ Bei einem eindeutigen Treffer den Gesprächs-Tab aktivieren und zuletzt verwendete Unteransichten pro Benutzer wiederherstellen. Der Live-Anruf vom 04.12.2026 um 15:57 wurde automatisch dem Testkunden in Musterfirma Klon zugeordnet. Die Aktivierung des Gesprächs-Tabs, die Stammdatenanzeige und die Wiederherstellung des Fachbereichs sind im Shell-Test nachgewiesen.
  - [x] ✅ In Pro Aufträge, Bestellungen, Top-Artikel und Projekte nach dem ersten Abruf pro Mandant, Geschäftspartner und Zeitraum im Arbeitsspeicher wiederverwenden. Unter Einstellungen → Allgemein stellt 0 Minuten den ausgeschalteten Standard dar. Die Aktion 15 Minuten setzt einen Startwert. Einstellungen, Ablauf, Mandantentrennung und Verbindungswechsel sind automatisiert geprüft.
  - [x] ✅ Die Laufzeitprüfung pro Zugriff und die Cache-Invalidierung bei Schreibvorgängen am LxOutlook-Connector orientieren. Frische Daten bleiben bei einer Änderung zwischen positiven Cache-Dauern nutzbar. Ausschalten beginnt eine neue Cache-Generation. Pro verwirft die Fachbereichsdaten des betroffenen Geschäftspartners vor dem Schreiben.
  - [x] ✅ Für den Live-Vergleich Cache-Treffer und Abrufe beim Pro-Datenadapter über einen zuschaltbaren EventSource-Provider erfassen. Die Ereignisse enthalten die Datenart ohne Rufnummer, Mandant oder Geschäftspartner.
  - [x] ✅ Die Fachbereiche-Cache-Diagnose im G1-Lauf direkt ins Pro-Log schreiben. Bei aktivierter Diagnose protokolliert die Desktop-App Anforderung, Anzeige, Abbruch oder Fehler pro Fachansicht und übernimmt Cache-Treffer und Lexware-Abrufe aus dem Plugin.
  - [x] ✅ Trefferauswahl und Gesprächsaktionen unter den Untertabs anordnen. Der Render-Test prüft, dass die obere Kante der Tabs beim Wechsel zu Notizen und zurück an derselben Stelle bleibt.
  - [x] ✅ Stammdaten und jede verfügbare View des Wawi-Plugins erhalten einen eigenen Untertab direkt im Gesprächs-Tab. Im Anrufdialog öffnet ein Doppelklick auf einen Treffer den Gesprächs-Tab mit den Stammdaten im Hauptfenster, auch nach dem Auflegen. Sobald die Zuordnung gespeichert ist, blendet der Gesprächs-Tab die Trefferauswahl aus. Bei einem eindeutigen eingehenden Treffer laden die Views einschließlich Dokumente automatisch. Beim Zurückwechseln wird der zuletzt gewählte Untertab wiederhergestellt.
- [x] ✅ Die betroffenen Projekte und Anwendungshosts in der vorgesehenen Debug-Konfiguration bauen. Nachweise im Neuaufbau-Plan verlinken und abgeschlossene Phasen abhaken.
  Pro App und Console wurden regulär mit Debug und Any CPU ohne Warnungen und Fehler gebaut. Die Desktop-App für den G1-Lauf ist `WawiCallPro.App.Pro.exe` mit Dateiversion `0.1.0.807`. SHA-256 der zugehörigen DLL ist `D78E8677ADAAC47853161825AC2879DE6DF965140AE09A2F86287DDD0072FF05`.

Für den gemeinsamen G1-Fall sind zwei freigegebene Testmandanten im selben Pro-Testlauf und dieselbe vom zweiten Anschluss übermittelte Rufnummer erforderlich. Beide Mandanten vor dem Anruf im Telefon-Cache vollständig aktualisieren. Die manuellen Schritte für Auswahl, Notiz, Neustart und Historie stehen im [Neuaufbau-Plan](Neuaufbau-Plan.md).

## Bezug

- [Neuaufbau-Plan mit G1-Abnahme](Neuaufbau-Plan.md)
- [DevExpress WindowsUIButtonPanel](https://docs.devexpress.com/WindowsForms/DevExpress.XtraBars.Docking2010.WindowsUIButtonPanel._members)
- [DevExpress NavigationFrame](https://docs.devexpress.com/WindowsForms/DevExpress.XtraBars.Navigation.NavigationFrame._members)
