# WawiCallPro per COM bedienen

## Voraussetzungen und Registrierung

Die getesteten Clients sind klassischer Windows Script Host (`cscript.exe`) in x86 und x64 unter
demselben Windows-Benutzer wie WawiCallPro. Die App selbst ist ein lokaler Windows-x64-Server.
Frameworkabhängige Entwicklungsstände benötigen die passende .NET-11-Desktop-Laufzeit;
Velopack-Produktpakete folgen dem [Auslieferungsplan](Velopack-Build-Plan.md).

| Edition | Versionierte ProgID | Üblicher installierter Einstieg |
|---|---|---|
| Pro | `WawiCallPro.Pro.Application.1` | `%LocalAppData%\WawiCallPro.Pro\current\WawiCallPro.App.Pro.exe` |
| FinOffice | `WawiCallPro.FinOffice.Application.1` | `%LocalAppData%\WawiCallPro.FinOffice\current\WawiCallPro.App.FinOffice.exe` |

Velopack registriert bei Installation und nach Updates automatisch unter **HKCU**, ohne TLB- oder
Interface-Registrierung. COM-Clients als normaler Benutzer starten. Eine administrative Shell ist
für die Benutzerregistrierung und die getestete Aktivierung nicht erforderlich.

Bei einer manuellen Installation oder zur Reparatur aus der **aktuellen** Installation in PowerShell:

```powershell
& "$env:LOCALAPPDATA\WawiCallPro.Pro\current\WawiCallPro.App.Pro.exe" /regserver /user
# Zum gezielten Entfernen genau dieses Eigentümers:
& "$env:LOCALAPPDATA\WawiCallPro.Pro\current\WawiCallPro.App.Pro.exe" /unregserver /user
```

Exitcodes: 0 erfolgreich/idempotent, 1 Registrierungsfehler, 2 unzulässige Argumente.
`/machine` und `/tlb` werden abgewiesen. Keine Regasm-/Regsvr32-/Typbibliotheksregistrierung durchführen.
Eine neuere oder andere gleich alte Installation wird nicht still durch eine alte Kopie ersetzt.
Beim Umzug derselben Version zuerst die bisherige Installation regulär entfernen. Veraltete
Deinstallationsaufrufe löschen die Registrierung der neueren Installation nicht.

### COM aus einem Debug-Build

Im Repository baut und registriert das folgende Skript die gewählte Edition aus einer separaten,
vollständigen Debug-Ausgabe. Die Registrierung wird erst nach dem erfolgreichen Build umgestellt.

```powershell
.\scripts\register-debug-com.ps1 -ProductLine Pro
.\scripts\register-debug-com.ps1 -ProductLine FinOffice
```

Die Pro-Registrierung verwendet den festen Pfad
`WawiCallPro.App/bin/ComDebug/Pro/WawiCallPro.App.Pro.exe`. Diese EXE startet .NET im eigenen Prozess
mit der vollständigen Ausgabe unter `Pro/<Generation>/<Framework>`. Nach einem erfolgreichen
regulären Pro-Debug-Build wird die EXE am selben Pfad durch die Startdatei für die aktuelle Generation
ersetzt. FinOffice registriert weiterhin die EXE aus seinem Generationsordner.

Eine vorhandene Pro-Debug-Registrierung aus diesem Repository zieht beim nächsten erfolgreichen
regulären Pro-Debug-Build automatisch auf den festen Pfad um. Windows kann die Netzwerkfreigabe beim
ersten Start von diesem Pfad erneut abfragen. Weitere Pro-Builds verwenden denselben Programmpfad.

Bei identischen Dateien wird die vorhandene Generation weiterverwendet. Laufende Server und ihre
Clients behalten ihre Generation. Nach dem regulären Prozessende startet der nächste Kaltstart
die aktuelle Ausgabe. Schlägt die Registrierung nach dem Austausch fehl, stellt das Skript den
bisherigen Apphost wieder her. Der Build-Task entfernt vor dem Kopieren alte Generationen der
betroffenen Edition. Er behält die registrierte Ausgabe bis zur erfolgreichen Veröffentlichung und
räumt danach erneut auf. Solange ein COM-Debug-Prozess dieser Edition läuft, bleibt dessen Ausgabe
erhalten. Der nächste COM-Build nach Prozessende räumt die alten Generationen auf.

