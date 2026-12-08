# WawiCallPro per COM bedienen und erweitern

Stand 30.11.2026, Quellstand a1df28e. ✅ kennzeichnet abgeschlossene Bestandsaufnahme oder nachgewiesene Arbeit. Offene Punkte bleiben als Checkbox stehen und erhalten nach bestandener Abnahme ein ✅.

Der größte Nutzen liegt in der Anrufsteuerung aus einem anderen Programm. WawiCallPro kann per COM bereits eine Nummer im Wähldialog vorbelegen, sie direkt wählen, den Gesprächszustand abfragen und auflegen. Für eine Telefonintegration im CRM wären als Nächstes eingehende Anrufe, die Anrufannahme und der direkte Sprung zum passenden Vorgang sinnvoll.

## ✅ Welche Formulare und Ansichten sind heute aufrufbar?

Für die laufende Installation liefert `GetViewsJson()` die verfügbaren View-IDs. `ShowView(viewId, contextJson)` öffnet eine Ansicht als Auftrag. Ohne Kontext kann der zweite Parameter leer bleiben.

| Aufruf oder View-ID | Anzeige und erforderlicher Kontext |
|---|---|
| `Show()`, `home` | Hauptfenster anzeigen bzw. Startseite aufrufen. |
| `ShowDial(number, companyKey)`, `dial` | `FrmDial` mit Mandant öffnen. `ShowDial` belegt zusätzlich die Nummer vor. Der Benutzer startet den Anruf im Dialog. `ShowView("dial", …)` erwartet `companyKey` im JSON. |
| `caller` | Anrufersuche. Optional `{"callId":"…"}` für ein aktives Gespräch. |
| `history`, `call` | Gesprächshistorie bzw. ein aktives oder gespeichertes Gespräch. `call` benötigt `{"callId":"…"}`. |
| `parties` | Gemeinsame Kunden- und Lieferantensuche, sofern das Plugin diesen Arbeitsbereich unterstützt. |
| `ShowCustomer(companyKey, customerNumber)`, `ShowSupplier(companyKey, supplierNumber)` | Stammdaten des eindeutigen Geschäftspartners im passenden Mandanten öffnen. Nummern als Strings mit führenden Nullen übergeben. |
| `plugin:<id>` | Pluginansicht aus dem Viewkatalog mit `companyKey` und genau einer Kunden- oder Lieferantennummer. `plugin:master-data` öffnet die lesenden Stammdaten. Lexware Pro und FinOffice bieten mit `plugin:orders` und `plugin:top-items` zwei angebundene Master-Detail-Ansichten. |
| `settings`, `plugin`, `settings-wawi` | Zentraler `FrmSettings`, Pluginverwaltung bzw. Warenwirtschaftszugang. `settings-wawi` wird angeboten, wenn das Plugin eine Einstellungsseite bereitstellt. |
| `settings-general`, `settings-hotkeys`, `settings-sip`, `settings-sip-advanced`, `settings-database` | Allgemein, Tastenkürzel, SIP-Konto, erweiterte SIP-Optionen und Datenbankeinstellungen. |
| `settings-audio`, `settings-audio-levels`, `settings-phone-cache`, `settings-cache-sources`, `settings-phone-matching`, `settings-auto-answer`, `number-diagnostics`, `settings-mail` | Audiogeräte, Aufnahme/Lautstärken, Telefon-Cache, Cachequellen, Stammnummernabgleich, Autoabnahme, Nummerndiagnostik und Office/Mail. |
| `database` | `FrmDatabaseSetup`. Öffnet den Einrichtungsassistenten zur interaktiven Bedienung. |
| `recording-inventory`, `announcements` | Aufnahmebestand und Ansagenverwaltung als modale Dialoge öffnen. Beide Aufrufe verwenden einen leeren Kontext. |
| `audio-convert`, `audio-mix` | Die Werkzeuge zum Umwandeln und Mischen von Audiodateien mit leerem Kontext öffnen. |
| `log`, `help`, `about` | Log-Fenster, Hilfe und `FrmUeber`. |

E-Mails werden im zugeordneten Gespräch angezeigt. Der frühere Aufruf `ShowView("mail", …)` liefert `NotSupported`.

COM stößt hier die Navigation an. Eingaben, Speichern, Assistentenschritte und andere Aktionen in den Ansichten bedient der Benutzer. Bei einem blockierenden Dialog kann ein konkurrierender Aufruf `Busy` liefern. Fachansichten setzen die jeweilige Lizenz-, Plugin- und Mandantenfreigabe voraus. [Viewkatalog](../WawiCallPro.App/Hosting/Automation/AppAutomationCatalog.cs) · [Fensterrouting](../WawiCallPro.App/MainForm.Automation.cs) · [COM-Anleitung](COM-Automation-Anleitung.md)

## ✅ Welche Funktionen sind heute fernsteuerbar?

