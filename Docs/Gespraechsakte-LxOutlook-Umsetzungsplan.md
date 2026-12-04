# Gesprächsakte im Stil von LxOutlook

Der Gesprächs-Tab im Hauptfenster erhält die Leiste aus der Vorlage unmittelbar unter seinem Titel. Jede Schaltfläche zeigt genau eine View des aktiven Wawi-Plugins. Für Kunden lautet die Reihenfolge **Stammdaten · Aufträge · Top-Artikel · Offene Posten · Zahlungsverhalten · Umsatzentwicklung · Projekte**. Es gibt keinen Sammeltab „Fachbereiche“. Notizen und E-Mails bleiben daneben als Gesprächsfunktionen erreichbar, außerhalb der sieben Segmente der Kundenleiste.

Die SVGs sind schematische Skizzen mit fiktiven Daten. Sie zeigen Anordnung, Blickführung und Bedienabläufe. Die Darstellung in WawiCallPro entsteht mit nativen WinForms- und DevExpress-Controls im aktiven Skin. Die LxOutlook-Referenz vom 04.12.2026 um 20:27:11 gibt Reihenfolge und Hervorhebung der Leiste vor. [Bisheriger Umsetzungsplan](Anruf-Fachbereiche-Plan.md)

## Entwürfe

![Entwurf der Gesprächsakte mit segmentierter Leiste, Stammdaten, Anschriften und Kontaktpersonen](Bilder/Gespraechsakte/stammdaten.svg)

![Entwurf Aufträge mit ausgewählter Auftragsbestätigung und aufgeklappten Artikelpositionen](Bilder/Gespraechsakte/auftraege.svg)

![Vier Entwürfe für Offene Posten, Umsatzentwicklung, Zahlungsverhalten und Projekte. Jede Karte steht für eine eigene View.](Bilder/Gespraechsakte/statistik.svg)

![Entwurf Top-Artikel mit Diagramm, Anteilen und Belegzugriff](Bilder/Gespraechsakte/top-artikel.svg)

![Entwurf der Einstellungen für Darstellung und Diagramme](Bilder/Gespraechsakte/einstellungen.svg)

## DevExpress-Control-Schema

![Schematische Zuordnung nativer Controls zu Leiste, Stammdaten, Aufträgen, Statistik und Einstellungen](Bilder/Gespraechsakte/devexpress-controls.svg)