Für reguläre UI- und Test-Builds ohne COM-Prüfung unterdrückt `-p:WawiRegisterDebugCom=false` die
zusätzliche COM-Generation. Die vorhandene Registrierung startet weiterhin den bisherigen COM-Stand.
Der Schalter kann ebenso an `dotnet test` übergeben werden.

```powershell
dotnet build .\WawiCallPro.App\WawiCallPro.App.csproj -c Debug -p:LexwareProductLine=Pro -p:WawiRegisterDebugCom=false
```

Eine bisherige Debug-Registrierung aus demselben Repository kann das Skript übernehmen. Eine Registrierung
aus einer anderen Installation bleibt geschützt. `-PrepareOnly` erstellt die separate Ausgabe ohne
Registrierung. Zum gezielten Entfernen die zuletzt registrierte EXE mit `/unregserver /user` aufrufen.

Der native Regressionstest verwendet die registrierten Debug-Ausgaben dieses Repositorys. Vor dem Test
laufende Instanzen der betroffenen Edition regulär schließen. Standardmäßig wird Pro geprüft.
FinOffice kann mit `-ProductLine FinOffice` ausdrücklich gewählt werden.

```powershell
.\scripts\test-debug-com-refresh.ps1
```

Der Test hält einen VBScript-Client geöffnet und aktiviert mit einem zweiten Client während des Debug-Builds.
Nach dem regulären Prozessende bricht er einen weiteren Build gezielt vor der COM-Aktualisierung ab.
Er prüft für Pro den festen EXE-Pfad beim Wechsel der Assembly und nach dem absichtlich
fehlgeschlagenen Build. Ein fensterloser Kaltstart prüft die weiterhin registrierte Ausgabe.
Windows-Fensterereignisse, EXE-Pfade und
`CreateObject`-Zeiten stehen unter `artifacts/com-debug-refresh`. Der Test verwendet die echten ProgIDs,
prüft `Ready` und registriert am Ende wieder die Ausgabe eines regulären Debug-Builds ohne Testmarker.

## VBS- und PowerShell-Testskripte

### COM-Hintergrundtests gesammelt starten

Die [Batch-Datei](../scripts/test-com-feature-suite.bat) startet den
[PowerShell-Testlauf](../scripts/test-com-feature-suite.ps1) per Doppelklick oder im Terminal.
Voraussetzungen sind Windows x64, PowerShell 7 und die regulären Debug-Ausgaben von App und Konsole
derselben Edition. Ohne Parameter erkennt das Skript die Edition am vorhandenen App-Build.

```powershell
.\scripts\test-com-feature-suite.bat
.\scripts\test-com-feature-suite.bat -ProductLine FinOffice
pwsh -File .\scripts\test-com-feature-suite.ps1 -ProductLine Pro
```

Der Lauf testet SIP-Bereitschaft, den Anrufkatalog, Annehmen und Ablehnen, DTMF, Mikrofon, Halten,
Fortsetzen, Weiterleiten und SIP-Abmeldung, außerdem die Gesprächshistorie und die acht Kunden-
und Lieferantenansichten. Für die Telefonietests verwendet er eine lokale SIP-Gegenstelle.
Bei offenen Posten, Zahlungsverhalten und Umsatzentwicklung prüft er den COM-Einstieg in den
jeweiligen Platzhalter.
Die Testprofile erhalten eigene temporäre HKCU-Einträge. Jede Testgruppe protokolliert ihre
Prüfungen und die Bereinigung. `suite-results.json` fasst den Lauf unter
`artifacts/com-feature-suite/<Edition>/` zusammen. `-OutputDirectory` setzt ein eigenes Ziel.
Der Exitcode ist 0 bei vollständig bestandenem Lauf und 1 bei einem Fehler. Die verbleibenden
Testgruppen werden auch nach einem fehlgeschlagenen Einzeltest ausgeführt.

### Einzelne COM-Aufrufe prüfen