| Funktion | COM-V1-Aufruf und Ergebnis |
|---|---|
| App- und SIP-Status lesen | `GetStatus()` liefert unter anderem Startzustand, Sichtbarkeit, SIP-Zustand und Fehlercode. Aktivierung und Statusabfrage können fensterlos erfolgen. |
| Mandanten und Ansichten ermitteln | `GetCompaniesJson()` und `GetViewsJson()` liefern die Kataloge. Mandantenschlüssel aus dem Katalog übernehmen. |
| SIP anmelden | `ConnectTelephony()` startet einen Auftrag. Erfolg setzt die SIP-Registrierung voraus. |
| SIP abmelden | `DisconnectTelephony()` startet einen Auftrag. Ein aktives Gespräch sperrt die Abmeldung mit `Busy`. |
| Anrufen | `Dial(number, companyKey, requestId)` startet den Rufaufbau fensterlos. Der erfolgreiche Auftrag liefert die `CallId`. Ob die Gegenstelle angenommen hat, zeigt der Gesprächszustand. Bei unklarem Ergebnis den bestehenden Auftrag prüfen und für dieselbe Wählabsicht dieselbe Request-ID verwenden. |
| Gesprächszustand lesen | `GetCall(callId)` liefert ID und Zustand eines bekannten Gesprächs. |
| Aktuelle Gespräche finden | `GetCurrentCallsJson()` aus der V2-Erweiterung liefert Call-ID, Richtung und Zustand aktiver Gespräche. |
| Auflegen | `HangUp(callId)` beendet ein aktives Gespräch per Auftrag. |
| Aufträge prüfen | `GetOperation(operationId)` liefert Zustand, Fehlercode, Meldung und gegebenenfalls `CallId`. Auftrags-ID und Gesprächs-ID haben unterschiedliche Aufgaben. |

In Pro lautet die ProgID `WawiCallPro.Pro.Application.1`, in FinOffice `WawiCallPro.FinOffice.Application.1`. SIP-Anmeldung, SIP-Abmeldung, direktes Wählen und Weiterleiten benötigen die standardmäßig ausgeschaltete Profilfreigabe unter **Einstellungen → Allgemein**. Die technische COM-Abnahme mit Test-Doubles und nativen x86-/x64-Clients ist dokumentiert. Diese Bestandsaufnahme beruht auf Quellcode und vorhandenen Nachweisen. Die Live-Abnahme mit Fachquelle, SIP-Gegenstelle und Audio ist als eigener Prüfschritt eingeplant. [COM-Vertrag](../WawiCallPro.Automation.Contracts/Contract/Automation.idl) · [Telefonieadapter](../WawiCallPro.App/Hosting/Automation/AppAutomationTelephony.cs) · [Technische Abnahme](COM-Automation-Phase8-Abnahme.md)

## Ausbauphasen

### Phase 0 – ✅ Bestand und Lücken erfasst

- [x] ✅ V1-Methoden und registrierte View-IDs mit App-Routing und dokumentierter Abnahme abgeglichen.
- [x] ✅ Vorhandene, über COM noch nicht aufrufbare Dialoge und fehlende Telefonieoperationen erfasst und priorisiert.

### Phase 1 – Anrufen aus dem vorgesehenen Fremdprogramm abnehmen