| Bereich | Ausgewählte Controls und Einbau | DevExpress-Dokumentation |
| --- | --- | --- |
| Leiste und View-Wechsel | `PanelControl` als skinfähiger Träger. Darin platziert ein WinForms-`TableLayoutPanel` je View einen `CheckButton`. Gleiches `GroupIndex` gruppiert die Schaltflächen. Die Shell hält den aktiven Button und `NavigationFrame.SelectedPage` synchron. Der Frame bringt keine eigene sichtbare Navigation mit. Pfeiltasten und Umbruch in der Leiste behandeln. | [CheckButton](https://docs.devexpress.com/WindowsForms/DevExpress.XtraEditors.CheckButton._members), [NavigationFrame](https://docs.devexpress.com/WindowsForms/DevExpress.XtraBars.Navigation.NavigationFrame._members) |
| Mehrfachtreffer | Durchsuchbares `LookUpEdit` mit schlanken Anzeigespalten für Mandant, Rolle, Name und Nummer. `SearchMode.AutoSearch` gezielt für die Suche aktivieren. Wenn im Gespräch nur eine knappe Auswahlliste benötigt wird, Editor ohne Eingabe-Caret konfigurieren. Gewählte Zuordnung direkt speichern. | [LookUpEdit-Eigenschaften](https://docs.devexpress.com/WindowsForms/DevExpress.XtraEditors.Repository.RepositoryItemLookUpEdit._properties) |
| Stammdaten | `XtraScrollableControl` für die vertikal wachsende View. Je Abschnitt ein `PanelControl` mit `SimpleButton` als Kopf für Auf-/Zuklappen und einem `TableLayoutPanel` als Inhalt. In der Anzeige `LabelControl` mit Ausrichtung und Zeilenumbruch verwenden. Die Feldmatrix bestimmt im Bearbeitungsmodus `TextEdit`, `MemoEdit`, `LookUpEdit`, `DateEdit` oder `SpinEdit`. `ToggleSwitch` schaltet „Weitere Daten“. | [XtraScrollableControl](https://docs.devexpress.com/WindowsForms/DevExpress.XtraEditors.XtraScrollableControl._members), [Editoren und Controls](https://docs.devexpress.com/WindowsForms/401381) |
| Aufträge und Bestellungen | `GridControl` mit `GridView` für Köpfe und je expandierter Zeile eine Detail-`GridView` für Positionen. Master-Detail-Beziehung über die Positionsliste des Auftrags. Native Expand-Schaltfläche und natives Find Panel nutzen. Der Suchpfad über nachgeladene Bestände ist Teil der Abnahme. | [GridControl](https://docs.devexpress.com/WindowsForms/DevExpress.XtraGrid.GridControl), [GridView](https://docs.devexpress.com/WindowsForms/DevExpress.XtraGrid.Views.Grid.GridView._members), [Find Panel](https://docs.devexpress.com/WindowsForms/8869) |
| Dokumente, offene Posten und Projekte | Jeweils `GridControl` mit schlanker `GridView` und eingebauter Suche. Beleg oder Projekt per Doppelklick bzw. Enter in die passende Detailansicht öffnen. Das Statusfeld zeigt Text und kann zusätzlich eine fachliche Farbe erhalten. | [GridView](https://docs.devexpress.com/WindowsForms/DevExpress.XtraGrid.Views.Grid.GridView._members), [Find Panel](https://docs.devexpress.com/WindowsForms/8869) |
| Statistik und Top-Artikel | `ChartControl` mit Ring für Anteile, Linie für Umsatz und Balken für Zahlungsverhalten. Diagrammauswahl per `CalcHitInfo` auflösen und die zugehörigen Belege im Grid filtern. Für Artikelanteile `RepositoryItemProgressBar` in der Grid-Spalte nutzen und `TreeMapControl` als optionale Darstellungsform vorsehen. | [Chart Control](https://docs.devexpress.com/WindowsForms/8117), [ChartControl-Methoden](https://docs.devexpress.com/WindowsForms/DevExpress.XtraCharts.ChartControl._methods), [TreeMapControl](https://docs.devexpress.com/WindowsForms/DevExpress.XtraTreeMap.TreeMapControl._members), [Editoren und RepositoryItems](https://docs.devexpress.com/WindowsForms/401381) |
| Einstellungen und Statistikfilter | `DateEdit` für Von/Bis, `LookUpEdit` für längere datenbasierte Listen und gruppierte `CheckButton` für wenige feste Optionen. `ToggleSwitch` für Legende, Animationen und Tooltips, `TrackBarControl` für die Schriftgröße. Je Einstellungsgruppe ein `TableLayoutPanel`. | [DevExpress-Editoren](https://docs.devexpress.com/WindowsForms/401381), [CheckButton](https://docs.devexpress.com/WindowsForms/DevExpress.XtraEditors.CheckButton._members) |

`RoundedSkinPanel` rundet laut DevExpress im WXI-Skin. Der Standardentwurf verwendet daher `PanelControl` mit Skin-Darstellung und verzichtet auf eine skinübergreifende Sonderzeichnung. `NavigationFrame` bleibt ein Container für genau eine sichtbare Plugin-View. Das Layout der Leiste, Karten und Footer wird mit `TableLayoutPanel` aufgebaut. [RoundedSkinPanel](https://docs.devexpress.com/WindowsForms/DevExpress.XtraEditors.RoundedSkinPanel)

## Phase 0 · Referenz und Iststand

- [x] ✅ Screenshots mit `OutlookBlazorAddin.Web/Pages/Home.razor`, `wwwroot/css/app.css` sowie den Einstellungen und Statistikbereichen im Referenzrepo `D:\Application-Development\OutlookBlazorAddin` verglichen. Datenbereiche und Cache-Schnittstellen im LxOutlook-Connector in `DataServiceContracts.cs` und `LexwareApiDataServiceClient.cs` gesichtet.
- [x] ✅ WawiCallPro-Ausgangspunkt festgehalten. `CallDetailsPage` verwendet heute DevExpress-Untertabs. Stammdaten und Dokumente kommen bereits aus dem Plugin. Pro liefert Aufträge, Top-Artikel nach Menge und Projekte. Offene Posten, Zahlungsverhalten und Umsatzentwicklung sind im Plugin-Katalog als Platzhalter reserviert. [Lexware-Datenquellen](Lexware-Stammdaten-und-Dokumente.md)
- [x] ✅ DevExpress-Optionen für Leiste, Karten und Diagramme geprüft und Bildentwürfe erstellt. Die folgenden Punkte dokumentieren ausstehende Implementierung und Abnahme.
- [x] ✅ Die Control-Auswahl mit dxdocs abgeglichen und das Control-Schema bebildert. Darstellung und Bedienung der nativen Controls bleiben im Prototyp zu prüfen.

## Phase 1 · Leiste und Gesprächswechsel

- [ ] Die Leiste mit den ausgewählten Controls prototypisch bauen. Die Maßtabelle zeigt das Referenzraster für den Vergleich in Phase 7. Auswahl, Abstände und beschriftete Segmente im aktiven Skin prüfen.
- [ ] Bei knappem Platz ganze Segmente in eine zweite Zeile umbrechen und Höhe aus der bevorzugten Größe ableiten. Reihenfolge von links nach rechts beibehalten, Pfeiltasten und Tab-Reihenfolge prüfen. Bei Lieferanten „Bestellungen“ beziehungsweise „Einkäufe“ verwenden, wenn das zuständige Plugin die jeweilige View liefert. Sobald alle sieben Kunden-Views implementiert und für den Mandanten freigegeben sind, entspricht die Ansicht vollständig der Vorlage.
- [ ] Tab-Wechsel und Zuordnung nach der folgenden Übergangstabelle umsetzen. Filter, Zeilenauswahl und Entwürfe am jeweiligen Gespräch und Treffer halten. Bei asynchronen Ergebnissen Gesprächs-ID, vollständigen Partnerschlüssel und aktuelle Zuordnung prüfen.

### Referenzraster der Leiste

Das Raster beschreibt die Skizze bei 96 DPI und Referenzschrift. Die Koordinaten beginnen am Rand der Leiste. Die Implementierung leitet die bevorzugte Größe aus Text, Skin und DPI ab.

| Merkmal | Schemamaß |
| --- | --- |
| Träger | 1.110 × 76 px, Eckenradius 12 px, Kontur 1 px, Grundfarbe im hellen Referenzdesign `#D9E6F0` |
| Innenfläche | x = 5 bis 1.105, y = 5 bis 71. Einreihig 1.100 × 66 px, ohne Fuge zwischen Segmenten |
| Aktive Kachel | Segmentbreite × 66 px, Radius 10 px, Fläche `#FFFFFF`, Text `#152B41`. Text horizontal und vertikal zentriert |
| Segmente von links | Stammdaten 147 px · Aufträge 119 px · Top-Artikel 130 px · Offene Posten 165 px · Zahlungsverhalten 208 px · Umsatzentwicklung 210 px · Projekte 121 px |
| Segmentbeginn relativ zum Träger | 5 · 152 · 271 · 401 · 566 · 774 · 984 px |
| Inhalt unter der Leiste | 16 px Abstand im Referenzlayout. Der Inhaltsbereich folgt der tatsächlichen Höhe der Leiste |

Bei ausreichender Breite stehen alle sieben Segmente in einer Zeile. Wenn die gemessene Breite für die native Schrift und Skin-Innenabstände nicht reicht, brechen ganze Segmente von links nach rechts um. Dunkle Skins behalten Kontrast und Fokusindikator mit passenden Skinfarben. Die Abnahme verwendet je einen Vergleichsausschnitt mit aktiven Stammdaten und aktiven Aufträgen.

### Tab-Wechsel und gespeicherter Bereich

| Auslöser | Hauptfenster und Zuordnung | Angezeigte View |
| --- | --- | --- |
| Neuer Anruf mit genau einem Treffer | Treffer automatisch übernehmen, Gesprächs-Tab aktivieren und passende Kundendaten sofort laden | Stammdaten |
| Neuer Anruf mit mehreren Treffern | Auswahl im Anrufdialog. Im Gesprächs-Tab eine kompakte Auswahl nur anbieten, solange die Zuordnung offen ist | Bis zur Wahl Zuordnungsstatus |
| Doppelklick auf eine Trefferzeile im Anrufdialog oder Auswahl im Gesprächs-Tab | Zuordnung sofort speichern und denselben Gesprächs-Tab im Hauptfenster aktivieren. Nach Erfolg Auswahl in beiden Wegen abschließen, ohne zweiten Auswahlschritt | Stammdaten des gewählten Treffers |
| Wechsel zu einem bereits geöffneten Gespräch | Laufende oder gespeicherte Zuordnung beibehalten | Letzte View dieses Gesprächs einschließlich Filter und Auswahl |
| Wiederöffnen eines zugeordneten Gesprächs aus der Historie | Gespeicherten Mandanten, Geschäftspartner und Kontakt verwenden | Letzte ausdrücklich gewählte globale View, sofern das Plugin sie anbietet. Sonst Stammdaten |
| Cache-Aktualisierung | Offene Ergebnisse aktualisieren. Eine vorhandene manuelle Zuordnung bleibt bis zur ausdrücklichen Änderung erhalten | Aktive View und Eingaben bleiben erhalten |

Nur ein ausdrücklicher Klick oder eine Tastaturauswahl auf der Leiste speichert den globalen View-Schlüssel benutzerbezogen und dauerhaft. Die automatische Anzeige von Stammdaten überschreibt ihn nicht. Klicks vom Anrufdialog aktivieren das Hauptfenster einmalig. Wenn der Speichervorgang scheitert, bleibt die Auswahl im Anrufdialog erhalten und zeigt den Fehler. Für dieselbe Gesprächs-ID wird genau ein Haupt-Tab verwendet.

## Phase 2 · Plugin-Verträge und Darstellungszustände

- [ ] Ausgehend von `IWawiCallPluginViews`, `IAsyncWawiCallPluginViews`, `IPartyRecordDirectory` und `IPartyDocumentSource` pro Bereich fachliche Interfaces ableiten und per DI bereitstellen. Jede View erhält dieselbe explizite Identität aus Mandant, Rolle, Geschäftspartner, gegebenenfalls Kontakt und Gespräch. Pro verwendet den Quantarix Lexware API Client, FinOffice den Adapter für `Quantarix.Pcfk.DataAccess`. Die Shell verwaltet Navigation und Lebensdauer. Datenabfragen, Zuordnung und Produktbesonderheiten bleiben im Plugin.
- [ ] Für jede Datenquelle im Plugin-Katalog nachweisen, welche Views und Schreibfunktionen vorhanden sind. Technische Platzhalter erst nach bestandenem Datenquellennachweis freigeben. Erfolgreich leere Antworten, fehlende Berechtigung und Abruffehler verständlich darstellen. Stammwerte aus dem gültigen Telefonindex zuerst anzeigen und im Hintergrund aktualisieren. Anfragen für die übrigen Views priorisiert starten und beim Wechsel der Zuordnung abbrechen. Lade- und Fehlerfeedback in der View bzw. Statuszeile anzeigen. Vorhandene Inhalte bleiben dabei sichtbar.
- [ ] Cache pro Produkt, Installation, Mandant, Geschäftspartner, Bereich und Zeitraum trennen. Bestehende Dauer und Invalidierung verwenden. Schreibvorgänge und einen manuellen Neuabruf beim betroffenen Datensatz berücksichtigen. Keine Daten aus einem vorherigen Treffer im neuen Kontext anzeigen.

## Phase 3 · Editierbare Stammdaten

- [ ] Eine Kopfkarte mit Name, Rolle, Nummer, Gruppe, E-Mail, Tags und Bemerkung gestalten. Anschriften und Kontaktpersonen in aufklappbaren Karten mit Anzahl, klarer Typbeschriftung und eigenen Bearbeiten-Aktionen anordnen. Weitere Daten zeigt Zahlungsdaten, Kundenpreisliste, Rechnungsstellung, Zahlungskonditionen, Dokumente und Freifelder. Den Dokument-Tab über diese Karte öffnen, damit der Abschnitt erreichbar ist, ohne die sieben Segmente zu erweitern.
- [ ] Statische Oberflächen als designerfähige WinForms-`UserControl`-Teilklassen mit `.cs`, `.Designer.cs` und `.resx` anlegen. Innerhalb der Karten `TableLayoutPanel` mit gemeinsam ausgerichteten Label- und Wertspalten verwenden. Für die Anzeige `LabelControl` und eindeutige SVG-Aktionen, für die Bearbeitung je Feld `TextEdit`, `MemoEdit`, `LookUpEdit`, `DateEdit` oder `SpinEdit`. Karten mit `PanelControl` und aufklappbarer Kopfzeile als `SimpleButton`. `ToggleSwitch` für „Weitere Daten“. Schrift, Umbruch und Abstände an die Referenz angleichen. [DevExpress-Editoren](https://docs.devexpress.com/WindowsForms/401381)
- [ ] Stammdaten grundsätzlich bearbeitbar machen. Pro Abschnitt direkt in den Bearbeitungsmodus wechseln und dort **Speichern** und **Abbrechen** anbieten. Nummer, technische Kennungen und rein lesbare Kennzahlen bleiben Labels. Für Firma, Person, Notiz, Anschriften und Kontakte den Schreibpfad je Produkt prüfen. Weitere editierbare Felder wie Tags, Freifelder und Konditionen mit geeigneten Plugin-Fähigkeiten freigeben. Konflikte mit einer zwischenzeitlichen Änderung melden und den Entwurf erhalten. Schreib- und Berechtigungsfälle mit Testmandanten nachweisen.
- [ ] Suche „Aktuelle Ansicht durchsuchen“ auf den tatsächlich sichtbaren Bereich beziehen. Für Beleg-, Projekt- und Dokument-Grids das eingebaute Find Panel verwenden. Für Stammdaten über ein Suchfeld nur durch zugängliche Karten filtern und passende Abschnitte öffnen. Trefferzustand, Auswahl und Benutzereingaben beim Bereichswechsel erhalten.
- [ ] Die Feldmatrix je Edition, Rolle und Abschnitt abnehmen. Jede schreibbare Feldgruppe mit gültigem Wert, ungültigem Wert, Abbruch, Konflikt und erneutem Abruf prüfen. Nach erfolgreicher Änderung ausschließlich betroffene Cache-Einträge invalidieren.

### Feldmatrix für Pro und Financial Office

„Offen“ bezeichnet einen noch ausstehenden Adapter- oder Roundtrip-Nachweis. Die vorhandene Anschriftenbearbeitung ist in beiden Plugins als Teilfähigkeit deklariert. Welche Felder die jeweilige Schreiboperation übernimmt, vor der UI-Freigabe durch Speichern und erneutes Lesen belegen. Die Plugin-Fähigkeit wird pro Feldgruppe und Kundentyp ausgewertet.

| Felder | Pro · Quelle und Schreibstand | FinOffice · Quelle und Schreibstand | Editor und Abnahme |
| --- | --- | --- | --- |
| Kunden-/Lieferantennummer, Rolle, Mandant | Geschäftspartner-ID und Geschäftsnummer aus API-Lesevertrag. Anzeige | Partnerdatensatz und interne ID aus Kunden-/Lieferantenadapter. Anzeige | Labels. Identität bleibt beim Speichern stabil |
| Firma, Anrede, Titel, Vor- und Nachname, Zusatz | Geschäftspartner und zugehörige Hauptanschrift. Teilfähigkeit für Anschriften, übrige Feldzuordnung offen | Hauptanschrift aus `FinOfficePartyAddresses`, Firma und Namensfelder vorhanden. Teilfähigkeit, übrige Felder offen | TextEdit und Lookup für Anrede. Pflichtfelder getrennt für Firma und Privatperson prüfen |
| Matchcode, Kundengruppe, Aktivstatus, Bemerkung | Matchcode und Kommentar im API-Modell. Feldbindung und Schreibpfad offen | Partneradapter um verifizierte Felder erweitern. Lesen und Schreiben offen | TextEdit, LookUpEdit, ToggleSwitch und MemoEdit. Gültige Gruppe, Textgrenzen und leere Bemerkung prüfen |
| Straße, Hausnummer/Zusatz, PLZ, Ort, Land | Rechnungs- bzw. Bestellanschrift, Liefer- und Zusatzanschriften aus `ProPartyAddresses`. Hauptanschrift teilweise schreibbar, übrige Wege offen | Haupt- und Lieferanschrift aus `FinOfficePartyAddresses`. Hauptanschrift teilweise schreibbar, Zusatzanschriften und deren Bearbeitung prüfen | TableLayoutPanel je Anschrift, Länder-Lookup. Postleitzahl als Text, Anschrifts-ID und Typ erhalten |
| Telefon, Mobil, Fax, E-Mail, Rechnungs-E-Mail | Kommunikationsfelder der jeweiligen Anschrift. Schreibumfang je Anschrift offen | Hauptanschrift liefert Telefon 1/2, Fax, E-Mail und Rechnungs-E-Mail. Mobil und Schreibumfang je Rolle prüfen | TextEdit. Eingabeformat erhalten, Telefonnummer zusätzlich für Telefonindex normalisieren. Leeren und mehrere Nummern prüfen |
| Kontaktperson · Name, Anrede, Titel, Position, Abteilung, Bemerkung, Erreichbarkeit | `contactPersons` am Geschäftspartner mit Zuordnung zur Anschrift. Schreiben offen | Beziehung `fk_kunde2kontaktperson`. Vollständigkeit und Schreibpfad je Feld prüfen | Eigene Kontaktkarte mit TextEdit, MemoEdit und Anschrifts-Lookup. Beim Speichern Kontakt-ID und Partnerbindung prüfen |
| Zahlungsziel, Skonto, Zahlungsart, Bankdaten | Zahlungsbedingungen im API-Modell. Zahlungsart, Bankdaten und Schreibrechte separat nachweisen | Felder und Rechte über Pcfk-Adapter nachweisen | LookUpEdit für Konditionen, Zahleneditor für Tage und Prozent. Bankdaten berechtigungsabhängig maskieren, bei Bearbeitung IBAN validieren |
| Preisgruppe und Kundenpreise | Pro-Preisgruppe und Detailabruf als Kandidaten. Schreibpfad offen | Preisgruppen und kundenspezifische Preise im Pcfk-Adapter prüfen | Preisgruppe via Lookup, Preise in GridView. Währung, Preisbasis und Dezimalstellen prüfen |
| Tags und Freifelder | Freifelder im API-Modell. Metadaten, Schreibpfad und Tag-Quelle getrennt nachweisen | Typisierte Freifelder und Tag-Quelle über Adapter nachweisen | Editor nach Feldtyp. Auswahllisten, Dezimalwerte und bewusstes Leeren prüfen |
| Dokumente | `OrderData.documents` in Vorgängen. Anzeige | `PcfkDokumentRepository.GetByKundeAsync`. Anzeige | GridView. Beim Öffnen erneut Mandant und Berechtigung prüfen |

## Phase 4 · Aufträge, Top-Artikel und Projekte

- [ ] Aufträge mit Datum, Nummer, Status und Betrag in einem DevExpress-`GridControl` mit `GridView` zeigen. Zugehörige Positionen als Master-Detail-Ansicht mit Artikel, Menge, Einheit und vorhandenen Preisen anbieten. Belegauswahl, Filter und Spaltenlayout erhalten.
- [ ] Den Auftragsentwurf mit aufgeklappter Detailzeile abnehmen. Der Kopf zeigt Anzahl sowie Zeitraum. Die Masterzeile enthält Belegnummer, Belegdatum, Status und Betrag mit Währung. Die Detailzeile zeigt Positionsnummer, Artikelnummer, Bezeichnung, Menge, Einheit, Einzelpreis und Zeilensumme, sofern geliefert. Pro übernimmt die vorhandenen Positionen aus `ProPartyOrders` (`ordersWithOffsetPaging`), FinOffice aus `FinOfficePartyOrders` (`fk_auf_view` und `fk_plst_view`). Status- und Preisfelder separat nachweisen. Fehlende Werte mit „–“ anzeigen. Aufklappen per Maus und Tastatur, einen Beleg ohne Positionen und eine lange Artikelbezeichnung prüfen. Das Find Panel bleibt Bestandteil des Grids.
- [ ] Die vorhandenen Top-Artikel **nach bestellter Menge je Einheit** beibehalten, bis die Umsatzvariante pro Plugin nachgewiesen ist. Für das LxOutlook-Ziel zusätzlich **Umsatz nach Artikel** aus Rechnungen abzüglich Gutschriften und Stornos ableiten. Weitergeführte Vorstufen nicht doppelt zählen. Brutto, Netto und Rohertrag nur bei belegbarer Datenbasis darstellen. Aus Artikel- oder Diagrammauswahl zu den zugehörigen Belegen führen. Umsatzanteil im Grid als beschrifteten `RepositoryItemProgressBar` anzeigen.
- [ ] Projekte mit Nummer, Bezeichnung, Beschreibung und Status anzeigen. Pro-Zuordnung über den verifizierten Geschäftspartner, FinOffice nach Adapterfähigkeit. Direkt zugeordnete und über Vorgänge ermittelte Projekte fachlich erklären und deduplizieren. „Status unbekannt“ als eigene Kategorie führen. Auswahl im Ring oder Balken auf die Projektliste anwenden.

## Phase 5 · Offene Posten, Zahlungsverhalten und Umsatz

- [ ] **Offene Posten** aus autoritativen Restbeträgen und Belegstatus ableiten. Fälligkeitsdatum aus dem Beleg übernehmen; bei fehlendem Datum die fachlich gültigen Beleg- oder Kundenkonditionen heranziehen und berechnete Fälligkeit kenntlich machen. Teilzahlungen, Gutschriften, Stichtag, Altersklassen und Währungen mit Testbelegen prüfen. Summenkachel, Fälligkeitsring und filterbare Belegliste verwenden.
- [ ] **Zahlungsverhalten** anhand vollständiger Zahlung und Zahlungsziel auswerten. Vorzeichen der Abweichung, Stichprobengröße, Durchschnitt, Median und Pünktlichkeitsquote gemeinsam mit den Bezugszeiträumen festlegen. Offene und teilweise bezahlte Belege als separate Status ausweisen. Ohne belastbare Zahlungsdaten keine Quote berechnen. Abweichung in Tagen und Quote in Prozent als zwei Diagramme anzeigen, darunter die Rechnungen.
- [ ] **Umsatzentwicklung** nach Von/Bis, Monat oder Quartal sowie Netto/Brutto darstellen. Umsatz aus Rechnungen abzüglich definierter Gutschriften und Stornos berechnen. Auftragswert und offene Restbeträge als eigene Reihen mit klarer fachlicher Bedeutung führen. Offene Beträge nach aktuellem Belegstand und historische offene Salden getrennt behandeln. Keine Währungen zusammenzählen. Klick auf Zeitraum bzw. Datenpunkt zeigt dieselben Belege, aus denen dieser Wert berechnet wurde.
- [ ] Die Statistikregeln gegen LxOutlook-Connector und Lexware-Belege im selben Mandanten abgleichen. Pro-Fälligkeit, Zahlung und Belegfortführung sowie die entsprechend verfügbaren Pcfk-Quellen separat protokollieren. Für fehlende Fähigkeiten Status statt geschätzter Werte zeigen.
- [ ] Die folgenden Sollwerte zuerst mit isolierten Fixtures prüfen. Anschließend die benötigten Felder pro Produkt mit freigegebenen Lexware-Testbelegen lesen und Quelle, Mandant, Feldnamen und Zuordnung im Abnahmenachweis festhalten.

### Datenquellen und Berechnung

| Kennzahl | Lexware Pro · Referenz und benötigte Werte | FinOffice · erforderlicher Nachweis | Berechnung und Belegliste |
| --- | --- | --- | --- |
| Offene Posten und Fälligkeit | LxOutlook `IsOpenReceivable` und `MapOpenItem` auf Vorgängen. Im Pro-Plugin Restbetrag, Belegstatus, Datum, Fälligkeit, Konditionen und Währung aus der API nachweisen | Pcfk-Belegkopf und Offene-Posten-/Zahlungszuordnung per Adapter verifizieren. Der vorhandene Auftragsabruf liefert dafür keine Restbeträge | Gebuchte offene Forderungen je Währung summieren. Verrechnete Gutschriften stecken bereits im Restbetrag. Fälligkeit aus Beleg, ersatzweise aus Belegdatum plus gültigem Zahlungsziel. Klassen sind künftig, heute, 1–30, 31–60, 61–90, über 90 Kalendertage und unbekannt |
| Ø Abweichung, Median, Pünktlichkeitsquote | LxOutlook `BuildPaymentBehavior` nutzt Rechnungen, Kundenkonditionen, `PaymentDate` und Bezahltstatus. Datum der vollständigen Zahlung mit Testbelegen prüfen | Belegzuordnung und letzter Zahlungseingang, der die Rechnung ausgleicht, im Pcfk-Adapter nachweisen | Vollständig bezahlte Rechnungen mit belegtem Zeitpunkt und Fälligkeit berücksichtigen. Abweichung = Kalendertag der vollständigen Zahlung minus Fälligkeit. ≤ 0 zählt als pünktlich. Gruppierung nach Zahlungsdatum, Nenner ist die Zahl ausgewerteter Rechnungen. Ohne auswertbare Rechnung sind Quote, Ø und Median unbekannt |
| Umsatz und Auftragswert | LxOutlook `GetCustomerMonthlyRevenuesAsync`, Aufträge und Belegfortführung. Pro-API für Belegtyp, Buchungsstatus, Netto/Brutto, Währung und Gutschrift-/Stornobezug prüfen | Pcfk-Belegkopf, Typen und Fortführungsbeziehung prüfen. Vorhandenes `FinOfficePartyOrders` liefert Basisdaten für Auftragsbestätigungen, Beträge separat nachweisen | Umsatz je Rechnungs-/Gutschriftdatum und Währung. Gebuchte Rechnungen positiv, eigenständige Gutschriften negativ. Ungültig stornierte Belege ausschließen. Bei gebuchtem Gegenbeleg den Originalbeleg und die negative Buchung je einmal werten. Auftragsbestätigungen bilden eine eigene Reihe. Zeitraum inkl. Von/Bis, technisch als halboffenes Intervall. Drilldown enthält genau die verwendeten Belege |
| Restbeträge in der Umsatzansicht | Dieselben Daten wie Offene Posten | Dieselben Daten wie Offene Posten | Aktuell offene Beträge nach Belegzeitraum gruppieren und entsprechend beschriften. Historische Salden nur bei belegbarer Zahlungs- und Korrekturhistorie zum jeweiligen Stichtag darstellen |
| Umsatz nach Artikel | LxOutlook `GetCustomerArticleRevenuesAsync` als Referenz. Gebuchte Belegpositionen, Artikel-ID, Nachlass, Währung und korrekturbezogene Positionen prüfen | Pcfk-Positionsadapter und Artikelbezug für gebuchte Rechnungen und Korrekturen prüfen | Nach stabiler Artikel-ID und Währung gruppieren, dokumentierte Nettopositionswerte mit Vorzeichen addieren. Umsatzanteil relativ zum Gesamtumsatz derselben Währung. Ring und Treemap brauchen positive Einzelwerte. Bei negativen Artikelsalden den Saldo in Tabelle und Balken zeigen |
| Projektstatus | `ProPartyProjects` und LxOutlook `GetCustomerProjectsAsync` als Vergleich für direkte Zuordnung und Belegbezug | `FinOfficePartyProjects` mit zugehörigen Projekt-IDs und tatsächlichen Statusfeldern prüfen | Projekt-IDs pro Partner deduplizieren, Anzahl pro Status durch alle eindeutigen Projekte teilen. Unbekannter Status bleibt im Nenner |

Fehlender Betrag, fehlende Währung oder unklare Zuordnung sperren die betroffene Auswertung bis zur Klärung. Fehlende Fälligkeit lässt den offenen Betrag in der Gesamtsumme und weist ihn der Klasse „unbekannt“ zu. Eine fehlende vollständige Zahlung schließt den Beleg aus der Pünktlichkeitsquote aus. Lieferantendaten erhalten eigene fachliche Regeln, bevor Kundenkennzahlen dort freigegeben werden.

### Synthetische Testbelege und erwartete Ergebnisse

Bezugszeitraum Januar bis März 2026, Stichtag 31.03.2026, Beträge in EUR, soweit angegeben. Die Fälle gelten für beide Adapter. Die Kennungen bezeichnen Fixtures und werden erst bei der Live-Abnahme realen freigegebenen Testbelegen zugeordnet.

| Fixture | Eingangsdaten | Erwartetes Ergebnis |
| --- | --- | --- |
| R-101 · Januarrechnung | 10.01., fällig 31.01., vollständig bezahlt 29.01., Artikel A, netto 100,00, brutto 119,00 | Zahlung −2 Tage, pünktlich, Rest 0,00. Januarumsatz +100,00 netto |
| R-102 · Rechnung im Februar | 05.02., fällig 20.02., vollständig bezahlt 28.02., Artikel A, netto 200,00, brutto 238,00 | Zahlung +8 Tage, verspätet, Rest 0,00. Februarumsatz +200,00 netto |
| R-103 · Teilzahlung | 10.03., fällig 20.03., Artikel B, netto 300,00, brutto 357,00. Zahlung 100,00, verrechnete Gutschrift G-103 über 59,50 brutto | API-Rest 197,50, 11 Tage überfällig. Märzumsatz +300,00 netto aus R-103, keine vollständige Zahlung |
| G-103 · Gutschrift | 15.03., Artikel B, netto −50,00, brutto −59,50, Referenz R-103 | Märzumsatz −50,00 netto. Restbetrag von R-103 bleibt bei 197,50 |
| R-104 · Kein Zahlungsziel | 25.03., netto 50,00, brutto und offen 59,50, Artikel A. Weder Fälligkeitsdatum noch gültige Kondition | Offene Posten +59,50 in „unbekannt“. Märzumsatz +50,00 netto. Kein Eintrag in der Pünktlichkeitsquote |
| R-105 · Berechnete Fälligkeit | 25.03., Belegziel 14 Tage, kein Fälligkeitsdatum. Artikel A, netto 100,00, brutto und offen 119,00 | Fälligkeit 08.04. als berechnet markieren. Stichtag noch nicht fällig. Märzumsatz +100,00 netto |
| A-101 und S-101 · Belegkette | Auftragsbestätigung A-101 netto 100,00 als Vorstufe von R-101. S-101 unwirksam stornierte Rechnung über netto 80,00 ohne Buchung | Auftragswert +100,00 in eigener Reihe. Die beiden Belege erhöhen den Umsatz um 0,00 |
| W-101 · zweite Währung | 50,00 USD offener Rest, getrennte Währungsquelle | Eigener USD-Block, keine Addition zur EUR-Summe |
| P-01 bis P-03 · Projekte | P-01 abgeschlossen und zweimal referenziert, P-02 offen, P-03 ohne Status | Drei eindeutige Projekte. Jede Statusklasse enthält 1 Projekt bzw. ein Drittel |

Die EUR-Gesamtsumme offener Posten beträgt **376,00 €**. Das Zahlungsbeispiel ergibt **2** auswertbare Zahlungen, **3 Tage** Durchschnitt, **3 Tage** Median und **50 %** pünktliche Zahlungen. Die Netto-Zeitreihe lautet Januar **100,00 €**, Februar **200,00 €**, März **400,00 €**. Q1 ergibt **700,00 € netto** und **833,00 € brutto**. Artikel A erreicht **450,00 € netto**, Artikel B **250,00 € netto**. Der Drilldown für März zeigt R-103, G-103, R-104 und R-105. Je ein zusätzlicher Grenzfall prüft „heute fällig“, einen gebuchten Storno-Gegenbeleg über −80,00 € zu einer Rechnung über +80,00 € und den leeren Zustand ohne Zahlungsdaten.

## Phase 6 · DevExpress Charts und Benutzereinstellungen

- [ ] `ChartControl` mit `DoughnutSeriesView` für Anteile, `BarSeriesView` für Vergleiche, `LineSeriesView` und `AreaSeriesView` für Trends verwenden. `BubbleSeriesView` nur dort anbieten, wo eine zusätzliche fachlich verständliche Größenvariable existiert. Für Top-Artikel optional `TreeMapControl` mit positiven Umsatzanteilen bereitstellen. Negative Beträge im Beleg-Grid und in geeigneten Balken oder Linien zeigen. Diagramme und Grid erhalten dieselben Daten. [DevExpress Charts](https://docs.devexpress.com/WindowsForms/8117), [TreeMapControl](https://docs.devexpress.com/WindowsForms/DevExpress.XtraTreeMap.TreeMapControl._members)
- [ ] Eine gemeinsame Chart-Bindung für Legende, Tooltip, Animation und Farben aus dem aktiven Skin aufbauen. Farbe zusätzlich durch Text oder Symbol erklären. Leere Bereiche zeigen einen verständlichen Zustand. Chart-Auswahl und Tastaturbedienung im Beleg-Grid spiegeln. Tabellen und Diagramme für lange Namen, kurze Listen und große Datenmengen prüfen.
- [ ] In `FrmSettings` eine designerfähige Ansicht für die verfügbaren Ansichten und Diagramme ergänzen. Fachlich, Theme, Pastell und Kontrast als Diagrammpaletten anbieten. Als Standard sieht die Referenz Ringe für Offene Posten, Top-Artikel und Projekte, eine Linie für Umsatz und Balken für Zahlungsverhalten vor. Monat/Quartal, Legende, Animationen und Tooltips als lokale Darstellungseinstellungen speichern. Startansicht und Nettopreise, Suchfeld, Pfeiltasten, Tags und Abo-Vorlagen nur für tatsächlich unterstützte Funktionen anbieten. Der Gesprächsmandant bleibt an die Zuordnung gebunden.

## Phase 7 · Abnahme und Nachweise

- [ ] Leiste bei 96 DPI mit dem Schema vergleichen. Segmentreihenfolge, gut erkennbare Auswahl und gleichmäßige Abstände abnehmen. Kleinere Fenster, größere Schrift, 125/150/200 % DPI, hellen und dunklen Skin, Fokus, Tastaturbedienung und Umbruch gezielt prüfen. Bearbeitung, Beleglisten und Charts mit leeren, typischen und umfangreichen Daten rendern.
- [ ] Live-G1 getrennt für eindeutige Zuordnung und Mehrfachtreffer durchführen. Doppelklick aus dem Anrufdialog bei im Hintergrund liegendem Hauptfenster, genau einen aktiven Gesprächs-Tab und Wegfall der erneuten Auswahl prüfen. Stammdaten beim Erstöffnen, die View beim Zurückwechseln und die globale Wahl nach einem Neustart kontrollieren. Typ und Anzahl der Anschriften und Kontakte sowie den Dokumentabruf prüfen. Einen Stammdatenwert in einem freigegebenen Testdatensatz speichern, neu abrufen und Konfliktfall prüfen.
- [ ] Offene Beträge, Pünktlichkeitsquote, Artikelumsatz und Umsatzzeitreihe mit einem festgelegten Satz von Lexware-Belegen abgleichen. Testfälle für Gutschrift, Storno, Teilzahlung, fehlendes Zahlungsziel, Monat/Quartal sowie Netto/Brutto festhalten. Pro regulär in Debug bauen; FinOffice auf ausdrücklichen Auftrag separat bauen und prüfen. Pro abgeschlossenem und validiertem Punkt einen eigenen Commit anlegen und erst dann `[x] ✅` mit Nachweis setzen.