Zusätzlich stehen [automation.vbs](../scripts/ComExamples/automation.vbs) und
[automation.ps1](../scripts/ComExamples/automation.ps1) bereit. Vorgabe ist `smoke`: Aktivierung,
begrenztes Warten auf Startbereitschaft, Status und verfügbarer Viewkatalog. Es wird kein Fenster
geöffnet und keine Telefonaktion angefordert. Ein bereits laufender Benutzerbetrieb bleibt erhalten.
Die Skripte registrieren nichts und ändern weder Zugangsdaten noch das aktive Profil.

`automation.ps1` kann auch aus einem erhöhten Rider-Terminal gestartet werden. Bei einem erhöhten
Token startet das Skript über den Windows-Desktop eine normale PowerShell desselben Benutzerkontos.
Diese verwendet die HKCU-Registrierung und gibt das Ergebnis an das aufrufende Terminal zurück.
Der Windows-Desktop des Benutzers muss dafür verfügbar sein. Bei direktem `cscript`-Aufruf aus einer
erhöhten Shell kann `activation: HRESULT=0x000001AD` auftreten. Diesen Aufruf in einer normalen
PowerShell ausführen.

```powershell
cscript.exe //nologo .\scripts\ComExamples\automation.vbs Pro
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -ClientBitness 64
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -ClientBitness 32 -Action status
# Sichtbare Aktionen nur gezielt ausführen:
cscript.exe //nologo .\scripts\ComExamples\automation.vbs Pro show
& .\scripts\ComExamples\automation.ps1 -Action view -ViewId settings-audio
& .\scripts\ComExamples\automation.ps1 -Action view -ViewId call -ContextJson '{"callId":"<callId>"}'
& .\scripts\ComExamples\automation.ps1 -Action customer -CompanyKey '<companyKey>' -PartyNumber '00123'
& .\scripts\ComExamples\automation.ps1 -Action supplier -CompanyKey '<companyKey>' -PartyNumber '00456'
```

Weitere Aktionen: `views`, `companies`, `connect`, `dial`, `hangup`, `call`. VBS verwendet dieselben
Positionsargumente wie das JScript-Beispiel; `view <viewId> [contextJson]` erwartet JSON, keine rohe
Mandantenkennung. PowerShell hat dafür `-ViewId`, `-ContextJson` bzw. `-CompanyKey`, `-PartyNumber`,
`-Destination`, `-RequestId` und `-CallId`. Ohne `-RequestId` erzeugt ausschließlich die ausdrücklich
gewählte Aktion `dial` eine GUID und zeigt sie vor dem Aufruf an. Bei unklarem Ausgang dieselbe ID
aufbewahren und vorhandenen Auftrag prüfen; kein Skript wiederholt eine Telefonaktion automatisch.

`settings-audio` öffnet **Audio → Geräte**, auch wenn zuletzt ein anderer Audio-Untertab
gespeichert war. `settings-audio-levels` öffnet **Audio → Aufnahme**.

PowerShell 5.1 und 7 steuern den ausgewählten nativen VBS-WSH-Client. Das umgeht das beobachtete
Problem beim direkten Marshaling der COM-Rückgabeobjekte in PowerShell 7; es ist kein Nachweis
eines direkten PowerShell-COM-Binders. x86/x64 werden ausdrücklich über den WSH-Host gewählt.
JSON-Kontext wird bei Bedarf über eine eigene Unicode-Temporärdatei transportiert und im `finally`
entfernt, damit auch Windows PowerShell 5.1 Anführungszeichen und Unicode unverändert weitergibt.
VBS gibt Referenzen mit `Set ... = Nothing` frei. Kein Server-Quit und kein erzwungener Server-GC.
VBS-Exitcodes: 0 erfolgreich, 1 COM-/Auftrags-/Zeitfehler, 2 ungültige Argumente; PowerShell meldet
einen nicht erfolgreichen Client-Exit als Fehler. Rohes Exception-Material wird nicht ausgegeben.

Nachweis vom 22.11.2026: Pro nativ als normaler Benutzer per VBS x86/x64, PowerShell 7→WSH x86
und Windows PowerShell 5.1→WSH x64 geprüft. Ungültige Call-ID und ungültiger JSON-Viewkontext
scheitern ohne Fenster; eigene Kontextdatei danach entfernt. Kein echter Anruf, keine Anmeldung
oder Kunden-/Lieferantenabfrage. FinOffice-Auswahl und Argumentsyntax vorhanden; kein neuer
FinOffice-Nativlauf dieser Skripte behauptet. Lokale Nachweise `.artifacts/com-example-clients`.