- [x] ✅ Die SQLite-Kommunikationsdatenbank des Pro-Profils am 30.11.2026 gesichert und über die reguläre Debug-Pro-Konsole von Schema 15 auf 16 aktualisiert. Der anschließende separate Statusabruf meldet `Current`, angewendete Versionen 1–16 und keine ausstehenden Migrationen.
- [x] ✅ SIP-Anmeldung nach dem Schema-Update bestätigt. Zwei Pro-Starts am 30.11.2026 meldeten um 16:51:22 und 17:48:14 „SIP-Konto angemeldet“. Der erneute lesende Datenbankabruf meldet Schema 16 als `Current`. Falls `DatabaseNotReady` erneut erscheint, unter **Datenbank → Datenbank einrichten** die Arbeitsplatzzuordnung prüfen. [SIP-Diagnose](../WawiCallPro.Utilities/Operations/SipRegistrationMessages.cs)
- [x] ✅ Historienpersistenz für einen zum Wählen berechtigten, lokal noch fehlenden Mandanten korrigiert. Der gemeinsame Wählpfad registriert den autorisierten Mandanten vor dem Rufaufbau in der Kommunikationsdatenbank. Der native Debug/Pro-Test am 30.11.2026 bestätigte einen fehlenden Mandanteneintrag vor dem Ruf und genau einen beendeten, angenommenen Historieneintrag mit passender Call-ID und Mandantenzuordnung danach. Die 29 gezielten Tests decken auch den Aufruf der Detailansicht nach Neustart mit isolierten Daten ab. Die beim ersten Live-Lauf abgewiesenen Beobachtungen wurden für diesen Nachweis nicht nachträglich eingespielt. [Wählpfad](../WawiCallPro.App/Hosting/AppTelephonyService.cs) · [Regressionstest](../WawiCallPro.App.Tests/Shell/AppShellTests.ComHeadlessCalls.cs)
- [x] ✅ Fensterlosen Statusabruf mit Windows Script Host x86 und x64 gegen die aktuelle Pro-App im isolierten Profil geprüft. Beide Clients nutzten einen Host ohne Formular und ohne SIP-Anmeldung. Alle 18 nativen Lebensdauerprüfungen bestanden. Lokaler Nachweis in `.artifacts/com-phase1/lifetime-20261130-180540/results.json`.
- [x] ✅ Der native `ShowDial`-Aufruf aus Windows Script Host x64 öffnete in Pro am 30.11.2026 das Fenster **WawiCallPro – Anrufen** für den Testmandanten. Der Auftrag war erfolgreich und lieferte keine Call-ID. Der isolierte UI-Test bestätigte die Übergabe der Nummer in das Rufnummernfeld ohne Wählversuch.
- [x] ✅ Den Wähldialog auf eine kleinere Mindestgröße gebracht. Im Debug/Pro-Renderlauf passten Wähltasten, Rufnummer, Mandant und Aktionen bei 10-Punkt-Schrift in 324 × 434 Pixel. Beide Tabs wurden auch mit großer Schrift, dunklem Skin und simulierter Skalierung geprüft. Neun gezielte Tests und der reguläre Debug/Pro-Build bestanden.
- [ ] Im sichtbaren Live-Wähldialog Nummer und Mandant am Feld ablesen. Das Fenster wurde im nativen Lauf erkannt. Der Desktop-Zugriff zur Feldprüfung wurde vom Computer-Use-Tool nicht freigegeben.
- [x] ✅ Test-Kundenstammdaten in Musterfirma per COM geöffnet. Die Pro-API meldete HTTP 400, weil sie `inactive` bei Kunden und Lieferanten sowie `businessPartnerId` bei zusätzlichen Kundenanschriften ablehnte. Der Adapter wiederholt Leseabfragen nach dieser eindeutigen Feldvalidierung mit der unterstützten Feldauswahl. Beide Rollen wurden live abgefragt. Der eindeutige Testkunde wurde per `ShowCustomer` aus Windows Script Host x64 im regulären Debug/Pro-Host angezeigt. Auftrag `Succeeded`, App- und Konsolenbuild sowie 93 Pro-Adaptertests bestanden. [Stammdatenadapter](../WawiCallPro.Plugins.Lexware.Pro/Directory/ProPartyDirectory.cs)
- [x] ✅ Mit freigegebener Testgegenstelle in Debug/Pro über Windows Script Host x64 direkt gewählt. `Dial` lieferte einen erfolgreichen Auftrag und eine separate Call-ID. `GetCall` meldete `Connected`; nach erfolgreichem `HangUp` meldete es `Ended`.
- [ ] Sprache in beiden Richtungen mit der Testgegenstelle praktisch prüfen.
- [x] ✅ Fehlende Profilfreigabe, ungültigen Mandantenkontext, fehlende SIP-Registrierung, laufendes Gespräch und Wiederholung derselben Request-ID mit isolierten Test-Doubles geprüft. Die gezielte Debug/Pro-Suite vom 30.11.2026 bestand 44 Fälle zu Startmodus, Fachzugriff, Telefonie, Deduplizierung und Gesprächspersistenz. [Telefonieprüfungen](../WawiCallPro.App.Tests/Automation/AppComTelephonyTests.cs) · [Mandantenprüfungen](../WawiCallPro.App.Tests/Automation/AppComBusinessTests.cs) · [Deduplizierung](../WawiCallPro.App.Tests/Automation/AppComTelephoneLifetimeTests.cs)

### Phase 2 – ✅ Eingehende Gespräche erkennen und bedienen

`AnswerCall(callId)` und `RejectCall(callId)` erweitern V2 um die Dispatch-IDs 15 und 16. Sie liefern eine Auftrags-ID und setzen die lokale, standardmäßig deaktivierte Freigabe für eingehende Gespräche voraus. Erfolg setzt einen eingehenden Ruf im Zustand `Ringing` voraus. Unbekannte oder bereits beendete Gespräche liefern `NotFound`, andere unzulässige Zustände `CallStateConflict`. Die Freigabe gilt auch für `HangUp`, solange ein eingehender Ruf noch nicht angenommen wurde.

Der erweiterte Late-Binding-Vertrag verwendet `IApplicationV2` auf denselben ProgIDs. Die IIDs, Signaturen und Dispatch-IDs von V1 bleiben gültig. `GetCurrentCallsJson()` erhält Dispatch-ID 14. Es liefert JSON mit `SchemaVersion: 1` und `Items` mit `Id`, `Direction` und `State`. Beendete und fehlgeschlagene Gespräche fallen aus der Liste. Für ihre letzte Beobachtung steht `GetCall(callId)` während der Lebensdauer des SIP-Snapshots zur Verfügung. Die Abfrage hat dieselbe Zugriffsschranke wie `GetCall`; vor der Betriebsbereitschaft gilt `NotReady`. Der Abruf startet weder SIP noch eine Ansicht.

