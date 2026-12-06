# Build und Projektstruktur

Die eigenen `WawiCallPro.*`-Projekte liegen direkt im Repository-Root. Die externen Bibliotheken erscheinen
im logischen Solution-Ordner `src` und bleiben physisch als Schwester-Repositories erhalten.
Die weiteren Solution-Ordner heißen wie bei LxTranslate `Docs`, `Scripts`, `Solution Files` und `Tools`.

## .NET 11 (11.11.2026)

Alle 30 eigenen Projekte einschließlich Tests, Pluginfixtures und Buildwerkzeug zielen auf .NET 11.
`global.json` verwendet SDK `11.0.100` mit `rollForward=latestFeature`. Die Windows-Suffixe
und die Mindestplattform der Audio-/Hostprojekte bleiben erhalten. Frameworkabhängige Starts
benötigen die .NET-11-Laufzeit, die Hosts zusätzlich die .NET-11-Desktoplaufzeit.
Externe Schwesterprojekte werden mit ihren vorhandenen Frameworks eingebunden.
Kompatible Paketversionen bleiben erhalten; vier unter .NET 11 automatisch verfügbare
DI-/Logging-Paketverweise entfallen. Die neuen WinForms-Analyzer bleiben aktiv:
Designerfelder stehen nach den Methoden, eine Testidentität hat eine stabile Instanz.
Initialisierung, Layout und Geschäftscode werden dabei nicht verändert.