## JavaScript-Beispiel

Das mitgelieferte [Beispiel](../scripts/ComExamples/automation.js) führt nur die ausdrücklich genannte
Aktion aus. Ein reiner Statusabruf erzeugt kein Hauptfenster und meldet kein SIP-Konto an.
In einer 64-Bit-Shell verwendet `System32` den x64- und `SysWOW64` den x86-Client:

```powershell
& "$env:WINDIR\System32\cscript.exe" //nologo .\scripts\ComExamples\automation.js Pro status
& "$env:WINDIR\SysWOW64\cscript.exe" //nologo .\scripts\ComExamples\automation.js FinOffice status
& "$env:WINDIR\System32\cscript.exe" //nologo .\scripts\ComExamples\automation.js Pro show
```

Die Grundform ist `new ActiveXObject("WawiCallPro.Pro.Application.1")`. `GetStatus()` liefert API-Version,
Edition, Startzustand, Sichtbarkeit, SIP-Zustand und einen festen Fehlercode. Bei `Starting` den
Start abwarten; Fehlerzustände wie `LicenseRequired` oder `ConfigurationRequired` bleiben ohne
unangeforderte Dialoge lesbar. `Show()` öffnet die Oberfläche ausdrücklich; dabei gelten deren
Lizenz-/Modalitäts-/Entwurfsprüfungen weiterhin.

Mandantenschlüssel ausschließlich aus `GetCompaniesJson()` übernehmen. Es sind undurchsichtige
Schlüssel der freigegebenen Edition und Installation; keine eigene Firmen-ID daraus zusammensetzen.
Kunden-/Lieferantennummern bleiben Strings einschließlich führender Nullen:

```powershell
cscript.exe //nologo .\scripts\ComExamples\automation.js Pro companies
cscript.exe //nologo .\scripts\ComExamples\automation.js Pro customer "<companyKey>" "00123"
cscript.exe //nologo .\scripts\ComExamples\automation.js Pro supplier "<companyKey>" "00123"
```

Die Platzhalter ersetzen. Das Beispiel verwendet weder `eval` noch vorausgesetztes Browser-JSON.
`GetViewsJson()` beschreibt die verfügbaren Views und deren Kontext. Beispiel eines direkten Aufrufs:

```javascript
var app = new ActiveXObject("WawiCallPro.Pro.Application.1");
var operationId = app.ShowView("history", "");
// Ergebnis über app.GetOperation(operationId) abfragen.
app = null;
CollectGarbage();
```

Die Audioansichten `recording-inventory`, `announcements`, `audio-convert` und `audio-mix`
werden mit leerem Kontext geöffnet. Der Auftrag ist erfolgreich, sobald der Dialog angezeigt
wurde. Dateiauswahl, Aufnahme, Konvertierung und Export bedient der Benutzer im Dialog.

### Status mit PowerShell beobachten

[`Watch-WawiCallPro.ps1`](../scripts/ComExamples/Watch-WawiCallPro.ps1) hält für die Messung einen
COM-Client offen. Das Skript meldet App-Zustand, SIP-Zustand, Sichtbarkeit und Fehlercode pro
Abfrage. Mit `-CallId` liest es zusätzlich den Zustand eines bereits bekannten Gesprächs und
endet bei `Ended` oder `Failed`. Mit `-Incoming` entdeckt es eingehende Gespräche im Katalog
und protokolliert Änderungen pro Call-ID. `LeftCatalog` zeigt an, dass ein Gespräch aus dem
Katalog gefallen ist. Den letzten Zustand kann `-CallId` separat bestätigen. Ohne diese
beiden Optionen beobachtet das Skript den Anwendungsstart.

```powershell
& .\scripts\ComExamples\Watch-WawiCallPro.ps1 -ProductLine Pro -ClientBitness 64 -Samples 8 -IntervalMilliseconds 500
& .\scripts\ComExamples\Watch-WawiCallPro.ps1 -ProductLine Pro -ClientBitness 64 -Incoming -Samples 30 -IntervalMilliseconds 500
& .\scripts\ComExamples\Watch-WawiCallPro.ps1 -ProductLine Pro -ClientBitness 32 -CallId '<Call-ID>'
```