- [x] ✅ `GetCurrentCallsJson()` liefert Call-ID, Richtung und Zustand aller aktiven Gespräche. Native x86- und x64-Clients konnten den Katalog im regulären Debug/Pro-Host fensterlos abrufen. 24 COM-Vertragstests und sieben App-Telefonietests bestanden. Sie prüfen unter anderem das minimale Datenformat, die Zustände und das Herausfallen beendeter Gespräche sowie die unveränderten V1-Signaturen.
- [x] ✅ `AnswerCall` und `RejectCall` verwenden den gemeinsamen SIP-Dienst und eine separate, standardmäßig deaktivierte Profilfreigabe unter **Einstellungen → Allgemein**. Debug/Pro-Tests bestätigten die getrennte Freigabe, gültige und ungültige Call-IDs, bereits angenommene und beendete Gespräche sowie die Ablehnung durch die UI vor der COM-Annahme. Die Einstellungsseite wurde mit unterschiedlichen Breiten, Schriftgrößen, Skins und simulierter DPI-Skalierung im Hintergrund gerendert.
- [x] ✅ PowerShell-Client für das lesende Polling unter [`Watch-WawiCallPro.ps1`](../scripts/ComExamples/Watch-WawiCallPro.ps1) bereitgestellt. Mit nativem WSH x64 und x86 im regulären Debug/Pro-Build geprüft. Acht x64-Abfragen zeigten den Übergang von `Starting` zu `Ready`, vier x86-Abfragen meldeten `Ready`. Das Fenster blieb verborgen, SIP stand auf `Stopped`. Eine unbekannte Call-ID lieferte `0x8004A101`.
- [x] ✅ Zwei Hintergrundläufe mit `Watch-WawiCallPro.ps1 -Incoming` am regulären Debug/Pro-Host bestanden. Beim lokalen SIP-Anruf über `127.0.0.1` erkannten x86 und x64 dieselbe Call-ID ohne Vorgabe mit `Incoming / Ringing`. Nach Ablauf der Klingelzeit meldeten beide `LeftCatalog`, und `GetCall` bestätigte `Ended`. Im letzten Lauf bestanden alle elf Prüfungen einschließlich null App-Fenstern und Bereinigung der Testregistrierung. Nachweis in `.artifacts/com-call-catalog/20261201-194322/results.json`.
- [x] ✅ 18 native PowerShell-Prüfungen im regulären Debug/Pro-Host mit isolierter SIP-Gegenstelle auf `127.0.0.1` bestanden. Für die beobachteten Call-IDs erhielt die Gegenstelle beim Annehmen `200 OK` und beim Ablehnen `603 Decline`. Genau eine parallele Annahme aus x86/x64 war erfolgreich. Der zweite Auftrag meldete `CallStateConflict`. Beendete und unbekannte Call-IDs lieferten `NotFound`. Die Tests beobachteten `Connected` und `Ended` ohne App-Fenster oder physische Audiogeräte. Nachweis in `.artifacts/com-incoming-control/20261201-195510/results.json`.

### Phase 3 – ✅ Funktionen während eines Gesprächs und SIP-Abmeldung

`SendDtmf(callId, digit)` erweitert V2 um Dispatch-ID 17. Die Funktion verwendet dieselbe lokale Zugriffsschranke wie die bestehende Gesprächssteuerung. Sie nimmt genau ein Tonwahlzeichen an und liefert einen Auftrag mit der Call-ID. Zulässig sind `Connected` und `Held`.

`SetMicrophoneMuted(callId, muted)` erhält Dispatch-ID 18 und einen COM-Boolean. Die Funktion verwendet dieselbe Zugriffsschranke und gilt für `Connected` und `Held`. Sie setzt den Zustand der angegebenen Gesprächssitzung explizit.

`HoldCall(callId)` erhält Dispatch-ID 19. Der Auftrag setzt `Connected` voraus und ist erfolgreich, wenn der SIP-Peer das Halten bestätigt hat und das Gespräch auf `Held` gewechselt ist.

`ResumeCall(callId)` erhält Dispatch-ID 20. Der Auftrag setzt `Held` voraus und liefert nach der SIP-Bestätigung ein Gespräch im Zustand `Connected`.

`TransferCall(callId, destination)` erhält Dispatch-ID 21. Der Auftrag verlangt die lokale Freigabe für SIP-Anmeldung, Wählen und Weiterleiten sowie einen verbundenen oder gehaltenen Anruf. Er prüft die Rufnummer oder SIP-Adresse und meldet, ob der SIP-Peer das REFER akzeptiert hat. Den weiteren Gesprächszustand liefert `GetCall`.

`DisconnectTelephony()` erhält Dispatch-ID 22. Die SIP-Abmeldung verlangt dieselbe lokale Freigabe wie die SIP-Anmeldung. Der SIP-Dienst entscheidet unter seiner bestehenden Synchronisierung, ob ein Gespräch aktiv ist. In diesem Fall liefert der Auftrag `Busy`. Anmeldestatus und Gespräch bleiben erhalten. Ohne aktives Gespräch endet die lokale SIP-Anmeldung mit `Stopped`.