Vorgehen gemäß [Microsofts Upgradehinweisen](https://devblogs.microsoft.com/dotnet/announcing-dotnet-11/).
Ältere datierte Nachweise in diesem Dokument und im Neuaufbau-Plan beschreiben ihren damaligen Buildstand.

## Zentrale Edition und gemeinsamer Ausgabeordner (09.11.2026)

`Solution.props` folgt jetzt der Struktur der LxTranslate-Vorlage: Konfigurationsvorgabe,
Produktlinienflags, Demo-/Lizenzschalter, Präprozessorkonstanten, Client-Key-Auswahl sowie
Assembly-/Anzeigenamen stehen zentral dort. Anwendungsnamen sind auf WawiCallPro angepasst;
Version, DevExpress und die vorhandene Wawi-Lizenzmetadatenanbindung bleiben lokale Ergänzungen.
Persönliche Zugangsdaten werden nicht aus LxTranslate übernommen.

`LexwareProductLine=Pro|FinOffice` wählt die Edition. Ohne Parameter verwenden IDE und Build-Skripte
den zentralen Standard; ein explizites `-ProductLine` beziehungsweise `-p:LexwareProductLine` überschreibt ihn.
Build-/Publish-Skripte bauen standardmäßig nur diese Edition; mehrere Editionen müssen ausdrücklich
angegeben werden. Die Produktionsausgaben liegen je Projekt unter `bin/<Konfiguration>/<Framework>`,
z. B. `WawiCallPro.App/bin/Debug/net11.0-windows10.0.19041.0`. Die Exe-/Assemblynamen behalten die Edition,
z. B. `WawiCallPro.App.FinOffice.exe`. Es wird dort jeweils die gewählte Edition bereitgestellt;
die vorherige Host- und Plugin-Ausgabe der anderen Edition wird beim Wechsel entfernt.

Seit dem .NET-11-Upgrade vom 11.11.2026 starten App und Console aus `net11.0-windows10.0.19041.0`.
Der Build entfernt eigene EXE-, DLL-, PDB-, deps- und runtimeconfig-Dateien aus den alten
Hostordnern `bin/<Konfiguration>/net10.0-windows10.0.19041.0`, `net10.0-windows` und
`net11.0-windows` und beim Console-Host zusätzlich `net10.0`.
So bleibt der alte Build ohne aktuelle Fehlerkorrekturen kein startbarer Einstiegspunkt.
`test-build-layout.ps1` legt hierfür veraltete Testdateien an und prüft ihre Entfernung bei
jedem Editionswechsel sowie Start und Beenden des tatsächlich gebauten Hosts.

Testausgaben und Pluginfixtures bleiben unter `bin/<Konfiguration>/<Edition>/<Framework>` getrennt;
`obj/<Edition>` bleibt für Restore-/Zwischenstände erhalten. Die Skripte und konsumierenden Testpfade sind
entsprechend angepasst. `test-plugin-deployment.ps1`, `test-plugin-native.ps1` und
`test-database-console.ps1` prüfen die aktuell gebaute Edition oder eine explizit angegebene
`-ProductLine`. Beide Editionen werden nacheinander gebaut und geprüft, nicht aus einem gemeinsamen
Produktionsordner gleichzeitig gestartet.

Nur Debug-Pro-Builds übernehmen `LexwareApiClientKeyPro` aus `Solution.props`: die Build-Aktion
schreibt einen fehlenden Key verschlüsselt in die lokale Ausgabe-`appsettings.json`. Release
übernimmt keine Vorgabe, auch nicht bei ausdrücklich aktiviertem Kompatibilitätsschalter.
`WawiApplyBuildLexwareClientKeyDefault=false` schaltet sie ab; der bisherige Schalter
`WawiIncludeBuildLexwareClientKeyDefault` bleibt als kompatibler Anschluss erhalten.
Der Paket-Publish setzt `WawiUseVelopackAppSettings=true` und enthält daher keine eingebaute Vorgabe.
Ein anschließender Pro-Debug-Build mit aktivierter Key-Vorgabe stellt den Lexware-Abschnitt aus
der App-Vorlage wieder her, falls ihn der neutrale Publish aus der Buildausgabe entfernt hat.
Die Demo-/Lizenzschalter und die App-Namensgebung entsprechen der Vorlage; hieraus folgt keine neue
Abnahme der noch offenen Demo-/Installationsfunktionen aus Phase 14.

Wiederholbare Prüfung: `scripts/test-build-layout.ps1 -Configuration Debug -Platform AnyCPU -VerifyPublish`.
Sie baut Pro → FinOffice → Pro in dieselben Hostordner und wiederholt die Wechsel beim Publish in
einem isolierten Ausgabeordner. Die Prüfung kontrolliert Restdateien, Pluginbundles, native
SQLite-Dateien und fensterlose Hostdiagnosen. Nachweise liegen unter `.artifacts/build-layout`.

## Verbindlicher Telefonie- und Audio-Stack

Telefonie wird ausschließlich mit SIPSorcery umgesetzt. TAPI, CAPI und Dialogic sind nicht Bestandteil des Neuaufbaus.
Für Windows-Audio ist die eigene Bibliothek `SIPSorceryMedia.Windows.CSCore` aus
`D:\Application-Development\SIPSorceryMedia.Windows.CSCore\src\SIPSorceryMedia.Windows.CSCore.csproj` vorgegeben.
Sie verwendet CSCore. Eine NAudio-basierte SIPSorcery-Medienanbindung wird nicht eingebunden.

Die vom Nutzer als funktionierend benannten FRITZ!Box-Beispiele liegen unter
`D:\Application-Development\sipsorcery-examples\PlaySounds` und `RecordIncomingCall`.
Beide referenzieren bereits diese lokale Medienbibliothek und SIPSorcery 10.0.17.
Die Bibliothek bietet seit dem 12.11.2026 die Ziele `net9.0-windows10.0.19041.0` und
`net11.0-windows10.0.19041.0`; WawiCallPro referenziert die .NET-11-Ausgabe. Das .NET-9-Ziel bleibt
für bestehende Beispiele erhalten und verwendet Logging.Abstractions 10.0.14, während die aktuelle
.NET-11-Arbeitskopie Logging.Abstractions 11.0.0 verwendet. CSCore 1.2.1.5 und
SIPSorceryMedia.Abstractions 10.0.17 bleiben erhalten. Damit entfallen die Frameworkwarnungen der
11er-Pakete unter .NET 9. Nachweis: Solution-Rebuild in Debug/Any CPU und geprüfter Restore-Graph,
`.cscore-net11-build.log`; Commit der Frameworkanpassung im Audiorepository: `118ae74`.

Der Ausgabeordner `net11.0-windows10.0.19041.0` entspricht dem Target Framework: .NET 11 mit dem
Windows-API-Stand 10.0.19041.0 (Windows 10, Version 2004). Die Windows-API-Version ist keine zweite
.NET-Version und keine Beschränkung auf Windows 10. Der ausführliche Frameworkname im Ausgabeordner
entsteht regulär durch das SDK; die Build-Reihenfolge wird dadurch nicht festgelegt.

In dieser Dokumentationsanpassung wurden Beispiele und Referenzen gelesen; es erfolgten keine Anrufe
oder Registrierungen an der FRITZ!Box und noch keine konkrete Medienintegration in die Projektgerüste.

## Lokaler Debug-Build

Voraussetzungen: Windows, PowerShell 7 (`pwsh`), Git, .NET-11-SDK entsprechend `global.json`,
die in `deps.json` aufgeführten Schwester-Repositories und ein eingerichteter Zugriff auf die benötigten
DevExpress-Pakete beziehungsweise ein vorhandener Paketcache. Keine Zugangsdaten ins Repository schreiben.

`update-dependencies.bat` klont fehlende Git-Arbeitskopien und aktualisiert die vorhandenen auf die in
`deps.json` fixierten Revisionen. Es verarbeitet standardmäßig alle Einträge. Mit
`update-dependencies.bat -Name CSCore,NAudio` lassen sich nur die beiden lokalen Quellkopien aktualisieren.
Diese liegen unter `src/CSCore` und `src/NAudio`. WawiCallPro referenziert weiterhin das bestehende
CSCore-basierte Medienprojekt. Das Batch meldet abweichende Arbeitskopien mit lokalen Änderungen oder
abweichendem Commit-Verlauf und bearbeitet die anderen Einträge weiter.

Der SIPSorcery-Quellstand zu NuGet 10.0.17 liegt als Submodul unter `src/SIPSorcery`.
`update-dependencies.bat -Name SIPSorcery` stellt den in `deps.json` fixierten Commit bereit.
Die SIP-Projekte beziehen die Bibliothek beim Build aus dem NuGet-Paket der gleichen Version.

```powershell
.\bootstrap.ps1 -CheckOnly
.\debug-build.bat
```

Der Build erzeugt je Produktlinie einen Solution-Filter unter `.artifacts/build`, baut mit explizitem
`-c Debug` alle enthaltenen eigenen Projekte und benötigten Bibliotheken und startet App und Console
im Diagnosemodus. Der Adapter und die externen Bibliotheken der anderen Produktlinie sind im Filter ausgeschlossen.
Die Ergebnisse bleiben in den regulären Projektverzeichnissen `bin/Debug/Pro` und `bin/Debug/FinOffice`.

```powershell
.\scripts\build-debug.ps1 -ProductLine Pro
.\scripts\build-debug.ps1 -ProductLine FinOffice
.\scripts\build-debug.ps1 -ProductLine FinOffice -UiAudit
```

`-UiAudit` rendert die derzeit betroffene Startansicht. Die PNGs unter `.artifacts/ui` müssen zusätzlich
visuell betrachtet werden. Die 150%-Layoutskalierung ist eine Simulation; eine echte spätere High-DPI-Abnahme
wird dadurch nicht ersetzt. Unveränderte Ansichten müssen nicht nach jedem reinen Build erneut gerendert werden.

### Fensterlose Tests

`scripts/test-headless.ps1` führt die fensterlosen Testprojekte der Hauptsolution für die gewählte
Produktlinie in Debug aus. Dazu gehören Core, Interfaces, Telephony, Utilities, Database, Office,
Automation, Console, StripDxLicenseInformation und der Lexware-Adapter der Produktlinie.
`WawiCallPro.App.Tests` hat einen separaten Prüfablauf. Das Skript unterbindet die automatische
Debug-COM-Registrierung bei seinen Test-Builds. Mit `-NoBuild` nutzt es vorhandene Ausgaben.
Logs liegen unter `.artifacts/tests`. Ein fehlgeschlagenes Projekt lässt das Skript fehlschlagen.
Der interne CI-Job ruft es nach `build-debug.ps1` mit `-NoBuild` auf. Für Pull Requests prüft ein
GitHub-gehosteter Runner den Merge-Diff mit `git diff --check`. Den Pro-Build und die Tests für
einen Pull Request lokal ausführen.

```powershell
.\scripts\test-headless.ps1 -ProductLine Pro
.\scripts\test-headless.ps1 -ProductLine Pro -NoBuild
```

### App direkt für einen Ansichtstest starten

`--automation-docs --automation-open <Ansicht>` öffnet die gewählte Ansicht wie in LxTranslate.
Unterstützt werden `home` (Standard), `history`, `mail`, `settings`, `plugin` und `dial`.
Mit `--automation-output <Ordner>` rendert die App nur die gewählte Ansicht per UI-Audit und
beendet sich anschließend. Für unbeaufsichtigte Tests den Prozess bis zum Ende abwarten.

```powershell
$exe = '.\WawiCallPro.App\bin\Debug\net11.0-windows10.0.19041.0\WawiCallPro.App.FinOffice.exe'
$output = Join-Path $PWD '.artifacts\ui-settings'
$run = Start-Process -FilePath $exe -ArgumentList @('--automation-docs', '--automation-open', 'settings', '--automation-output', ('"{0}"' -f $output)) -WindowStyle Hidden -Wait -PassThru
$run.ExitCode
```

Für die Pro-Ausgabe heißt die Datei `WawiCallPro.App.Pro.exe`. Jeder Lauf verwendet ein eigenes
temporäres Konfigurationsprofil und unterdrückt die regulären Hintergrunddienste für externe
Verbindungen. Exitcode `0` steht für Erfolg, `2` für ungültige Startargumente und `1` für einen
Start- oder Renderfehler.

Der Debug-Build mit Test-Hooks kann das aktuelle WawiCallPro-Fenster über die
vorhandene COM-Steuerung als PNG speichern.

```powershell
& .\scripts\ComExamples\automation.ps1 -ProductLine Pro -Action view -ViewId window-screenshot
```

Die Aufnahme liegt im Unterordner `screenshots` des aktiven lokalen App-Profils.
Ohne Profilüberschreibung ist das für Pro `%LOCALAPPDATA%\WawiCallPro\Pro\screenshots`.
Jeder Aufruf erzeugt eine eigene Datei. Er erfasst das Hauptfenster mit dem ausgewählten
Dokument oder den aktiven modalen WawiCallPro-Dialog. Eine Rücknahme entfernt den
Debug-Befehl, bereits erzeugte PNG-Dateien bleiben im Profil.

Die Diagnosekonsole und die App melden bei fehlender Einrichtung `ConnectionConfigured=false`.
Seit Phase 2, Punkt 4 kommen `ConfigurationFound` und `ConnectionConfigured` aus einer typisiert validierten
Startkonfiguration. Ein konfiguriertes Konto ist noch kein Nachweis einer SIP-Registrierung/Netzwerkverbindung.
Vorgabepfad: `%LOCALAPPDATA%/WawiCallPro/<Pro|FinOffice>/appsettings.json`; über
`WAWICALLPRO_CONFIG_DIR` kann ein absolutes Verzeichnis für isolierte Läufe gesetzt werden.
Vorhandene ungültige Konfiguration verhindert den Start und bleibt erhalten. Fehlermeldungen enthalten feste
Feldangaben, keine Rohwerte. Beide Hosts schreiben umgeleitete Ausgaben als UTF-8. Kennwörter werden
ausschließlich als DPAPI-CurrentUser-Werte gespeichert; Details stehen in `Docs/Vertraege.md`.
Seit Punkt 5 werden `SettingsFormatVersion` und `SettingsUpgradeRequired` gemeldet. Geschrieben wird inzwischen die
Hülle `{"formatVersion":14,"settings":{...},"Logging":{...}}` mit getrennten Benutzer-/Mandanten-/Geräte-/Datenbankbereichen.
Das bisherige unversionierte SIP-Format bleibt beim Lesen unverändert und wird erst bei ausdrücklichem
Speichern aufgerüstet. Neuere Versionen und unversionierte neue Felder verhindern den Start. Schreibende
Änderungen benötigen einen geladenen Snapshot; veraltete Stände werden unter einer Dateisperre abgewiesen.
Seit Phase 2, Punkt 3 durchläuft `--diagnostics` einen echten Standardhost mit DI, Start, Dispatcheraufruf,
Stop und asynchroner Freigabe; JSON wird erst danach ausgegeben. Zusätzlich werden `HostStarted`,
Dispatchertyp und Mandantenauswahl gemeldet. Die App prüft dabei ihre WinForms-Nachrichtenschleife und
den Schließpfad mit einer unsichtbaren Form. Telefonie-, Lexware- oder Datenbank-Fachoperationen laufen noch nicht.

Seit Abschluss von Phase 2 zeigt die Konsole ohne Argument beziehungsweise mit `--status` eine Statustabelle.
Weitere Aufrufe: `--paths`, `--logs`, `--help`. Lange interaktive Tabellen verwenden N/P/G/Q jeweils mit Enter;
bei umgeleiteter Ein- oder Ausgabe werden alle Zeilen ohne Tastaturabfrage ausgegeben. `--diagnostics` bleibt
für Skripte ein einzelnes JSON-Dokument. `--logs` liest einen Snapshot vollständiger JSONL-Einträge und meldet
unvollständige Dateiende(n). Beide Hosts schreiben nur bereinigte Betriebsmetadaten nach
`<Konfigurationsverzeichnis>/logs`; Loggingfehler führen zu einem sichtbaren Fehlerstatus.

Die Renderprüfung verwendet denselben aktiven App-Host und Konstruktorinjektion. Test-Fenstergrößen werden
nach der automatischen Schriftskalierung gesetzt, damit kleine Fenster bei großer Schrift tatsächlich geprüft werden.
Die Mindestgröße wird hierfür nur im Audit auf die Designerbasis zurückgesetzt.

## StripDxLicenseInformation unter Tools

`Tools/StripDxLicenseInformation` übernimmt die lokal geprüfte LxTranslate-Vorlage mit Mono.Cecil 0.11.6.
Tool und `StripDxLicenseInformation.Tests` stehen im Solution-Ordner `Tools`. Die Ausgabe heißt
`WawiCallPro.StripDxLicenseInformation.dll`; sie liegt wie andere eigene Projekte unter
`bin/<Debug|Release>/net11.0` im Toolverzeichnis; seine Tests behalten den Editionsunterordner.

Build, Publish und Velopack übernehmen die vom Compiler erzeugten DevExpress-Lizenzmetadaten.
DevExpress beschreibt das eingebettete `DXLicenseInformationAttribute` als Lizenzhash ohne
personenbezogene Angaben. Der eigentliche Build-Key gehört in die vorgesehene Entwickler- oder
CI-Konfiguration. Die Paketprüfung weist `DevExpress_License.txt` auch in Unterordnern zurück.
Das Tool und Mono.Cecil sind auf eigenständige Werkzeug- und Testaufrufe begrenzt.
[DevExpress-Lizenzschlüssel](https://docs.devexpress.com/GeneralInformation/405494/trial-register/set-up-your-dev-express-license-key)
und [CI-Lizenzierung](https://docs.devexpress.com/GeneralInformation/400604).

```powershell
dotnet build .\Tools\StripDxLicenseInformation\StripDxLicenseInformation.csproj -c Debug -p:LexwareProductLine=Pro
dotnet test --project .\Tools\StripDxLicenseInformation.Tests\StripDxLicenseInformation.Tests.csproj -c Debug -p:LexwareProductLine=Pro
dotnet .\Tools\StripDxLicenseInformation\bin\Debug\net11.0\WawiCallPro.StripDxLicenseInformation.dll --input <assembly-oder-verzeichnis> --dry-run
```

Die Tooltests prüfen Dry-Run, die betroffenen Metadatenstellen, idempotentes Umschreiben,
Ausführbarkeit, Muster und Rekursion, Strong Names und gesperrte Eingaben an isolierten Assemblies.
Der Laufzeitnachweis eines Release-Pakets auf einer Windows-VM ohne DevExpress-Entwicklerinstallation
gehört zur separaten Release-Abnahme.

## Geplante Velopack- und Release-Skripte

Die am 04.11.2026 geprüfte LxTranslate-Übernahme ist im [Velopack-Build-Plan](Velopack-Build-Plan.md)
konkretisiert. Dort stehen Ausgangsversion 1.2.161 für SDK/CLI, eigene PackageIds, App-Bootstrap,
Update-Shutdown, Paket-/Signierreihenfolge sowie der Abnahmeumfang. Das Produkt bindet Velopack noch nicht ein.

Im bestehenden physischen `scripts/`-Ordner sind `build-release.ps1`, `publish-release.ps1`,
`Invoke-VelopackRelease.ps1`, `Invoke-VelopackReleaseUpload.ps1`, `Assert-ReleasePackage.ps1`,
`Set-VelopackSetupFileName.ps1`, `Release.Common.psm1` und die zugehörigen Pester-Fixtures vorgesehen.
Sie werden bei Umsetzung im Solution-Ordner `Scripts` referenziert. Root-BAT-Dateien bleiben dünne Wrapper.
`scripts/build-debug.ps1` und die normalen Debug-Ausgabeordner behalten ihre Funktion.

Release/Publish/Pack arbeiten lokal mit getrennten Produkten und Versionen. Veröffentlichung ist ein
separater ausdrücklicher Schritt. Die Planung berücksichtigt unveränderte Compiler-Ausgaben,
passende Strong-Name-Schlüssel, Authenticode und die Prüfung des endgültigen
NUPKG-Inhalts. LxTranslate-Server-/COM-/Demo-Funktionen und dessen Veröffentlichungseinstellungen werden
nicht als Produktvorgaben übernommen. Für diesen Dokumentationsblock wurden keine Produktbuilds,
Skripttests, Installationen oder Uploads ausgeführt; die Umsetzung bleibt Phase 14 zugeordnet.

## Noch offene Plugin-Buildintegration

Die Quantarix-Vorlage wurde erneut am tatsächlichen Quellcode geprüft: SharedAssembly-Attribut plus
vorheriges Default-ALC-Laden, IsPluginProject und SharedProjectAssembly/SharedPackage sowie der
Buildfilter in Directory.Build.targets und die Host-Kopierziele bilden einen gemeinsamen Vertrag.
Projektverweise auf das Schwester-Repository importieren dessen globale Targets nicht automatisch.
In dessen aktuellem Stand existiert keine Solution.props; WawiCallPro hat eine eigene Solution.props.

Die MSBuild-Auswertung unter `.artifacts/plugin-architecture-review` bestätigt: Pro-Plugin ohne
Pluginflag, Shared-Listen und Signierung; Quantarix-Sample mit Pluginflag, Signierung und einer
SharedProjectAssembly. Die Umsetzung bleibt Phase 4 einschließlich `.deps.json`, privaten/native DLLs,
Build/Publish, gemeinsamer Hostpakete, Typidentitäts- und Entladeprüfung. Dokumentation ist keine
bereits abgenommene Paketierung. Ausführliche Quellen: [Architektur](Architektur.md).

## Datenbankverträge und Tests

Die Datenbankschema-/Repository-Verträge aus Phase 3, Punkt 1 stehen in `Docs/Datenbankschema.md` und
`WawiCallPro.Database.Contracts`. Seit Punkt 2 bestehen Factory, Create-only-Provisioner, Status und
Migrationssteuerung. Der geprüfte Treiberstand umfasst Microsoft.Data.Sqlite 11.0.0,
SQLitePCLRaw.bundle_e_sqlite3 3.0.5, Microsoft.Data.SqlClient 7.1.2, MySqlConnector 3.0.0 und
Npgsql 11.0.0. System.Security.Cryptography.Pkcs ist auf 11.0.0 festgelegt. Ältere PostgreSQL-Profile
mit den aus Npgsql entfernten Multiplexing-Optionen lassen sich weiterhin öffnen.
`WawiCallPro.Database.Tests` prüft Speicherwerte/Schreibanträge sowie Dienste an isolierten SQLite-Dateien.
Die vier Treibertypen werden geschlossen erzeugt; eigene isolierte Serverbestände sind seit Punkt 4 geprüft.
Seit Punkt 3 ist FluentMigrator 8.0.1 mit Core-/SQLite-/SqlServer-/MySql-/Postgres-Runnern eingebunden.
`FluentMigratorEngine` stellt den synchronen Backendadapter mit eigenem Scope je Aufruf, festem
Migrationsnamespace, Provider-Tags und redigiertem Logging bereit. Die vier Konfigurationen werden ohne
Serververbindung aufgelöst; echte Runner-Testmigrationen prüfen SQLite einschließlich Rollback/Wiederanlauf.
Seit Punkt 4 implementieren fünf eigene ForwardOnlyMigration-Klassen die Produktversionen 1–5 mit
providerabhängiger DDL. Gesprächsherkunft enthält Arbeitsplatz-ID, PC-Name und Windows-Benutzer;
Seit Punkt 9 sind Erzeugung/Persistenz der Arbeitsplatz-ID, Betriebssystemerfassung und alle sieben
Dapper-Repositories in beiden Hosts über DI angebunden. Beide Hosts starten weiterhin ohne automatische
DB-Öffnung/-Anlage. Testmigrationen liegen ausschließlich
in der Testassembly und können nicht in den Produktkatalog gelangen.

```powershell
dotnet test --project .\WawiCallPro.Database.Tests\WawiCallPro.Database.Tests.csproj -c Debug -p:LexwareProductLine=Pro
dotnet test --project .\WawiCallPro.Database.Tests\WawiCallPro.Database.Tests.csproj -c Debug -p:LexwareProductLine=FinOffice
```

Der damalige Nachweis zu Punkt 4 umfasst je 155 Tests pro Variante einschließlich 60 Datenbanktests
(13 Vertrags-, 22 Dienst-, elf Runner- und 14 Schemaprüfungen) und Debug-Builds von Database, App und Console.
Protokolle: `.artifacts/phase3-item4`. Vier Diagnose-Hoststarts und Runtime-/Produktlinien-/MMS-Prüfungen
bestanden; App-/Console-Start erzeugt weiterhin nur Betriebslogs. Keine UI-/Renderänderung.
Zusätzliche Serverprüfung unter `.artifacts/phase3-item4/server-audit.ps1`: eigene kurzlebige SQL-Server-
2019-LocalDB-, MySQL-8.4.9- und PostgreSQL-17.9-Instanzen mit eigenen Datenverzeichnissen/Instanznamen.
Alle fünf Migrationen, Versionsstatus, Wiederholung, Unicode/Ticks, ausgewählte CHECKs sowie Auswahl-
Eindeutigkeit und Löschschutz bestanden. Nur diese Testinstanzen wurden gestoppt/entfernt; Lexware-
Bestände blieben unberührt. Diese begrenzte Prüfung ersetzt keine Rechte-, Sperr-, Backup- oder vollständige
Provider-/Repositoryabnahme. MySQL-DDL besitzt keinen versprochenen vollständigen Schrittrücklauf.

## Datenbankverwaltung und Arbeitsplatz einrichten

Beide Hosts verwenden dieselben DI-Dienste und denselben geladenen Konfigurationsstand. SQLite verwendet
standardmäßig communications.db neben appsettings.json. Server-Verbindungszeichenfolgen bleiben
zweckgebunden DPAPI-geschützt; Providerbuilder validieren sie vor dem Start ohne Netzwerkzugriff.
Die Console bietet folgende ausdrückliche Aktionen (Beispiel Pro):

```powershell
$console = '.\WawiCallPro.Console\bin\Debug\net11.0-windows10.0.19041.0\WawiCallPro.Console.Pro.exe'
& $console --db-status
& $console --db-init
& $console --db-migrate
& $console --workstation-init
& $console --db-backup 'D:\Backups\communications-new.db'
```

--db-init erzeugt ausschließlich ein neues Ziel und migriert es; anschließend wird die Arbeitsplatz-GUID
angelegt. --db-migrate aktualisiert ausschließlich einen vorhandenen eigenen Bestand; vorher Sicherung prüfen.
--db-approve-empty ist die ausdrückliche Freigabe eines zuvor vom DBA erstellten, vollständig leeren Ziels.
Ein nach Anlage abgebrochener leerer Serverbestand benötigt diese Freigabe. --db-status liest ausschließlich.
--db-restore mit absolutem SQLite-Sicherungspfad stellt in das konfigurierte, noch nicht existierende Ziel
wieder her; zum Testen WAWICALLPRO_CONFIG_DIR auf ein eigenes absolutes Testverzeichnis setzen.
Bestehende Dateien einschließlich WAL-/SHM-/Journal-Resten werden nicht ersetzt. Serververfahren stehen
in [Datenbankschema.md](Datenbankschema.md); Aufnahmen separat sichern.

workstation.local.json neben appsettings.json enthält Format 1 und eine dauerhafte GUID.
App/Console im selben lokalen Benutzer-/Produktprofil teilen sie; kopierte Profile sind keine neue
physische PC-Erkennung. Kennungsdatei nicht zwischen Arbeitsplätzen duplizieren. Bei unbekanntem Format
oder beschädigter Datei wird keine neue Kennung erfunden. Regulärer Hoststart/--diagnostics erzeugen
weder DB noch Kennung. ICallJournal erfasst beim Gesprächsbeginn PC und effektives Windows-Konto.
Die spätere SIP-Ereignisverarbeitung und App-Einstellungsoberfläche bleiben Phase 7/8.

Aktueller Nachweis Punkt 9: je 242 Tests für Pro/FinOffice, zwölf explizite Debug-Builds, vier
Diagnose-Hoststarts und 26 Console-Datenbankprozesse. Skripte:
scripts/test-database-console.ps1 (nach Builds) und scripts/test-database-backup.ps1 (eigene native Instanzen).
Nachweise `.artifacts/phase3-item9`, `.artifacts/database-console-*`, `.artifacts/backup-audit-*`.
Keine geänderte WinForms-Oberfläche und daher keine neue Layout-/Renderprüfung erforderlich.

Phase 3 ist inzwischen vollständig abgenommen. Abschließender Stand: je 244/244 Tests für Pro/FinOffice,
zwölf Debug-Builds, vier Diagnose-Hoststarts und 26 Console-Datenbankprozesse. Die native Gesamtabnahme
einschließlich Upgrade/realem Fehler/Wiederanlauf, Fremd-/Zukunftsschema, zwei Prozessen, DI-Host und
Backup/Restore läuft für jede Produktlinie mit:

```powershell
.\scripts\test-database-backup.ps1 -FullAcceptance -LexwareProductLine Pro
.\scripts\test-database-backup.ps1 -FullAcceptance -LexwareProductLine FinOffice
```

Beide Läufe auf eigenen SQL-Server-/MySQL-/PostgreSQL-Instanzen bestanden; SQLite verwendet denselben
Abnahmeablauf in Database.Tests. Nachweise: `.artifacts/phase3-item10`. Alle eigenen Instanzen wurden beendet.
Diese lokale Abnahme ändert die folgende Bootstrap-/Remote-CI-Grenze nicht.

## Programmstart, Crashberichte und Lizenzierung

Lizenz-/Startdienste verwenden `Quantarix.License.System` (Client/Core, in deps.json fixiert).
`WawiLicenseRequired` ist in Debug standardmäßig `false` (Entwicklungsmodus), sonst `true`;
eine ausdrückliche Buildvorgabe überschreibt dies. Ein fehlendes Policy-Metadatum aktiviert die Prüfung.
Diagnose und UI-Audit führen keine Aktivierung, Lizenzserverabfrage oder Crashübertragung aus.

Eigene Serverregistrierung: Pro `WAWICALLPRO_PRO`, GUID `65c66e82-4607-4c4e-b7db-c9d9abf1ede2`;
FinOffice `WAWICALLPRO_FINOFFICE`, GUID `df533b52-a06c-48a5-ad60-9f69fd94a4a9`.
Öffentliche RSA-Signaturschlüssel werden als JSON-Mapping von KeyId auf Public-Key-PEM über
`-p:WawiLicensePublicKeysFile=<absoluter-pfad>` eingebettet. Die Repositoryvorlage ist bewusst `{}`
und akzeptiert keine Lizenz. Keine privaten Signaturschlüssel in Produkt oder Repository ablegen.
Die Serverregistrierung und die konkreten öffentlichen Schlüssel sind vor produktiver Nutzung erforderlich.

Öffentliche Betreiberkonfiguration: `<Konfigurationsverzeichnis>/startup.local.json`, beispielsweise:

```json
{
  "licenseServerUrl": "https://lizenzserver.example.invalid/",
  "uploadCrashReports": false,
  "requestTimeoutSeconds": 10,
  "licenseCheckIntervalSeconds": 600,
  "crashFlushIntervalSeconds": 30
}
```

Die Beispieladresse ist kein betriebsbereiter Server. Optional `serverThumbprint` mit SHA-1-/SHA-256-
Zertifikatfingerabdruck; ohne Pin gilt die Windows-TLS-Vertrauensprüfung. Keine globalen LxTranslate-
oder Quantarix-Umgebungswerte beziehungsweise Dev-Zertifikate werden automatisch übernommen.
HTTP ist ausschließlich für ausdrücklich konfigurierte Loopback-Testserver erlaubt. Unbekannte oder
doppelte Felder, Zugangsdaten und ungültige Werte verhindern den Start.

Lizenzen und Aktivierungsnachweis liegen CurrentUser-DPAPI-geschützt unter `license` im Produktprofil.
Der gemeinsame Quantarix-Dialog wird bei erforderlicher Online-Aktivierung verwendet; kein Dialog bei
Diagnose-/Auditläufen. Regelmäßige Status-/Zeitprüfungen stoppen die Anwendung bei Sperrung/Ablauf;
Transportfehler erhalten nur die noch gültige signierte Offlinefrist. Crashupload ist Opt-in,
authentifiziert und löscht Berichte erst nach bestätigtem HTTP-Erfolg.
Nachweis: je 83 Utilities-/sieben App-Tests, sechs Debug-Builds und vier Diagnose-Hoststarts;
`.artifacts/startup-integration`. Tests verwenden kurzlebige RSA-Schlüssel, echte Signaturen/DPAPI
und isolierte HTTP-Antworten; keine echte Aktivierung oder Übertragung ausgeführt.

Normaler App-Start nutzt einen Windows-Mutex je Benutzer, Produktlinie und Konfigurationsprofil.
Zweitstarts fordern die Wiederherstellung/Aktivierung der bestehenden Hauptansicht an; Anforderungen
während des Starts bleiben vorgemerkt. Pro und Financial Office können parallel laufen. Diagnose
und Audit beanspruchen diesen Schutz nicht. StartMinimized aus den bestehenden Benutzervorgaben
wird beim normalen Start berücksichtigt.

Abschließender Stand: 325 Tests Pro/292 FinOffice, vier Debug-Hostbuilds und vier Diagnose-Hoststarts,
Bundle-/Hash-/Shared- sowie native Abhängigkeitsprüfung bestanden. Gezielte unsichtbare Renderprüfung
für MainForm und FrmLicenseKeyInput im aktiven Skin Basic, leer/befüllt, kleine/größere Fenster und
10-/16-Punkt-Schrift: 64 PNGs unter `.artifacts/startup-integration/ui`, visuell kontrolliert.
150% ist eine Layoutsimulation, kein nativer Monitor-/DPI-Test; Vordergrundwechsel wurden nicht
automatisiert auf dem Benutzerdesktop ausgelöst. Der Test erstellt auch Kindhandles ausdrücklich,
damit unangezeigte Forms tatsächlich ihre Inhalte statt leerer Flächen rendern.

AGENTS-Nachprüfung vom 06.11.2026: Hintergrundfenster verwenden zusätzlich ShowWithoutActivation
und WS_EX_NOACTIVATE, da Opacity=0 allein keine Aktivierung verhindert. Der native Test prüft den
HWND-Stil und dass das Diagnosefenster nicht Vordergrundfenster wird; normale Fenster behalten
ihren bisherigen Stil. Je zwölf App-Tests und Diagnose-Starts für Pro/FinOffice bestanden;
`.artifacts/agents-audit`. Kein neuer Nachweis für Monitor-DPI, Splash oder Zweitinstanz-Fokusübergabe.

Nachtrag Programmstart: lokale Crashberichte liegen unter `<Konfigurationsverzeichnis>/crash-reports`.
Je Prozess wird der erste fatale Fehler einmal gespeichert, auch vor erfolgreichem Hoststart.
Die Queue enthält maximal 64 atomare JSON-Dateien mit bereinigten Methodenstacks und keinen
rohen Fehlermeldungen, Exception.Data oder Quellpfaden. Diagnose-Starts bleiben fensterlos;
normale Abbrüche erzeugen keine Crashmeldung. Nachweis `.artifacts/startup-integration`:
je 69 Utilities-/vier App-Tests, vier Debug-Hostbuilds und vier Hostdiagnosen für Pro/FinOffice
sowie ein realer Startfehler mit genau einem gespeicherten Bericht.

## Pro-Adapter: isolierte Prüfung

Phase 5/Punkt 1 ergänzt `WawiCallPro.Plugins.Lexware.Pro.Tests` in der Solution. Die vorhandenen
Produktlinienfilter schließen das Pro-Testprojekt bei FinOffice zusammen mit dem Pro-Adapter aus.

```powershell
dotnet test --project .\WawiCallPro.Plugins.Lexware.Pro.Tests\WawiCallPro.Plugins.Lexware.Pro.Tests.csproj -c Debug -p:LexwareProductLine=Pro
```

33 Fälle prüfen den echten Quantarix-Client mit isoliertem HTTP-Handler und PropertyStore-Dateien:
Mehrfirmenkatalog/Berechtigungen, leere und fehlerhafte Antworten, Tokenablehnung/Erneuerungsgrenze,
parallele Firmenscopes, Fehlercodes, Abbruch und private Transportfreigabe. Produktive Credentials
und Client-Identität werden damit nicht eingerichtet; diese bleiben Phase 5/Punkt 8 zugeordnet.
Der ergänzte Infrastrukturtest prüft private scoped DI-Dienste und ihre vollständige Freigabe vor
ALC-Unload. Nachweis: 299 Tests Pro/266 FinOffice, zehn explizite Debug-Builds der betroffenen Projekte
und beider Hosts, vier Diagnose-Hoststarts sowie Deployment-/Hash-/Shared- und Native-Prüfungen.
Logs unter `.artifacts/phase5-item1`. Kein echter Lexware-Datenzugriff und keine geänderte UI-Fläche.

## FinOffice-Adapter: isolierte Prüfung

Phase 5/Punkt 2 verwendet den vorhandenen PcfkInstallationManager, Mandantenkatalog und DataAccess.
Die Installation wird erst bei einem expliziten Verzeichnisabruf erkannt, nicht beim Hoststart.
Alle Quellverbindungen sind read-only. CompanyKey enthält Produktlinie, Installationskennung und
Mandantennummer; unbekannte oder fremde Schlüssel werden ohne Verbindung zu einer anderen Firma abgewiesen.
Lokale Dateirechte bestimmen den Zugriff; eine API-basierte Lexware-Benutzerberechtigung wird nicht behauptet.

```powershell
dotnet test --project .\WawiCallPro.Plugins.Lexware.FinOffice.Tests\WawiCallPro.Plugins.Lexware.FinOffice.Tests.csproj -c Debug -p:LexwareProductLine=FinOffice
```

20 Fälle nutzen ausschließlich eigene temporäre SQLite-Dateien und den echten Quantarix-Repository-/
Verbindungsstack. Die Registry-Erkennung wird über IPcfkInstallationManager isoliert. Lesen, tatsächlicher
Schreibschutz, zwei getrennte Mandanten, parallele Aufrufe, Abbruch, Freigabe und feste Fehlercodes sind geprüft.
Die System.Data.SQLite-Laufzeit benötigt die passende native SQLite.Interop.dll aus dem fixierten
sqlite-Schwesternrepository. Seit 22.11.2026 gelten die unten dokumentierten zentralen Architektur-
und Editionsregeln: passende Konfiguration zwingend, kein stiller Release-Ersatz im Debug-Build.
Keine native SQLite.Interop-DLL im Pro-Paket.
Host-Projektreferenzen kopieren Plugininhalte nicht zusätzlich ins Hostroot; das vorhandene Deploymenttarget
stellt das vollständige private Bundle bereit. Die Produktlinienfilter schließen das jeweils fremde Testprojekt aus.
Nachweise `.artifacts/finoffice-*`; keine geänderte Oberfläche und keine GUI-Prüfung erforderlich.

## Geschäftspartnerabbildung

Phase 5/Punkt 3 ergänzt Geschäftspartnerabfragen in beiden Adaptern. Pro verwendet isolierte Antworten
mit dem echten API-Client; FinOffice eigene SQLite-Dateien und den echten Repository-/Verbindungsstack.
52 Pro- und 34 FinOffice-Adapterfälle prüfen Identitäten, Rollen/Owner, Quelltypen, Suche/Paging,
bestätigtes Nichtvorhandensein, defekte/mehrdeutige Daten, Mandantengrenzen und Abbruch. Gemeinsame
Vertrags-/Core-/Utilities-/Datenbanktests sowie Builds/Diagnosen beider Produktlinien und die
Deployment-/Native-Prüfung liegen unter `.artifacts/phase5-parties`. Keine produktiven Wawi-Zugriffe.
Phase 5/Punkt 4 ergänzt Anschriften und Nummern: 61 Pro-/38 FinOffice-Adapterfälle sowie 88
Datenbankfälle prüfen Felder/Quellen, Format-/Typenerhalt, Adressbezug, Cache-Rücklauf und Migration 8.
Die Migration erweitert Stammdaten-/Adressprovenienz und den ursprünglichen Ländertext; bestehende
Versionen werden nicht geändert. PCFK bietet im geprüften Schema keine separaten Zusatzanschriften
oder Mobilnummern im Hauptstamm; entsprechende Grenzen stehen in [Vertraege.md](Vertraege.md).
Builds/Diagnosen und gemeinsame Regressionen beider Produktlinien sowie Bundle-/Native-Prüfungen liegen
unter `.artifacts/phase5-addresses`. Die Capability-Matrix bleibt ein gesonderter Punkt.

Phase 5/Punkt 5 verbindet Quellabruf und revisionsgeschützte Veröffentlichung über den gemeinsamen
`ICompanyOperation`-Vertrag. Auch Plugins erreichen ihn über `ICompanyContext.BeginOperation` ohne
Core-Abhängigkeit. Daten und Fehlercallbacks alter Auswahlen werden gleichermaßen gesperrt; eigene
Gesprächs-/Viewkontexte und explizite Mehrmandantenabrufe bleiben von der Hauptauswahl unabhängig.
Die Pluginlaufzeit verwirft abgebrochene Rückgaben erst nach tatsächlichem Abschluss der Quellarbeit
und behält zurückgegebene Ressourcen bis zur Freigabe. Ein eigener Fixture-Test prüft zusätzlich
abgebrochene wartende Aufrufe, Stop trotz abgelaufenem Token und den freigegebenen Collectible-Ladekontext.

Nachweis: 337 Tests Pro / 314 FinOffice (je 14 Verträge, 86 Core, 87 Utilities, 88 Datenbank und
62 Pro- beziehungsweise 39 FinOffice-Adapterfälle), Builds beider Produktlinien mit explizitem
`-c Debug -p:Platform="Any CPU"` in regulären Ausgabeordnern, vier fensterlose Hostdiagnosen und
gezielter Rider-Build ohne Konfigurationswechsel bestanden. Isolierte API-/SQLite-Tests verknüpfen
laufende Adapterabrufe mit einem echten Auswahlwechsel; neue Daten bleiben der neuen Firma zugeordnet.
Bundle-/Hash-/Shared-Prüfung und vier Native-Szenarien bestanden. Logs `.artifacts/phase5-company-switch`.
Keine geänderten Oberflächen, sichtbaren GUI-Läufe, echten ERP-Zugriffe oder neuen Releasepakete in diesem Block.

## Abhängigkeiten und CI

Nachtrag Main-App vom 07.11.2026: Der gemeinsame Rahmen folgt direkt LxTranslate.App mit Ribbon,
DockManager und DocumentManager/TabbedView. Der Einstellungsdialog enthält die Mehrfachauswahl
der Cache-Mandanten; das Hauptfenster besitzt keine Mandantenanzeige. Format 2 ergänzt
`companies[].includeInPhoneCache` und den optionalen Anzeigenamen. Versionen 0/1 bleiben lesbar,
erhalten beim Lesen unverändert ihre Versionskennung und werden erst beim ausdrücklichen Speichern
auf 2 umgestellt. Keine automatische Cachefreigabe aus alten Nummernkontexten.
AppShellTests prüfen den Einstellungs-/Konfliktpfad, Mandantentrennung, echte SQLite-Historie/Notizen,
View-Lebensdauer und wartenden Abbruch. Gezielte Bildprüfungen liegen unter `.artifacts/app-shell`
und `.artifacts/startup-integration/ui`; keine SIP-/Live-ERP-Abnahme in diesem UI-Schritt.

Nachtrag Telefon-Cache vom 07.11.2026: `PhoneCacheServiceTests` prüft zwölf isolierte Szenarien
mit echten SQLite-Repositories und ersetzter Wawi-Quelle: vollständige Quellidentität, direkte und
adressgebundene Nummern, Duplikate, Quellfehler, bestätigte Leerbestände, Abbruch, Auswahländerungen,
Revisionskonflikte, Normalisierungsversionen sowie DB-Zielwechsel. Ein AppShell-Bedienungstest
prüft Speichern der Auswahl, tatsächlichen Cacheaufbau, Status, Buttons und wartenden Abbruch.
Die geänderte Telefon-Cache-Seite wird ohne sichtbare Fenster mit leeren/gefüllten Daten,
kleinem Fenster, 10/16-Punkt-Schrift und 150%-Layoutsimulation geprüft;
Bilder: `.artifacts/app-shell/settings-ui`. Die fokussierte Renderprüfung lässt sich mit
`--filter FullyQualifiedName~SettingsDialogRenders` hinter dem Testhost-Trenner `--` aufrufen.
Für weitere App-Tests begrenzt `LX_UI_AUDIT_SURFACES=FrmSettings` die allgemeinen Startup-Renderings.
Kein neuer SQL- oder Migrationscode, keine Live-Wawi- oder SIP-Prüfung in diesem Schritt.
Abschlussprüfung: je 100 Utilities- und 20 App-Tests für Pro/FinOffice bestanden;
App und Console beider Produktlinien in Debug / Any CPU ohne Warnungen/Fehler gebaut.
Der gezielte abschließende Rider-Build ist mit unveränderter IDE-Konfiguration ebenfalls erfolgreich.

Für Änderungen an Migrationen oder produktivem SQL ist zusätzlich die native Prüfung aller Zielsysteme
verbindlich; MySQL und MariaDB werden getrennt ausgeführt:

```powershell
.\scripts\test-database-providers.ps1 -LexwareProductLine FinOffice
.\scripts\test-database-providers.ps1 -LexwareProductLine Pro
```

Die Prüfung verwendet die installierten MySQL-/PostgreSQL-Kommandozeilenwerkzeuge, SQL Server LocalDB
und MariaDB (`-MariaDbBin` optional explizit). Sie läuft in Debug / Any CPU, startet eigene unsichtbare
Loopback-Instanzen und beendet diese auch bei Fehlern. Nachtrag vom 07.11.2026: je 89 Datenbank- und
87 Utilities-Tests, Builds beider Hosts/Varianten, unveränderter aktiver Rider-Build und alle nativen
Serverläufe bestanden; `.artifacts/provider-compatibility`. Neuaufbau 1–8, gefülltes Upgrade 7 → 8,
Quellmetadaten/Unicode/Feldgrenzen sowie MySQL-/MariaDB-Rollen sind geprüft. Die vollständigen
Schemadefinitionen stehen jetzt in den einzelnen Migrationsklassen. Details: [Datenbankschema](Datenbankschema.md).

Der anschließende Nutzerauftrag verwendet nun unmittelbar FluentMigrators `Create.Table`/`WithColumn`,
`Create.Index`, `Alter.Table`, `Delete.Table`, `Rename.Table` und `Computed`; kein SchemaTable-Builder.
Die Generatorergänzung übernimmt nur fehlende Inline-Constraints und die utf8mb4-Abbildung von `AsString`.
89 Datenbanktests und 87 Hosttests je Variante sowie die nativen Neuaufbau-/Upgrade-/Repository-/Hostläufe
auf allen fünf Engines wurden für diesen Stand erneut ausgeführt; `.artifacts/fluent-migrations`.
Das vollständige [deutsche Spaltenverzeichnis](Datenbank-Tabellen-und-Spalten.md) wurde gegen das tatsächlich
erzeugte Schema abgeglichen, einschließlich NULL-Angaben, Datentypen, Einheiten und Beziehungen.

Phase 4 ist lokal vollständig abgenommen. Pluginprojekte sind signiert und dynamisch ladbar;
WawiCallPluginKeyFile zeigt standardmäßig auf den vorhandenen Quantarix-Plugin-Schlüssel im
Schwesterrepository und kann explizit überschrieben werden. Keine zusätzliche private Schlüsselkopie.
SharedProjectAssembly/SharedPackage stehen zentral in Directory.Build.props; ein eingebettetes
Runtime-Manifest und der Quantarix-Zusatznamen-Hook sichern die Default-ALC-Auflösung.
Directory.Build.targets importiert/adaptiert den Sharedfilter und liefert rekursive Pluginbundles
nach Build/Publish. Die Bundleprüfung kontrolliert Hashgleichheit und das Fehlen gemeinsamer Kopien:

```powershell
.\scripts\test-plugin-deployment.ps1
.\scripts\test-plugin-native.ps1
```

Nachweis je Pro/FinOffice: 265 Tests, Debug-Builds, vier Publishes und deren Pluginhoststarts,
private/native Fehlerszenarien und geordneter Shutdown; `.artifacts/phase4-item8`.
Native Proben nutzen lokale OS-Testkopien nur unter .artifacts und eigene Prozesse, keine Testbinärdateien
im Produktrepository. Konkrete Lexware-Adapter und Fachviews bleiben in ihren folgenden Fachphasen.

`bootstrap.ps1` klont nur fehlende Schwester-Repositories und verwendet dann die im Manifest fixierte Revision.
Vorhandene Arbeitskopien werden nie automatisch gepullt, zurückgesetzt oder auf einen anderen Commit umgestellt.
Lokale Änderungen werden gemeldet und erhalten. `-RequireClean` lehnt solche Änderungen für einen reproduzierbaren
CI-Stand ab; fehlende oder abweichende Revisionen sind ebenfalls Fehler.

Der interne Build in `.github/workflows/debug.yml` ist auf Pushes und manuelle Läufe für `main`
in einem privaten Repository begrenzt. In einem öffentlichen Repository läuft nur die gehostete
PR-Prüfung. Ein gegebenenfalls noch dort registrierter selbst gehosteter Runner muss in GitHub
entfernt oder vom Repository getrennt werden. Die Job-Bedingung schützt den eingecheckten Workflow.
Die Zugriffsgrenze für andere Workflows liegt in GitHub.

Im privaten Build-Repository den Windows-x64-Runner mit Label `quantarix` über eine Runner-Gruppe
auf den freigegebenen Workflow auf `main` begrenzen. Jeder Matrix-Job checkt `WawiCallPro` unter
einem neu erzeugten `wcp-ci-<ID>`-Verzeichnis aus. Der Bootstrap legt seine Schwester-Repositories
und `src/`-Abhängigkeiten darin an. Damit können auch auf demselben Runner zwei Jobs unterschiedliche
Pins auschecken. Der letzte Workflow-Schritt räumt das jeweilige Verzeichnis auch nach Fehlern auf.
Die Debug-COM-Registrierung ist für diesen temporären CI-Checkout deaktiviert.
Der Runner benötigt PowerShell 7, das .NET-SDK, passende Git-Leserechte für die Schwester-Repositories und
vorab konfigurierte DevExpress-Paketberechtigungen. Der Checkout verwendet die dokumentierte
[GitHub-Checkout-Action](https://github.com/actions/checkout), ohne Git-Zugangsdaten im Checkout zu persistieren.

Beim geprüften Push im öffentlichen Repository war der interne Windows-Job übersprungen.
Die B15-Abnahme erfolgt auf dem Windows-Rechner im vorhandenen WawiCallPro-Checkout mit
`./scripts/test-headless.ps1 -ProductLine Pro -NoBuild`. Die Prüfung nutzt die vorhandenen Pro-Debug-Ausgaben.
`bootstrap.ps1 -CheckOnly -RequireClean` bestätigte alle 15 Manifest-Pins in isolierten Checkouts.
Die beiden Git-Bundles wurden zusätzlich aus lokalen Basisrevisionen eingespielt.
[Geprüfter GitHub-Lauf](https://github.com/ElDuderinoBerlin/WawiCall/actions/runs/46424908941).

Buildprotokolle und erzeugte Solution-Filter liegen unter `.artifacts/build` und werden nicht eingecheckt.
Für einen Push ist ein ausdrücklicher Auftrag erforderlich. Lokale Commits erfolgen pro
abgeschlossenem Checklistenpunkt.

## Release-, Publish- und Velopack-Skripte

Die Root-Aufrufe stehen wie bei LxTranslate im Solution-Ordner `Scripts`. Sie verwenden PowerShell 7;
die Arbeitslogik liegt unter `scripts`. Ohne Produktvorgabe laufen Pro und FinOffice nacheinander.
BAT-Aufrufe erhalten benannte PowerShell-Parameter; die positionsbezogene LxTranslate-Syntax wird nicht übernommen.
`-Version` ist optional und verwendet sonst die Version aus `Solution.props`.

```powershell
.\release-build.bat -ProductLine Pro -Version 0.1.0
.\release-publish.bat -ProductLine Pro -Version 0.1.0
.\debug-publish.bat -ProductLine FinOffice
.\velopack-release-pro.bat -Version 0.1.0
.\velopack-release-finoffice.bat -Version 0.1.0
.\velopack-release-all.bat -Version 0.1.0
.\velopack-pack.bat -ProductLine Pro -Version 0.1.0
.\scripts\test-release-scripts.ps1
```

`release-build` baut einen Produktlinienfilter und führt die eigenen passenden Testprojekte aus.
`release-publish` veröffentlicht App und Console self-contained für win-x64, ohne SingleFile/Trimming.
Beide Hosts verwenden dieselbe Desktop-Laufzeit; abweichende gemeinsame Dateien sind ein Fehler.
Plugins werden rekursiv mitgenommen. Der Host erfasst die SHA-256-Werte der ausgelieferten Plugin-Dateien
aus den kopierten Originaldateien.
Paketprüfung, zwei fensterlose Hostdiagnosen und ein SHA-256-Inventar schließen jeden Publish ab.
`debug-publish` nutzt denselben Ablauf mit Debug.

`velopack-release` führt Build/Tests → Publish → Pack/Paketprüfung aus, `velopack-pack` verwendet den
letzten erfolgreichen Release-Publish derselben Produktlinie und Version. SDK und lokale CLI sind
gemeinsam auf 1.2.161 fixiert. Paketidentitäten: `WawiCallPro.Pro` / `WawiCallPro.FinOffice`, Kanal `win`.
Ein optionales `-Icon` akzeptiert eine vorhandene ICO-Datei. Setupnamen enthalten die Paketversion.
Die Skripte ändern keine aktive IDE-Konfiguration und starten keine sichtbare Anwendung.

Jeder Lauf erhält einen neuen Ordner unter `.artifacts/release/<Produktlinie>/<Version>/runs/`.
Vorhandene Ausgaben werden nicht gelöscht. `latest-Release-publish.json` bzw. `latest-Debug-publish.json`
verweisen erst nach vollständiger Prüfung auf einen neuen Publish. Protokolle, Publish-/Release-Manifeste
mit Commit, Dirty-Status, Abhängigkeitsrevisionen und Dateihashes liegen beim jeweiligen Lauf.
Reguläre Buildausgaben bleiben unter `bin/<Konfiguration>/<Produktlinie>` erhalten.

Es gibt keine WawiCallPro-Demoidentitäten und keine Übernahme fremder Uploadserver. Pakete werden lokal
ohne Authenticode erstellt; produktive Signierung, Installation und N→N+1-Updateabnahme sind noch offen.
Die frühe Velopack-Integration installiert keine automatische Updateprüfung oder Updateanwendung.
Der getrennte Uploadhelfer unterstützt ein ausdrücklich angegebenes lokales/UNC-Feedverzeichnis:

```powershell
.\scripts\Invoke-VelopackReleaseUpload.ps1 -Mode Prepare -ProductLine Pro -Version 0.1.0 -ReleasesDirectory '<packages>'
# Nur bei ausdrücklich gewünschter Veröffentlichung:
.\scripts\Invoke-VelopackReleaseUpload.ps1 -Mode Upload -ProductLine Pro -Version 0.1.0 -ReleasesDirectory '<packages>' -DestinationDirectory 'D:\ReleaseFeed\pro\win-x64'
```

Der Helfer prüft Produkt, Version, Größe und SHA-1 aus dem Velopack-Feed, kopiert unveränderliche Nutzdateien
vor dem Feed und ersetzt zuletzt die Feeddatei im Ziel. Frühere Versionen bleiben im Feed enthalten.
Vorhandene Dateien mit abweichendem Inhalt führen zum Fehler. Netzwerk-/Hosterbetrieb und konkurrierende
Veröffentlichungen sind damit noch nicht abgenommen; pro Feed nur einen Veröffentlichungsprozess verwenden.

`generate-git-update-list.ps1` entspricht der LxTranslate-Vorlage mit WawiCallPro-Titel; Azure-Übersetzung
ist optional und benötigt einen eigenen Schlüssel über die Umgebung oder interaktive Eingabe.
`package-update.bat -ListOnly` zeigt Paketupdates an. Änderungen erfordern explizit
`-Package PaketId@Version` und betreffen nur eigene Projekte der gewählten Produktlinie, keine
Schwester-Repositories. Velopack/DevExpress bleiben zentral gemeinsam zu aktualisieren.

## Warenwirtschaftszugang (08.11.2026)

Das aktuelle Einstellungsformat ist Version 3; unversionierte sowie Version-1/2-Dateien bleiben
lesbar. Die lokale Einrichtung erfolgt über die passende Console-EXE mit `--erp-configure`.
Ablauf, DPAPI-Schutz, Start-Snapshot und geprüfte Client-Key-Buildvorgaben stehen in
[Vertraege.md – Warenwirtschaftszugang](Vertraege.md#warenwirtschaftszugang-und-lokale-einrichtung-08112026).
Diese Einrichtung führt keine Anmeldung und keinen Fachabruf aus; ein erfolgreicher Build oder
Hostdiagnosestart belegt keine Anmeldung am tatsächlichen Lexware-Server.

## Pluginverwaltung und Testplugin (09.11.2026)

Lokale Debug-Builds stellen neben dem passenden Lexware-Plugin das signierte Testplugin
`WawiCallPro.Plugins.JtlWawi` bereit. Die App enthält dort außerdem `DummyStatus` und `DummyClock`.
Der Loader aktiviert unter Einstellungen → Plugins jeweils ein Warenwirtschaftsplugin.
Publish-Ausgaben enthalten das gewählte Lexware-Plugin. Die Paketprüfung für Velopack weist die
Beispielplugins zurück. `scripts/test-plugin-deployment.ps1` prüft die Plugin-Dateien beider Hosts.
Format 4 ergänzt `user.activePluginId`; alle bisherigen Einstellungsformate bleiben lesbar.
Die gezielte Dialogrenderprüfung verwendet `LX_UI_AUDIT_SURFACES=FrmSettings`; alte Dokumentrouten
für SettingsPage/PluginPage werden nicht mehr geöffnet. Details stehen in [Architektur.md](Architektur.md)
und [Vertraege.md](Vertraege.md#pluginwahl-in-frmsettings-09112026).

### Eigener CSCore-Audioendpunkt

Für WAV-Mischung und Konvertierung einen absoluten Pfad mit Laufwerksbuchstaben verwenden,
zum Beispiel `D:\Aufnahmen\Gespräch.wav`. Direkte UNC-Pfade wie
`\\server\freigabe\Gespräch.wav` und Windows-Gerätepfade werden von diesen Audiofunktionen
abgewiesen. Ein verbundenes Netzlaufwerk kann über seinen Laufwerksbuchstaben angesprochen
werden, sofern es für den ausführenden Windows-Benutzer verfügbar ist und die nötigen
Dateizugriffe erlaubt. Für reproduzierbare Audioprüfungen Dateien lokal bereitstellen.

Die Diagnosekonsole kann lokale Ansagen mit installierten Windows-Stimmen erzeugen. Die Stimm-ID
ist optional. Ohne explizite Auswahl verwendet Windows die Standardstimme. Die UTF-8-Datei
enthält höchstens 4000 Zeichen. Die WAV-Ausgabe wird neu angelegt. Die Vorschau nutzt die in den
Audioeinstellungen gewählte Ausgabe und Lautstärke.

```powershell
.\WawiCallPro.Console.FinOffice.exe --announcement-voices
.\WawiCallPro.Console.FinOffice.exe --announcement-speech 'D:\Audio\Ansage.txt' 'D:\Audio\Ansage.wav'
.\WawiCallPro.Console.FinOffice.exe --announcement-preview 'D:\Audio\Ansage.wav'
```

Die Hauptsolution referenziert unter `src` direkt
`../SIPSorceryMedia.Windows.CSCore/src/SIPSorceryMedia.Windows.CSCore.csproj`.
`WawiCallPro.Audio` verwendet dessen `WindowsAudioEndPoint` über eine typisierte
`ISipMediaSessionFactory`; es wird kein NAudio-Endpunkt eingebunden. Die Bibliothek
bleibt an ihrem vorhandenen Ort und wird nicht in das WawiCallPro-Repository kopiert.
Die konsumierenden Windows-Hosts und ihre Tests verwenden dafür
`net11.0-windows10.0.19041.0` (Windows 10 ab Build 19041). Eigene Plugins und plattformneutrale
Projekte verwenden `net11.0-windows` beziehungsweise `net11.0`. Build- und Prüfscripte verwenden den
entsprechend angepassten Host-Ausgabeordner.

### Externe MMS.Office-Leseroutine (14.11.2026)

Die Outlook-Importkorrektur ist direkt in `D:\Application-Development\MMS.Office` angewandt.
Der Ordner besitzt kein Git-Repository. Deshalb enthält
[mms-office-outlook-import.patch](../scripts/patches/mms-office-outlook-import.patch) den vollständigen
Änderungsstand für `Outlook/MailProvider.cs`, `Outlook/OutlookConfig.cs` und drei neue Importdateien.
Das eigenständig aufrufbare [Prüfprojekt](../Tools/OutlookImport.Tests/OutlookImport.Tests.csproj)
kompiliert die echten externen Reader-/Workerquellen mit Test-Doubles, ohne Outlook zu starten.
Es ist bewusst nicht Teil der regulären Hostsolution und führt keine Office-Laufzeitabhängigkeit in die Hosts ein.

```powershell
dotnet build ../MMS.Office/MMS.Office.csproj -c Debug -p:Platform=AnyCPU --no-incremental
dotnet test --project Tools/OutlookImport.Tests/OutlookImport.Tests.csproj -c Debug '-p:Platform=Any CPU' --no-progress
```

Bei anderer Ablage `-p:MmsOfficeDirectory=<absoluter MMS.Office-Pfad>` an den Testbefehl anhängen.
Aktueller Nachweis: 21 Tests bestanden, Bibliotheksbuild ohne Fehler; der vollständige Altprojektgraph
meldet 930 Nullable-/Framework-/sonstige Warnungen. Keine Warnung in den drei
neuen Importdateien. Logs im Workspace: `.office-import-{baseline,build,tests}.log`.
Die 44 bestehenden öffentlichen MailProvider-Deklarationen wurden gegen die Sicherung verglichen.
Anwendbarkeit und Rücknehmbarkeit des Patches wurden ohne Änderung der Quellen geprüft:

```powershell
git -C ../MMS.Office apply --reverse --check --ignore-space-change "$PWD/scripts/patches/mms-office-outlook-import.patch"
```

Für eine Rücknahme nach Beenden aller Leser denselben Befehl ohne `--check` verwenden; vorher
spätere lokale Änderungen sichern. Die Ausgangsdateien dieses Arbeitslaufs liegen zusätzlich unter
`.artifacts/outlook-import/baseline`. Kein Schema-/Datenformatwechsel, keine produktiven Maildaten im Test.
Nicht nachgewiesen sind native COM-/Profil-/Object-Model-Guard-Zustände, parallele Mailbewegungen,
echte PST-/Exchange-Ordner und die WawiCallPro-Anbindung. Dafür eine freigegebene Test-Mailbox verwenden.

## Gemeinsam geladene Registry-Corebibliotheken (14.11.2026)

Seit 22.11.2026 wird jeweils nur die gewählte Produktlinie vorab im Host geladen. Pro verwendet
`Quantarix.Lexware.Core` und `Quantarix.Lexware.APIService`, FinOffice `Quantarix.Pcfk.Core`,
`Quantarix.Pcfk.DataAccess` und `System.Data.SQLite`. `SharedProjectAssembly`/`Preload` und die
normalen Projektreferenzen sind bedingt; API-/Datenzugriff liegen gemeinsam im Host statt nochmals
privat im Plugin. Der Pro-HTTP-Support verwendet ebenfalls die Hostinstanz.

`GenerateWawiSharedPackageManifest` übernimmt diese Namen in `WawiCallPro.SharedPackages`;
`SharedPluginContracts.EnsureLoaded` lädt sie vor Managererzeugung im Default-ALC. Die Factory
übergibt dieselben Namen an die Quantarix-Laufzeit. Die zusätzliche Installationsprüfung der anderen
Produktlinie prüft die gleichen Registry-Merkmale lokal, ohne deren Core-Assembly auszuliefern.
Beide Produktlinien werden weiterhin unabhängig geprüft; Fehler sperren Lexware-Funktionen.

Die Deploymentprüfung wertet die bedingten Regeln mit MSBuild aus und prüft weiterhin Manifeste,
private Dateien/Hashes und das Fehlen privater Kopien der gemeinsam geladenen Assemblies.
`-Configuration` bezeichnet den gebauten Stand, `-HostOutputRoot` einen lokalen Publish-Stamm
mit `App` und `Console`. Unmittelbar nach dem Build derselben Edition prüfen; der nächste
Editionsbuild überschreibt die gemeinsamen Ausgaben.
Beispiel im Repositoryroot in Debug/Any CPU; Pro separat genauso bauen und prüfen:

```powershell
$productLine = 'FinOffice'
dotnet build WawiCallProSolution.sln -c Debug -p:Platform="Any CPU" -p:LexwareProductLine=$productLine --no-incremental
pwsh -NoProfile -File scripts/test-plugin-deployment.ps1 -ProductLine $productLine -Configuration Debug
dotnet publish WawiCallPro.App/WawiCallPro.App.csproj -c Debug -p:Platform="Any CPU" -p:LexwareProductLine=$productLine --no-build --no-restore -o ".artifacts/core-sharing/publish/$productLine/App"
dotnet publish WawiCallPro.Console/WawiCallPro.Console.csproj -c Debug -p:Platform="Any CPU" -p:LexwareProductLine=$productLine --no-build --no-restore -o ".artifacts/core-sharing/publish/$productLine/Console"
pwsh -NoProfile -File scripts/test-plugin-deployment.ps1 -ProductLine $productLine -Configuration Debug -HostOutputRoot ".artifacts/core-sharing/publish/$productLine"
pwsh -NoProfile -File scripts/test-plugin-deployment-negative.ps1 -ProductLine $productLine -Configuration Debug -HostOutputRoot ".artifacts/core-sharing/publish/$productLine"
```

Negativprüfungen verändern ausschließlich eine zuvor positiv geprüfte Kopie unter `.artifacts`:
je ein fehlender Host-Core, zusätzliche gemeinsame Kopie, fehlende/veränderte private DLL und fehlendes
Manifest. Jede Änderung wird im `finally` zurückgenommen; danach muss die Baseline erneut bestehen.
Reguläre Hostausgaben werden vor jeder Mutation als Testziel abgewiesen.

Nachweis je Edition: 52 Host-/Plugin- und 25 Console-Prüfungen, vier reguläre und vier Publish-
Bundleprüfungen sowie sechs Negativprüfungen bestanden. Der tatsächliche Fachpluginaufbau erfolgte
isoliert ohne Registry-/Quellabfrage. Eine signierte Fixture mit alten Privatkopien belegt die Default-
ALC-Typidentität; ihre private Abhängigkeit bleibt im collectible Kontext. Bestehende Unload-/Shutdown-/
Installationssperrprüfungen und 50 Release-Skriptprüfungen bestanden. Beide Builds in Debug/Any CPU:
null Fehler, je 26 bekannte externe CSCore-Warnungen. Vier lokale frameworkabhängige Debug-Publishes;
FinOffice ist die reguläre Startausgabe. Keine GUI-Änderung; keine produktiven Profile oder Quelldaten.
Kein neuer Release-Setup-, Signierungs-, Installations- oder Update-Nachweis.
Logs `.core-sharing-*.log`, Publishkopien `.artifacts/core-sharing/publish/{Pro,FinOffice}/{App,Console}`.

Rollback: den gesamten Änderungsschritt zurücknehmen und Hosts/Plugins derselben Edition neu bauen
und publizieren. Vorladen und Dateibereitstellung zusammen zurücknehmen, keine einzelne Host-Core-DLL
manuell entfernen. Konfigurationen und Bestandsdaten bleiben unverändert.

## Editionsgetrennte Lexware- und native SQLite-Ausgabe (22.11.2026)

| Edition | Ausgelieferte Bibliotheken dieser Gruppe | In dieser Edition ausgeschlossen |
|---|---|---|
| Pro | Quantarix.Lexware.Core, Quantarix.Lexware.APIService | Quantarix.Pcfk.Core, Quantarix.Pcfk.DataAccess, System.Data.SQLite, SQLite.Interop |
| FinOffice | Quantarix.Pcfk.Core, Quantarix.Pcfk.DataAccess, System.Data.SQLite (Projekt System.Data.SQLite.NetStandard21), eigene SQLite.Interop | Quantarix.Lexware.Core, Quantarix.Lexware.APIService |

Die Produktwahl bleibt wie bei LxTranslate in `Solution.props`. Die ausgeschlossenen Namen gelten
für DLL/PDB/XML in Host-, Plugin- und Runtime-Unterordnern. Build und Publish entfernen auch
das gesamte Pluginverzeichnis der jeweils anderen Edition sowie den alten Ordner
`plugins/WawiCallPro.Plugins.Dummy`. Pro entfernt zudem `System.Data.SQLite.dll.config`.

`Directory.Build.targets` kopiert die eigene native Interop aus dem Schwesterrepository
`sqlite-netFx-source-1.0.117.0/bin/Win32/<Konfiguration>` beziehungsweise `bin/x64/<Konfiguration>`
in `runtimes/win-x86/native` beziehungsweise `runtimes/win-x64/native` von Host und FinOffice-Plugin.
RID-lose AnyCPU-Ausgaben tragen beide Varianten; explizite x86/x64-Ziele die passende Variante.
Die alte Rootkopie entfällt. Der aktuelle System.Data.SQLite-Loader erkennt .NET 11 bei
`IsDotNetCore()` nicht; deshalb werden zusätzlich identische eigene Binärdateien in seine
architekturgetrennten Kompatibilitätspfade `x86`/`x64` kopiert. Damit funktionieren 32- und 64-Bit-
.NET-11-Aufrufe ohne architekturgebundene Rootkopie. Das Schwesterrepository wird dafür nicht geändert.
Fehlende Binärdateien oder andere RIDs brechen den FinOffice-Build ab. Optional lässt sich das
native Binärwurzelverzeichnis über `WawiSqliteInteropRoot` angeben. Build/Publish ersetzen auch
neuer datierte falsche Ausgabedateien. `e_sqlite3.dll` für Microsoft.Data.Sqlite bleibt unabhängig.

Wiederholbarer Prüfeinstieg, zum gebauten Stand passend:

```powershell
./scripts/test-lexware-output.ps1 -OutputDirectory ./WawiCallPro.App/bin/Debug/net11.0-windows10.0.19041.0 -ProductLine Pro -Configuration Debug
```

Mit `-Architecture x86`/`x64` explizite Architekturausgaben prüfen; ohne Angabe AnyCPU mit beiden
FinOffice-Varianten. Der Prüfer kontrolliert fehlende/fremde Assemblies, fremde Pluginreste,
SHA256-Identität und PE-Architektur. Nachweise dieses Arbeitslaufs: `.artifacts/sqlite-interop`.
Rücknahme: Commit rückgängig machen und die gewählte Edition einschließlich Restore neu bauen;
lokale Einstellungen und Datenbanken wurden nicht geändert.


## Zwei appsettings-Dateien, Client-Key und Logging (22.11.2026)

Die Produktdatei `appsettings.json` neben App-/Console-EXE liefert gemeinsame Vorgaben unter
`settings` und `Logging` sowie ausschließlich lokal den Abschnitt `LexwareApi` mit `ClientKey`,
`InstallationId`, `TimeoutSeconds` und `TokenTimeoutSeconds`. Die Vorlage liegt im App-Projekt;
Build und Publish übernehmen sie. Das Benutzerprofil bleibt editionsgetrennt unter
`%LOCALAPPDATA%/WawiCallPro/<Pro|FinOffice>/appsettings.json`, alternativ im expliziten
`WAWICALLPRO_CONFIG_DIR`. Es überschreibt nur ausdrücklich vorhandene Werte. Ohne neue Profildatei
wird weiterhin `connection.local.json` gelesen; erst ausdrückliches Speichern erstellt die neue Datei,
die alte bleibt unverändert. Interner Vertrag 14 liest ältere Versionen weiterhin. Portabler Export
schreibt Version 2 mit `loggingEnabled`, Import akzeptiert Version 1 und 2. Die interne Datei ist
kein portables Importziel.

Beide Dateien unterstützen den Abschnitt:

```json
"Logging": {
  "Enabled": true,
  "LogLevel": "Information",
  "LogDirectory": null
}
```

`null` verwendet den bestehenden Profil-Logordner. Im Tab „Allgemein“ sind Dateiprotokollierung,
Level und Verzeichnis bearbeitbar; Abschalten erhält Level/Pfad, sperrt deren Editoren und gilt
beim nächsten Start für den vorhandenen Serilog-Dateiprotokollierer. Loggingfehler werden weiterhin
gesondert gemeldet. Der portable Export enthält keine persönlichen Logpfade oder Zugänge.

Der Client-Key verwendet das mit LxTranslate kompatible Verschleierungsformat mit AES-128-CBC,
zufälligem IV und Base64-Hülle. Es bietet mit der eingebauten Schlüsselableitung und fehlender
Authentifizierung weder Vertraulichkeit noch Integritätsschutz.
Benutzerkennwörter bleiben DPAPI-CurrentUser-geschützt. Neue Key-Eingaben werden erst beim Speichern
in die Produktdatei geschrieben; alte geschützte Profilkeys werden dabei übernommen. Bei einem
Klartext-Key fragt die interaktive App beim Beenden nach Zustimmung zur Verschleierung. „Nein“
erhält den Wert; ein Schreibfehler verhindert das Beenden. Fensterlose COM-Starts zeigen keine Nachfrage.
Die Datei muss für den gewählten Benutzer beschreibbar sein. Alternativ ohne Fenster/Hoststart:

```powershell
& .\WawiCallPro.App.Pro.exe --secure-settings
& .\WawiCallPro.App.Pro.exe --secure-settings 'D:\Testprofil\appsettings.json'
```

Exitcode 0: geschützt oder bereits geschützt, 1: Lese-/Schreib-/Keyfehler, 2: ungültige Argumente.
Die Debug-Build-Aktion provisioniert einen fehlenden Pro-Vorgabekey bereits verschlüsselt; vorhandene Werte bleiben
erhalten. DEBUG kann leere Lexware-Editoren aus der ignorierten Datei
`.artifacts/developer-lexware-defaults.json` vorbelegen. Das Kennwort ist dort bereits DPAPI-geschützt;
gespeicherte Zugänge werden nicht ersetzt, ungespeicherte Vorgaben melden sich nicht automatisch an.
Nur Debug-Pro übernimmt diese Vorgaben, die Release-Vorbereitung entfernt `DebugLexware` und die
Paketprüfung weist solche Entwickler- oder persönlichen Profilkonfigurationen zurück.

Mandanten laden verwendet ausdrücklich die aktuellen Editorwerte in einer separaten Plugin-Sitzung.
Abbrechen veröffentlicht sie nicht. Erfolgreiches Speichern ersetzt den Pro-Zugang in der laufenden
Konfiguration: alte Abfragen laufen aus, veraltete Ergebnisse werden verworfen und der nächste Abruf
verwendet eine neue Sitzung. COM-Katalog und Mandantenauswahl beachten dieselbe Zugangsrevision.
Installation und Berechtigung werden weiterhin im Plugin geprüft. Nur allgemeine Startoptionen wie
Logging und DirectX behalten ihre dokumentierte Neustartsemantik. Rollback: alten Build und die vor
Speichern gesicherten Profil-/Produktdateien gemeinsam wiederherstellen; neuere Formate werden von
älteren Builds bewusst abgewiesen. Keine Produktivzugriffe durch die isolierten Prüfungen.


### Vollständige LxTranslate-Vorlage (22.11.2026)

`WawiCallPro.App/appsettings.json` übernimmt die Abschnitte Help, LexwareApi, AppUi,
PrintDialog, PrintForms, Velopack, LicenseServer, CrashReporting und Serilog aus der tatsächlichen
LxTranslate-Datei. ClientKey bleibt in der Quellvorlage leer und wird ausschließlich durch die
Debug-Pro-Build-Aktion gesetzt. Logpfad/Dateinamen verwenden WawiCallPro. Kommentare der Vorlage
sind dokumentarisch; die ausgegebene Datei ist reguläres JSON. Key-Verschlüsselung und Build erhalten
alle übrigen Abschnitte.

AppUi steuert Schriftfamilie, Punktgröße und anfängliche Startseite. Der Benutzervertrag ist jetzt 15,
ältere Profile bleiben lesbar. LicenseServer und CrashReporting konfigurieren die bestehenden Dienste
mit getrennten Endpunkten und Crash-Zeitlimit; explizite alte startup.local.json bleibt vorrangig.
Serilog berücksichtigt Default/Override-Level, File-Pfad, tägliche Dateien, Aufbewahrungsanzahl und
OutputTemplate. Der strukturierte JSONL-Strom für die vorhandene Konsolendiagnose bleibt daneben erhalten.
Prozess-/Sitzungszusätze verhindern konkurrierende Dateischreiber; Bereinigung erfasst
nur eigene, exakt benannte Dateien. Die vorhandene Metadaten-Allowlist bleibt erhalten: fremde
Formatierer, Scopes, Meldungen und Ausnahmetexte gelangen auch mit FromLogContext nicht in Dateien.

Help-/Druck-/Artikeltransfer-/Updater-Werte bleiben vollständig in der Produktdatei für die jeweiligen
Fachmodule erhalten. WawiCallPro besitzt derzeit weder den LxTranslate-Druckformularübersetzer noch
dessen Artikeltransfer-/Hilfeindex oder einen aktiven Velopack-Updateclient; die Dateiübernahme allein
ist kein Funktionsnachweis dieser Module. Hilfe-Cachewerte erhalten keine Settings-Dialogfelder.


Neutrale Velopack-Ausgabe: `WawiUseVelopackAppSettings=true` entfernt `LexwareApi` und
`DebugLexware` in der Build-Aktion; die übrigen Vorlagenabschnitte bleiben erhalten. Die Service-URL
wird ausschließlich über den gemeinsamen `LexwareApiUrlResolver` der referenzierten Bibliothek
ermittelt. Ein API-URL-Eingabefeld oder ein Überschreiben des installierten Dienstendpunkts durch die
WawiCallPro-Profildatei ist dafür nicht vorgesehen.