Die einzelnen Abfragen sind lesend. Das Skript öffnet kein Fenster und meldet das SIP-Konto
beim fensterlosen COM-Start nicht an. `Ready` zusammen mit `SIP=Stopped` ist in diesem Modus
zu erwarten. Eine unbekannte Call-ID liefert `0x8004A101` und einen Fehlerexitcode.

Der native Hintergrundtest `scripts/test-com-app.ps1 -ProductLine Pro -CallCatalog` verwendet
die regulären Debug/Pro-Builds von App und Konsole. Er legt ein isoliertes Profil mit eigener
SQLite-Datenbank und temporärer HKCU-Testklasse an. Die SIP-Gegenstelle läuft lokal auf
`127.0.0.1`. Das Skript protokolliert die x86- und x64-Abfragen sowie den letzten Gesprächszustand
im angegebenen Ausgabeordner.

## Telefonie und Aufträge

`GetCurrentCallsJson()` ist eine V2-Erweiterung der bestehenden ProgIDs. Der Abruf liefert
`{"SchemaVersion":1,"Items":[{"Id":"<Call-ID>","Direction":"Incoming","State":"Ringing"}]}`.
Er liefert aktive Gespräche und lässt Rufnummern und Mandantenbezug aus. Sobald ein Gespräch
endet oder fehlschlägt, fällt es aus `Items`. Solange der Laufzeitsnapshot verfügbar ist,
liefert `GetCall(callId)` den letzten Zustand. Der Katalog verwendet dieselbe Zugriffsschranke
wie `GetCall` und benötigt eine betriebsbereite App. `GetStatus().ApiVersion` bleibt die
Versionsangabe des V1-Statusobjekts. Skript-Clients rufen die Erweiterung über Late Binding auf.

`AnswerCall(callId)` und `RejectCall(callId)` starten einen Auftrag für einen klingelnden
eingehenden Anruf. Die Call-ID kommt aus `GetCurrentCallsJson()`. Dafür unter **Einstellungen →
Allgemein** die Option **Eingehende Anrufe per COM annehmen und ablehnen** speichern.
Die Freigabe ist standardmäßig deaktiviert. Sie gilt sofort und bleibt lokal im Profil.
Die Freigabe für SIP-Kontosteuerung, Wählen und Weiterleiten ist davon unabhängig. `HangUp` benötigt die
Freigabe ebenfalls, solange der eingehende Ruf noch nicht angenommen wurde.
Ein erfolgreicher Auftrag enthält die Call-ID. Hat eine andere Aktion das Gespräch bereits
beendet, meldet der Auftrag `NotFound`. Hat sie den Ruf schon angenommen, meldet er
`CallStateConflict`. Den aktuellen Zustand liefert `GetCall(callId)`.

```powershell
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action answer -CallId '<Call-ID>'
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action reject -CallId '<Call-ID>'
```

Der native Hintergrundtest `scripts/test-com-app.ps1 -ProductLine Pro -IncomingControl`
prüft beide Aufträge per PowerShell gegen die isolierte Loopback-Gegenstelle. Er protokolliert
die SIP-Antworten, den beobachteten Gesprächszustand und die Fehler konkurrierender Aufträge.

`SendDtmf(callId, digit)` sendet ein einzelnes Tonwahlzeichen (`0–9`, `*`, `#`, `A–D`) in
einem verbundenen oder gehaltenen Gespräch. Der SIP-Dienst verwendet das konfigurierte bzw.
ausgehandelte Verfahren. Der COM-Auftrag liefert bei Erfolg die Call-ID.

```powershell
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action dtmf -CallId '<Call-ID>' -Digit '#'
```

`scripts/test-com-app.ps1 -ProductLine Pro -IncomingControl -VerifyDtmf` prüft die Tonwahl
per SIP INFO im Hintergrund.

`SetMicrophoneMuted(callId, muted)` setzt den Mikrofonzustand eines verbundenen oder gehaltenen
Gesprächs. `true` schaltet stumm, `false` gibt das Mikrofon frei. Die Einstellung gilt für
die angegebene Gesprächssitzung. Der Auftrag liefert bei Erfolg die Call-ID.