- [x] ✅ DTMF per `SendDtmf` über den vorhandenen Telefoniedienst angebunden. Der native Debug/Pro-Hintergrundtest bestätigte `Signal=#` im richtigen SIP-Dialog und einen erfolgreichen Auftrag nach `200 OK` auf das SIP INFO. Klingelnde und beendete Gespräche wurden abgewiesen. Nachweis in `.artifacts/com-dtmf/20261201-200133/results.json`.
- [x] ✅ Mikrofonzustand per `SetMicrophoneMuted` an derselben Call-ID geändert. PowerShell schaltete mit x64 stumm und gab mit x86 wieder frei. Der gemeinsame Audiostatus der isolierten Gesprächssitzung meldete `true` und danach `false`. Klingelnde und beendete Gespräche wurden abgewiesen. Der kombinierte Debug/Pro-Hintergrundtest mit DTMF bestand alle 28 Prüfungen. Nachweis in `.artifacts/com-microphone/20261201-200514/results.json`.
- [x] ✅ `HoldCall` für verbundene Gespräche angebunden. PowerShell beobachtete nach dem bestätigten Re-INVITE `Held` an derselben Call-ID. Ein zweites Halten lieferte `CallStateConflict`. Alle 22 Prüfungen des Debug/Pro-Hintergrundtests bestanden. Nachweis in `.artifacts/com-hold/20261201-200953/results.json`.
- [x] ✅ `ResumeCall` für gehaltene Gespräche angebunden. Ein nativer x86-Client löste ein bestätigtes Re-INVITE mit `sendrecv` aus. PowerShell beobachtete `Held → Connected` an derselben Call-ID. Eine Wiederholung lieferte `CallStateConflict`. Alle 26 Prüfungen bestanden. Nachweis in `.artifacts/com-resume/20261201-201242/results.json`.
- [x] ✅ `TransferCall` an den vorhandenen Blindtransfer angebunden. Native PowerShell-Clients prüften beide Zielformate im REFER, `486` als `PeerRejected`, `202` als angenommenen Auftrag und den weiter beobachtbaren ursprünglichen Gesprächszustand. Zwei ungültige Ziele lieferten `InvalidArgument`. Die Profilfreigabe und der klingelnde Zustand wurden mit Test-Doubles geprüft. Der getrennte SIP-Test bestätigte den vollständigen Hand-off an einen lokalen Zielteilnehmer. Alle 44 Prüfungen des kombinierten COM-Hintergrundtests bestanden. Nachweis in `.artifacts/com-transfer/20261201-201802/results.json`.
- [x] ✅ `DisconnectTelephony` an die lokale SIP-Freigabe gebunden. Der SIP-Dienst prüft unter derselben Sperre, unter der er neue Anrufe annimmt. Im PowerShell-Hintergrundtest meldete x86 für klingelnde, verbundene und gehaltene Gespräche jeweils `Busy`. Anmeldestatus und Call-ID blieben aktiv. Nach Gesprächsende bestätigte der SIP-Peer `REGISTER` mit Ablaufzeit 0. Der x64-Aufruf und seine Wiederholung waren erfolgreich. Alle 36 Prüfungen bestanden. Nachweis in `.artifacts/com-disconnect/20261201-202432/results.json`.

### Phase 4 – Direkteinstiege für Aufnahmen und Audio

- [x] ✅ `recording-inventory` und `announcements` im Viewkatalog veröffentlicht und an die vorhandenen Dialogfabriken angebunden. Isolierte Debug/Pro-Tests bestätigten, dass beide Dialoge mit dem Hauptfenster als Owner modal öffnen und der Auftrag nach der Anzeige zurückkehrt.
- [x] ✅ `audio-convert` und `audio-mix` verwenden die vorhandenen Dialogfabriken und Modalitätsprüfungen. Beide Einstiege wurden mit isolierten Debug/Pro-Tests geprüft. Den Audio-Selbsttest kann der Benutzer über `settings-audio` im Audiotab starten, wo die Geräteauswahl zur Verfügung steht.
- [x] ✅ Die vier Audio-View-IDs öffnen ausschließlich die vorhandenen Dialoge. Datei- und Aufnahmeaktionen bleiben dort bedienbar und verwenden die vorhandenen Abläufe. Der COM-Vertrag enthält dafür keine zusätzlichen Aktionen. [COM-Anleitung](COM-Automation-Anleitung.md)
- [x] ✅ Acht Debug/Pro-Hintergrundtests bestätigten `Busy` bei blockierendem Dialog und wiederholtem Aufruf sowie `NotSupported` bei fehlendem Dienst. Dabei blieb jeweils nur der bereits geöffnete Dialog erhalten.
- [ ] Die vier Audio-Direkteinstiege nach Absprache am sichtbaren Desktop abnehmen. [Dialogfabriken](../WawiCallPro.App/MainForm.AudioFiles.cs) · [Audioeinstellungen](../WawiCallPro.App/Views/Settings/SettingsPage.Audio.cs)

### Phase 5 – Bedarf aus CRM oder Warenwirtschaft aufnehmen ✅

`GetSipReadinessJson()` erhält Dispatch-ID 23 in V2. Der lesende Abruf liefert `SchemaVersion`, `SipState` und `Reason` aus gespeicherten Angaben und dem laufenden SIP-Zustand. Datenbankfehler werden aus der letzten SIP-Anmeldung übernommen, sobald diese geprüft wurde.