```powershell
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action microphone -CallId '<Call-ID>' -Muted true
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action microphone -CallId '<Call-ID>' -Muted false
```

`scripts/test-com-app.ps1 -ProductLine Pro -IncomingControl -VerifyMicrophone` prüft beide
Zustandswechsel im Hintergrund über den Audiostatus der isolierten SIP-Sitzung.

`HoldCall(callId)` hält ein verbundenes Gespräch. Nach bestätigter SIP-Umschaltung liefert
der Auftrag die Call-ID und `GetCall(callId)` den Zustand `Held`. `ResumeCall(callId)` setzt
es fort und wechselt nach der SIP-Bestätigung wieder zu `Connected`.

```powershell
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action hold -CallId '<Call-ID>'
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action resume -CallId '<Call-ID>'
```

`TransferCall(callId, destination)` leitet ein verbundenes oder gehaltenes Gespräch ohne
Rückfrage an eine Rufnummer oder SIP-Adresse weiter. Der erfolgreiche COM-Auftrag bestätigt die
Annahme des SIP-REFER. Der ursprüngliche Gesprächszustand bleibt über `GetCall(callId)` abfragbar,
während die Gegenstelle den Transfer ausführt.

```powershell
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action transfer -CallId '<Call-ID>' -Destination '<Ziel>'
```

SIP-Konfiguration, Lizenz und Quellenzugriff müssen vorbereitet sein. Für `ConnectTelephony`,
`DisconnectTelephony`, `Dial` und `TransferCall` unter **Einstellungen → Allgemein** die Option **SIP an-/abmelden, wählen und weiterleiten per COM**
aktivieren und speichern. Die Freigabe ist standardmäßig aus und gilt lokal für dieses Profil.
Nach dem Ausschalten bleiben Statusabfrage und Auflegen verfügbar. Nach der Freigabe können
zugelassene COM-Clients ohne weitere Rückfrage wählen. **Die folgenden Befehle können einen
echten Anruf auslösen.**

```powershell
cscript.exe //nologo .\scripts\ComExamples\automation.js Pro connect
$requestId = [guid]::NewGuid().ToString('D')
cscript.exe //nologo .\scripts\ComExamples\automation.js Pro dial "<companyKey>" "+49301234567" "$requestId"
cscript.exe //nologo .\scripts\ComExamples\automation.js Pro call "<callId>"
cscript.exe //nologo .\scripts\ComExamples\automation.js Pro hangup "<callId>"
```

`DisconnectTelephony()` meldet das SIP-Konto per Auftrag ab. Bei einem aktiven Gespräch liefert
der Auftrag `Busy`. Klingelnde, verbundene und gehaltene Gespräche bleiben bestehen.
Bei erfolgreicher Abmeldung meldet der lokale SIP-Status `Stopped`. Eine erneute Abmeldung im
bereits abgemeldeten Zustand ist ebenfalls erfolgreich.

```powershell
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action disconnect
```

### SIP-Bereitschaft abfragen

`GetSipReadinessJson()` ist eine lesende V2-Methode. Sie liefert `SchemaVersion`, `SipState`
und `Reason`. Die Abfrage startet keine SIP-Anmeldung und löst keine Datenbankprüfung aus.
Ein Datenbankfehler erscheint nach dem Anmeldeversuch, der ihn festgestellt hat. Für bestehende
Aufrufe von `ConnectTelephony` und `Dial` bleibt der Auftragsfehler `NotReady` erhalten.

| Reason | Bedeutung |
|---|---|
| `Ready` | Das SIP-Konto ist angemeldet. |
| `AccountMissing` | Im Profil ist kein aktives SIP-Konto eingerichtet. |
| `NotRegistered` | Ein SIP-Konto ist eingerichtet und aktuell abgemeldet. |
| `DatabaseNotReady` | Die letzte SIP-Anmeldung scheiterte an der Kommunikationsdatenbank oder Arbeitsplatzzuordnung. |
| `Registering`, `Reconnecting` | Die Anmeldung oder ein erneuter Versuch läuft. |
| `RegistrationFailed`, `TlsHandshakeFailed`, `ConnectionFailed` | Die Anmeldung, TLS-Aushandlung oder Verbindung ist fehlgeschlagen. |
| `AccountInUse` | Ein anderer lokaler Prozess verwendet das Konto. |
| `CallStorageUnavailable` | SIP ist angemeldet, die Gesprächsspeicherung ist aktuell gestört. |
| `HostNotReady`, `Stopping` | Der Host ist noch nicht betriebsbereit oder wird beendet. |

```powershell
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action sip-readiness
```

`Dial(number, companyKey, requestId)` liefert eine **Auftrags-ID**. Erst der erfolgreiche Auftrag
enthält die separate **CallId**. Succeeded bedeutet bei Dial angenommenen Rufaufbau, nicht bereits
angenommenes Gespräch. Das Beispiel fragt den Auftrag begrenzt ab und gibt beide IDs getrennt aus.
Pro tatsächlicher Wählabsicht eine Request-ID verwenden und bei Wiederholung desselben Auftrags
beibehalten. Bei Timeout/unklarem Ausgang zuerst vorhandenen Auftrag und Gespräch prüfen.
Die Deduplizierung ist prozesslokal und zeitlich begrenzt; sie garantiert keine Exactly-once-Ausführung
über Neustarts. Standard: 128 Aufträge, zehn Minuten Aufbewahrung, 30 Sekunden Bearbeitungsfrist.

### Gesprächshistorie abfragen und Gespräch öffnen

Den Schlüssel des freigegebenen Mandanten liefert `GetCompaniesJson()`. Die folgenden Methoden
gehören zu `IApplicationV2`.

| Methode | Ergebnis |
|---|---|
| `QueryCallHistory(companyKey, fromUtc, toUtc, offset, pageSize)` | Auftrags-ID einer lesenden Abfrage. Der Beginn ist inklusive, das Ende exklusiv. Zeitangaben verwenden ISO 8601 mit `Z` oder explizitem UTC-Offset. |
| `GetCallHistoryPageJson(operationId)` | Nach `GetOperation(operationId).State == "Succeeded"` liefert die Methode `SchemaVersion`, `Items`, `HasMore` und `NextOffset`. Das Ergebnis bleibt innerhalb der Aufbewahrungsfrist des Auftrags abrufbar, solange der Mandant freigegeben ist. |
| `ShowHistoryCall(companyKey, callId)` | Auftrags-ID für den Sprung zum gespeicherten Gespräch in WawiCallPro. Der erfolgreiche Auftrag enthält dessen `CallId`. Fremde, nicht zugeordnete und unbekannte Call-IDs ergeben `NotFound`. |

Die erste Seite beginnt bei Offset 0. Die Seitengröße liegt zwischen 1 und 100. Für die Folgeseite
denselben Mandanten und Zeitraum mit dem zurückgegebenen `NextOffset` verwenden. Bei
`HasMore == false` ist `NextOffset` null. Die Sortierung verwendet den neuesten Beginn zuerst
und die Call-ID bei gleichem Beginn. Verschiedene Seiten leben nicht in derselben Datenbanksicht.
Zwischenzeitlich neu gespeicherte oder umgebuchte Gespräche können deshalb Folgeoffsets verschieben.

Jeder Eintrag enthält `CallId`, `StartedAtUtc`, `Direction`, `State`, `AnsweredAtUtc` und
`EndedAtUtc`. Die letzten beiden Felder sind bei fehlenden Zeitpunkten null. Die Abfrage gibt
Gesprächsmetadaten aus und öffnet kein Fenster. Der Sprung öffnet das Gespräch als Detailansicht.

```powershell
$client = '.\scripts\ComExamples\automation.ps1'
$catalog = & $client -ProductLine Pro -Action companies | ConvertFrom-Json
$companyKey = ($catalog.Items | Where-Object Name -eq 'Musterfirma').Key
$range = @{
    CompanyKey = $companyKey
    FromUtc = '2026-12-01T00:00:00Z'
    ToUtc = '2026-12-02T00:00:00Z'
    PageSize = 25
}
$pageLine = & $client -ProductLine Pro -Action history @range |
    Where-Object { $_ -like 'History=*' }
$page = $pageLine.Substring('History='.Length) | ConvertFrom-Json
if ($page.Items.Count -gt 0) {
    & $client -ProductLine Pro -Action history-call -CompanyKey $companyKey -CallId $page.Items[0].CallId
}
if ($page.HasMore) {
    & $client -ProductLine Pro -Action history @range -Offset $page.NextOffset
}
```