- [x] ✅ Bereinigte SIP-Bereitschaft per COM ergänzt. Native x86- und x64-PowerShell-Clients bestätigten `AccountMissing`, `NotRegistered`, `DatabaseNotReady` und `Ready`. Die bisherigen Anmeldeaufträge liefern weiterhin `NotReady`, und der neue Abruf liefert ausschließlich die dokumentierten drei Felder. Alle 24 Prüfungen des Debug/Pro-Hintergrundtests bestanden. Nachweis in `.artifacts/com-sip-readiness/20261201-203517/results.json`. [Telefonieadapter](../WawiCallPro.App/Hosting/Automation/AppAutomationTelephony.cs)
- [x] ✅ Gesprächshistorie nach UTC-Zeitraum und freigegebenem Mandanten über `QueryCallHistory` und `GetCallHistoryPageJson` abfragen. `ShowHistoryCall` öffnet das gespeicherte Gespräch anhand seiner Call-ID. Der native Debug/Pro-Hintergrundtest mit PowerShell bestätigte auf x64 und x86 die Seitengrenzen, den Ausschluss fremder und nicht zugeordneter Gespräche sowie die Auswahl der richtigen Zeile im ausgeblendeten Historienfenster. Nachweis in `artifacts/com-app/Pro/phase5-history-2/results.json`. [COM-Anleitung](COM-Automation-Anleitung.md#gesprächshistorie-abfragen-und-gespräch-öffnen)
- [x] ✅ `settings`, `settings-database`, `database` und `plugin` führen zu den vorhandenen Einstellungen, dem Datenbankassistenten und der Pluginverwaltung. Vier Debug/Pro-Tests bestätigten die Tab-Navigation, modales Öffnen und Schließen sowie die Sperre bei konkurrierender Navigation und veraltetem Pluginzugriff. Zugangsdaten, Schemaänderungen, Mailversand und Aufnahmeexport werden interaktiv bedient. Eine spätere Automatisierung braucht pro Aktion eine eigene Freigabe und Fehlerprüfung sowie eine eindeutige Zielauswahl. [Fensterrouting](../WawiCallPro.App/MainForm.Automation.cs)

### Phase 6 – Kunden- und Lieferantenansichten per COM öffnen

- [x] ✅ Acht Platzhalter über den vorhandenen Viewkatalog veröffentlicht. Isolierte App-Tests in Debug/Pro öffnen alle Ansichten per COM-Fassade für beide Rollen, mit explizitem Mandanten und führenden Nullen. Erneuter Aufruf aktiviert den vorhandenen Tab. Designerprüfung und gezielte Renderprüfung mit heller und dunkler Darstellung, großer Schrift und simulierter Skalierung bestanden.

Die IDs gelten für beide Rollen. Der Client ermittelt den Mandantenschlüssel über `GetCompaniesJson()` und prüft die verfügbaren Ansichten über `GetViewsJson()`. Der Aufruf aus einem anderen lokalen Windows-Programm öffnet den passenden Tab in WawiCallPro. COM liefert den Auftragszustand für das Öffnen des Tabs.

| View-ID | Vorgemerkter Inhalt |
|---|---|
| `plugin:orders` | Master-Detail von Aufträgen zu den darin enthaltenen Artikeln. |
| `plugin:purchases` | Einkäufe beim Lieferanten bzw. einem Kunden zuordenbare Einkäufe, soweit die Quelle sie verknüpft. |
| `plugin:master-data` | Lesende Stammdaten der jeweiligen Rolle. Nutzt dieselbe Ansicht wie `ShowCustomer` und `ShowSupplier`. |
| `plugin:top-items` | Master-Detail von Top-Artikeln zu den zugehörigen Aufträgen. |
| `plugin:projects` | Zugeordnete Projekte und deren Status. |
| `plugin:open-items` | Offene Forderungen oder Verbindlichkeiten nach Rolle. |
| `plugin:payment-behavior` | Zahlungshistorie und Zahlungsverhalten der jeweiligen Rolle. |
| `plugin:revenue-trend` | Umsatzentwicklung beim Kunden bzw. Einkaufsvolumen beim Lieferanten. |

COM-Kontext für einen Kunden ist `{"companyKey":"<Schlüssel>","customerNumber":"00123"}`. Für einen Lieferanten `supplierNumber` mit dessen Nummer einsetzen. Mit `GetOperation(operationId)` den Öffnungsauftrag bis zum Ergebnis abfragen.

- [x] ✅ Datenquellen, Anzeigegrenzen und Mandantenzuordnung für alle acht Ansichten festgelegt. Die Matrix unten vergleicht den Pro-API-Client, die FinOffice-Leserepositories und die vorhandenen Stammdatenadapter. Die Quellenanbindung und fachliche Abnahme bleiben eigene Punkte.
- [x] ✅ Lexware Pro, Aufträge zu Artikeln. Die Auswahl einer Auftragsbestätigung beim Kunden beziehungsweise einer Bestellung beim Lieferanten zeigt deren Positionen. Die Ansicht umfasst die letzten zwölf Monate einschließlich des heutigen Tages. Stornierte Belege sind ausgeschlossen. Die Debug/Pro-Adaptertests mit isoliertem HTTP-Transport, der Fensterentest mit wechselnder Zeilenauswahl und die nativen COM-Hintergrundtests auf x86 und x64 bestanden. [Testprotokoll](../artifacts/com-app/Pro/phase6-orders-linked-final/results.json)
- [x] ✅ Lexware Pro, Top-Artikel zu Aufträgen. Die Ansicht summiert bestellte Mengen der letzten zwölf Monate einschließlich des heutigen Tages je Artikel und Einheit. Sie gruppiert nach interner Artikel-ID oder ersatzweise nach Artikelnummer. Ausgewählte Artikel zeigen je Beleg die Summe ihrer Positionen derselben Einheit. Positionen ohne Artikelkennung, Einheit oder Menge bleiben aus der Rangliste. Die Hintergrundprüfung deckte getrennte Einheiten, mehrere Positionen pro Beleg, die Artikelauswahl und beide COM-Clientarchitekturen ab. [Testprotokoll](../artifacts/com-app/Pro/phase6-top-items-linked/results.json)
- [x] ✅ FinOffice, Aufträge zu Artikeln. Die Ansicht zeigt die Positionen zu Kunden-Auftragsbestätigungen und Lieferantenbestellungen der letzten zwölf Monate. Die schreibgeschützte Abfrage bindet Partner und Positionen über interne IDs im gewählten Mandanten. Fehlt das Erfassungsdatum, gilt das Belegdatum. Stornierte Belege bleiben ausgeschlossen. Die SQLite-Adaptertests und die native COM-Hintergrundprüfung auf x86 und x64 bestanden. [Testprotokoll](../artifacts/com-app/FinOffice/phase6-orders-linked/results.json)
- [x] ✅ FinOffice, Top-Artikel zu Aufträgen. Stammartikel, manuelle Artikel- und Datanorm-Positionen mit Artikelkennung, Menge und Einheit fließen in die Rangliste für die letzten zwölf Monate ein. Die Ansicht summiert getrennt je Artikel und Einheit und zeigt die zugehörigen Belege samt Teilmengen. Der Hintergrundtest über das FinOffice-Plugin und isolierte SQLite-Daten prüfte beide Ansichten, die Trennung von Stück und Kartons sowie den Ausschluss von Stornos und Alternativpositionen aus der Rangliste. Die COM-Aufrufe bestanden auf x86 und x64. [Testprotokoll](../artifacts/com-app/FinOffice/phase6-top-items-linked/results.json)
- [x] ✅ `plugin:master-data` an den vorhandenen lesenden Stammdateneinstieg angebunden. Debug/Pro-Tests bestätigten Kunden- und Lieferantenaufrufe mit führenden Nullen in ihrem jeweiligen Mandanten und die Wiederverwendung des passenden Tabs.
- [x] ✅ Einkäufe in Pro und FinOffice. Die Lieferantenansicht zeigt Bestellungen, Wareneingänge und Eingangsrechnungen der letzten zwölf Monate als getrennte Belegarten. Stornos bleiben ausgeschlossen. Für Kunden erklärt die Ansicht die fehlende verlässliche Zuordnung. Fehlende Quellen und ein erfolgreich geladener leerer Zeitraum erscheinen als eigene Meldungen. Adapter- und native COM-Hintergrundtests auf x86 und x64 bestanden. [Pro](../artifacts/com-app/Pro/phase6-purchases-linked/results.json) · [FinOffice](../artifacts/com-app/FinOffice/phase6-purchases-linked/results.json)
- [x] ✅ Projekte in Pro und FinOffice. Kundenprojekte sind direkt zugeordnet. Lieferantenprojekte werden nur über gültige Projektreferenzen auf nicht stornierten Einkaufsbelegen desselben Mandanten aus den letzten zwölf Monaten angezeigt. Die Ansicht zeigt den Projektstatus und meldet fehlende oder mehrdeutige Zuordnungen sowie nicht lesbare Quellen. Adapter-, Layout- und native COM-Hintergrundtests auf x86 und x64 bestanden. [Pro](../artifacts/com-app/Pro/phase6-projects-linked/results.json) · [FinOffice](../artifacts/com-app/FinOffice/phase6-projects-linked/results.json)
- [ ] Offene Posten, Zahlungsverhalten und Umsatzentwicklung anbinden. Je Rolle Definitionen für Beträge, Zahlungsstatus und Zeitaggregation festlegen und mit isolierten Testdaten prüfen.
- [ ] Die Fachansichten am sichtbaren Desktop abnehmen.

#### Native COM-Hintergrundtests

Der Debug/Pro-Test verwendet jeweils einen Kunden und einen Lieferanten mit der Nummer `0007` aus zwei isolierten Testmandanten. Pro Ansicht werden beide Rollen mit x86- und x64-Clients geöffnet. Der Test kontrolliert den aktiven Tab, den Mandanten, die Rolle und die Wiederverwendung des bestehenden Tabs. Das Hauptfenster bleibt vollständig transparent und erscheint nicht in der Taskleiste.

Einzelne Ansichten lassen sich mit `pwsh -File scripts/test-com-app.ps1 -PartyView orders` prüfen. Der Parameter `-PartyView` verwendet die View-ID ohne das Präfix `plugin:`.

- [x] ✅ `plugin:orders` · Aufträge zu Artikeln. Nachweis in `artifacts/com-app/Pro/phase6-orders-final/results.json`.
- [x] ✅ `plugin:purchases` · Einkäufe. Nachweis in `artifacts/com-app/Pro/phase6-purchases/results.json`.
- [x] ✅ `plugin:master-data` · Stammdaten. Nachweis in `artifacts/com-app/Pro/phase6-master-data-final/results.json`.
- [x] ✅ `plugin:top-items` · Top-Artikel zu Aufträgen. Nachweis in `artifacts/com-app/Pro/phase6-top-items-final/results.json`.
- [x] ✅ `plugin:projects` · Projekte. Nachweis in `artifacts/com-app/Pro/phase6-projects-final/results.json`.
- [x] ✅ `plugin:open-items` · Offene Posten. Nachweis in `artifacts/com-app/Pro/phase6-open-items-final/results.json`.
- [x] ✅ `plugin:payment-behavior` · Zahlungsverhalten. Nachweis in `artifacts/com-app/Pro/phase6-payment-behavior-final/results.json`.
- [x] ✅ `plugin:revenue-trend` · Umsatzentwicklung. Nachweis in `artifacts/com-app/Pro/phase6-revenue-trend-final/results.json`.

#### Datenquellen für die Fachansichten

| Ansicht | Pro | FinOffice | Zuordnung und Anzeige |
|---|---|---|---|
| Aufträge und Artikel | `ordersWithOffsetPaging` mit Rollen-, Nummern- und Datumsfilter sowie `positions` je Beleg | Parametrisierte Abfrage über `fk_kd_view`, `fk_auf_view` und `fk_plst_view` im schreibgeschützten Mandanten | Kundenseite mit Auftragsbestätigungen, Lieferantenseite mit Bestellungen. Positionen sind über den Beleg innerhalb desselben Mandanten zugeordnet. |
| Einkäufe | Paginierte Belegsuche mit exakter Lieferantennummer, Belegtypen und Erfassungsdatum | Schreibgeschützte Belegabfrage mit interner Lieferanten-ID, Rolle, Belegtyp und Zeitraum | Bestellungen, Wareneingänge und Eingangsrechnungen als getrennte Belegarten. Auf Kundenseite fehlt eine eindeutige Quellzuordnung. |
| Stammdaten | `ProPartyDirectory` | `FinOfficePartyDirectory` | Den bestehenden lesenden Einstieg mit Kunde oder Lieferant und genau einem Mandanten wiederverwenden. Gleichlautende Nummern anderer Rollen und Mandanten bleiben getrennt. |
| Top-Artikel und Aufträge | Artikelpositionen derselben paginierten Belegquelle | Interne Artikel-ID, Artikelnummer, Typ, Menge und Einheit aus `fk_plst_view` | Mengen je Artikel und Einheit aus den passenden Aufträgen aggregieren. Die Rangliste verwendet nur identifizierbare Artikelpositionen mit Menge und Einheit. |
| Projekte | Gefilterte Projektabfrage mit exakter Kundennummer oder eindeutiger Projektnummer aus Einkaufsbelegen | Schreibgeschützte Abfrage über `fk_prj_view` mit Kunden-ID oder Verknüpfung über `fk_auf_view.lProjektNr` | Anzeige nach direkter Kundenzuordnung oder belegter Verbindung über Einkaufsbelege im selben Mandanten. Bei Lieferanten begrenzt der Zeitraum die Einkaufsbelege. Der Projektstatus stammt aus der jeweiligen Projektquelle. |
| Offene Posten | Im geprüften API-Client ist keine belastbare Quelle für offene Forderungen oder Verbindlichkeiten belegt. | `PcfkOffenePostenRepository.GetOffeneByKundeAsync` mit interner Kunden-ID und Restbetrag. Eine Lieferantenquelle ist dort nicht belegt. | Restbeträge nur aus der OP-Quelle übernehmen. Bei fehlender Quelle „Nicht verfügbar“ anzeigen. |
| Zahlungsverhalten | Belegdatum, Zahlungsdatum und Zahlungsbedingungen als Beleginformationen | Beleg- und Zahlungsdatum in `PcfkAuftragView` | Zahlungsverhalten erst auswerten, wenn Fälligkeit, tatsächliche Zahlungen und Teilzahlungen quellenbezogen belegt sind. Ein leeres Zahlungsdatum gibt keine Auskunft über eine Verspätung. |
| Umsatzentwicklung | Rechnungs- und Gutschriftsbelege mit dokumentierter Bruttosumme, Steuer und Währung | Rechnungs- und Gutschriftsbelege mit den Summen und der Währung aus `PcfkAuftragView` | Kundenumsatz und Lieferanten-Einkaufsvolumen je Belegmonat und Währung berechnen. Gutschriften, Stornos und Teil-/Schlussrechnungen vor einer Summierung gegen isolierte Referenzdaten prüfen, damit Positionen nicht doppelt zählen. |

Die View erhält einen bereits aufgelösten Geschäftspartner mit Edition, Mandant, Rolle und interner ID. Der Pluginadapter prüft die Auswahl unmittelbar vor dem Laden und bei jedem Detailabruf erneut. Belegfilter verwenden parametrisierte Abfragen beziehungsweise API-Filter. Eine nicht unterstützte Ansicht zeigt den Grund an. Eine unterstützte Ansicht mit erfolgreicher, leerer Abfrage zeigt eine leere Trefferliste. COM liefert wie bisher die Auftrags-ID für das Öffnen des Tabs. [Mandantenprüfung](../WawiCallPro.App/Hosting/Automation/AppAutomationBusinessAccess.cs) · [Pro-Stammdaten](../WawiCallPro.Plugins.Lexware.Pro/Directory/ProPartyDirectory.cs) · [FinOffice-Stammdaten](../WawiCallPro.Plugins.Lexware.FinOffice/Directory/FinOfficePartyDirectory.cs)

Für Vertragserweiterungen bleiben bestehende V1-Signaturen, IIDs und Dispatch-IDs stabil. Neue Methoden und Fehlersemantik vor Umsetzung versionieren und dokumentieren. Registrierung weiterhin benutzerbezogen unter HKCU. Pro abgeschlossenen Punkt den Nachweis und das ✅ im selben Commit erfassen. Codeänderungen regulär in Debug/Pro auf der gewählten Plattform bauen. Neue COM-Verträge gezielt aus x86- und x64-Clients prüfen. [Bisheriger COM-Phasenplan](COM-Automation-Studie-und-Phasenplan.md)