Der wiederholbare Hintergrundtest mit isolierter SQLite-Datenbank startet über
`pwsh -File scripts/test-com-app.ps1 -History`. Er nutzt die regulären Debug/Pro-Ausgaben von App
und Konsole.

Skriptende gibt dessen COM-Referenzen frei. Ein sichtbarer/Tray-Benutzerbetrieb oder aktives Gespräch
wird dadurch nicht beendet. Gültige Unterobjekte halten den Host ebenfalls. Ohne Haltegrund beendet
sich der fensterlose Host nach 30 Sekunden geordnet. `CollectGarbage()` betrifft hier den JScript-Client;
der App-Server verwendet dafür keinen erzwungenen GC. Es gibt keine COM-Quit-Funktion zum Umgehen
des geregelten App-/Gesprächs-Shutdowns.

## Fehler und Diagnose

Auftragsfehler stehen in `State`, `ErrorCode`, `Message`. Sofort abgewiesene Aufrufe liefern COM-Fehler;
das Beispiel zeigt HRESULT und den festen Text. Keine Kennwörter, Tokens oder vollständigen
Verbindungszeichenfolgen ins Skript oder in Diagnoseausgaben aufnehmen.

| Fehler | HRESULT bei direkter Ablehnung | Bedeutung |
|---|---|---|
| InvalidArgument | `0x80070057` | Ungültiger Schlüssel, Text, Kontext oder GUID |
| AccessDenied | `0x80070005` | Lizenz, Installation, Plugin oder Mandant nicht freigegeben |
| NotFound | `0x8004A101` | Datensatz, Auftrag oder Gespräch nicht gefunden |
| Ambiguous | `0x8004A102` | Datensatznummer nicht eindeutig |
| NotReady | `0x8004A104` | App, Konfiguration oder Verbindung noch nicht bereit |
| NotSupported | `0x8004A105` | Funktion/View nicht verfügbar |
| Conflict | `0x8004A106` | Request-ID gehört zu einer anderen Aktion |
| Busy | `0x8004A107` | Laufender Vorgang, Gespräch oder Kapazitätsgrenze |
| CallStateConflict | `0x8004A10B` | Der Gesprächszustand passt nicht zur angeforderten Aktion. |
| PeerRejected | `0x8004A10C` | Die SIP-Gegenstelle hat die Aktion abgelehnt. |
| ProviderUnavailable | `0x8004A108` | Quelle/Funktion derzeit nicht verfügbar |
| Timeout | `0x8004A109` | Bearbeitungsfrist abgelaufen; Ausgang erst prüfen |
| Stopping | `0x8004A10A` | App wird beendet |

Bei „Automatisierungsserver kann Objekt nicht erstellen“ zuerst richtige ProgID/Edition,
normalen Benutzerkontext und vorhandenen `LocalServer32`-/`ServerExecutable`-Pfad unter
`HKCU\Software\Classes\CLSID` in beiden Registry-Ansichten prüfen. Danach mit der aktuellen EXE
registrieren, Status und das vorhandene Log-Fenster prüfen. Protokollverzeichnis/-Level stehen
unter Einstellungen → Allgemein. Geschäftsaktionen und Wählen prüfen Berechtigungen erneut;
ein früher positiver Status oder zwischengespeicherter Mandantenkatalog hebt Sperren nicht auf.

Ein fehlgeschlagener Installationshook liefert Exit 1 und einen festen Fehlertext. [Velopack-Hooks](https://docs.velopack.io/integrating/hooks)
können den Installerablauf nicht abbrechen; deshalb dessen Log und die tatsächliche
Registrierung prüfen. Falls nötig mit der aktuellen EXE `/regserver /user` reparieren. Eine fehlende
HKCU-Schreibberechtigung wird nicht durch Maschinen- oder TLB-Registrierung umgangen.

Die [technischen Nachweise](COM-Automation-Studie-und-Phasenplan.md) unterscheiden isolierte
Deploymenttests von der noch gemeinsamen realen SIP-/Audio-/Fachhostabnahme in Phase 8.
